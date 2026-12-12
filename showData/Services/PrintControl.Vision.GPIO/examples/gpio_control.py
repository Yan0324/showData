#!/usr/bin/env python3
"""PCH GPIO 交互式调试工具。

目标平台：Linux + sunrisepoint-pinctrl + libgpiod 命令行工具。
本程序不访问 /dev/mem，只操作 gpiochip0 的 character device。

输入信号监测使用 gpiomon（内核边沿中断驱动，事件式）；
单次读取与输出分别使用 gpioget / gpioset。
"""

from __future__ import annotations

import argparse
import os
import re
import shutil
import signal
import subprocess
import sys
import time
from dataclasses import dataclass


CHIP = "gpiochip0"


@dataclass(frozen=True)
class Pin:
    connector: int
    line: int
    mmio: str


PINS = {
    5: Pin(5, 72, "0xFDAE04C0"),
    6: Pin(6, 44, "0xFDAF0560"),
    7: Pin(7, 73, "0xFDAE04C8"),
    8: Pin(8, 76, "0xFDAE04E0"),
    9: Pin(9, 74, "0xFDAE04D0"),
    10: Pin(10, 70, "0xFDAE04B0"),
    11: Pin(11, 75, "0xFDAE04D8"),
    12: Pin(12, 71, "0xFDAE04B8"),
}


class GpioError(RuntimeError):
    pass


class GpioController:
    def __init__(self, chip: str = CHIP, dry_run: bool = False) -> None:
        self.chip = chip
        self.dry_run = dry_run
        self.major = 2
        self.outputs: dict[int, tuple[int, subprocess.Popen[str] | None]] = {}

    def setup(self) -> None:
        if sys.platform != "linux" and not self.dry_run:
            raise GpioError("本工具只能在 Linux 上运行（可用 --dry-run 演示菜单）")
        if self.dry_run:
            print("[演示模式] 不会访问 GPIO 硬件")
            return
        missing = [name for name in ("gpioget", "gpioset", "gpiomon") if not shutil.which(name)]
        if missing:
            raise GpioError(
                f"缺少命令：{', '.join(missing)}；请安装 gpiod 软件包"
            )
        result = subprocess.run(
            ["gpioset", "--version"], capture_output=True, text=True, check=False
        )
        version_text = result.stdout + result.stderr
        match = re.search(r"(\d+)\.\d+", version_text)
        self.major = int(match.group(1)) if match else 2
        if not os.path.exists(f"/dev/{self.chip}"):
            raise GpioError(f"未找到 /dev/{self.chip}，请检查 PCH GPIO 驱动")
        if os.geteuid() != 0:
            print("提示：当前不是 root；若遇到 Permission denied，请使用 sudo 运行本脚本。")
        print(f"检测到 libgpiod {self.major}.x，控制器 /dev/{self.chip}")

    def _get_command(self, line: int) -> list[str]:
        if self.major >= 2:
            # 2.x 默认可能输出 active/inactive，--numeric 保证得到 0/1。
            return ["gpioget", "--numeric", "-c", self.chip, str(line)]
        return ["gpioget", self.chip, str(line)]

    def _set_command(self, line: int, value: int) -> list[str]:
        assignment = f"{line}={value}"
        if self.major >= 2:
            return ["gpioset", "-c", self.chip, assignment]
        return ["gpioset", "--mode=signal", self.chip, assignment]

    def _monitor_command(self, line: int, edge: str = "both") -> list[str]:
        """构建 gpiomon 边沿监测命令（内核边沿中断驱动）。

        v1 必须加 --line-buffered：否则 stdout 是管道时输出被全缓冲，
        事件会积在缓冲区里不输出（表现为“检测不到”）。
        v1 没有 --both-edges 选项，双边需同时给 --rising-edge/--falling-edge。
        消抖在脚本侧软件实现（gpiomon 的 --debounce-period 部分版本不支持）。
        """
        if self.major >= 2:
            return [
                "gpiomon",
                "--chip",
                self.chip,
                "--line",
                str(line),
                "--edge",
                edge,
                "--format",
                "%e %l",
            ]
        edge_flags = {
            "rising": ["--rising-edge"],
            "falling": ["--falling-edge"],
            "both": ["--rising-edge", "--falling-edge"],
        }[edge]
        return [
            "gpiomon",
            "--line-buffered",
            "--num-events=0",
            *edge_flags,
            self.chip,
            str(line),
        ]

    def read(self, pin: Pin) -> int:
        if pin.connector in self.outputs:
            raise GpioError("该引脚正由本程序作为输出持有，请先释放再读取")
        command = self._get_command(pin.line)
        if self.dry_run:
            print("[演示]", " ".join(command))
            return 0
        result = subprocess.run(command, capture_output=True, text=True, check=False)
        if result.returncode != 0:
            detail = (result.stderr or result.stdout).strip()
            raise GpioError(detail or f"gpioget 失败（退出码 {result.returncode}）")
        match = re.search(r"(?<!\d)([01])(?!\d)", result.stdout)
        if not match:
            raise GpioError(f"无法解析 gpioget 输出：{result.stdout.strip()!r}")
        return int(match.group(1))

    def monitor(self, pin: Pin, edge: str = "both", debounce_ms: int = 0) -> None:
        """以中断方式（gpiomon）监听引脚边沿事件，直到 Ctrl+C 才返回。

        与轮询不同：gpiomon 由内核边沿中断驱动，空闲时进程挂起、
        零 CPU 占用，也不会漏掉短于轮询间隔的脉冲。
        debounce_ms > 0 时在脚本侧做软件消抖：接受一个事件后，窗口内
        的后续事件视为抖动直接丢弃（不依赖 gpiomon 版本）。
        """
        if pin.connector in self.outputs:
            raise GpioError("该引脚正由本程序作为输出持有，请先释放再监测")
        command = self._monitor_command(pin.line, edge)
        if self.dry_run:
            print("[演示]", " ".join(command))
            return
        process = subprocess.Popen(
            command,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            bufsize=1,
        )
        time.sleep(0.15)
        if process.poll() is not None:
            detail = process.stderr.read().strip() if process.stderr else ""
            raise GpioError(detail or "gpiomon 未能持续运行，请检查版本、占用及权限")
        debounce_note = f"，消抖 {debounce_ms}ms" if debounce_ms else "，未消抖"
        print(
            f"开始监测 {self.chip} line {pin.line}（{edge}{debounce_note}），"
            "检测到边沿事件即打印；按 Ctrl+C 返回菜单。"
        )
        print("[执行]", " ".join(command))
        last_event: float = float("-inf")
        try:
            if process.stdout is None:
                return
            for raw_line in process.stdout:
                line_text = raw_line.strip()
                if not line_text:
                    continue
                now = time.monotonic()
                if debounce_ms > 0 and (now - last_event) * 1000 < debounce_ms:
                    continue  # 消抖窗口内，丢弃抖动边沿
                last_event = now
                direction = _edge_direction(line_text)
                timestamp = time.strftime("%Y-%m-%d %H:%M:%S")
                print(f"[{timestamp}] 引脚 {pin.connector}: {direction or line_text}")
        except KeyboardInterrupt:
            print("\n已停止监测。")
        else:
            # gpiomon 自行退出（未按 Ctrl+C）：上报退出码与 stderr 便于排查
            code = process.poll()
            detail = ""
            if process.stderr is not None:
                detail = process.stderr.read().strip()
            suffix = f"：{detail}" if detail else ""
            print(f"gpiomon 已退出（退出码 {code}）{suffix}")
        finally:
            process.send_signal(signal.SIGTERM)
            try:
                process.wait(timeout=2)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait(timeout=1)

    def set_output(self, pin: Pin, value: int) -> None:
        self.release(pin.connector, quiet=True)
        command = self._set_command(pin.line, value)
        if self.dry_run:
            print("[演示] 启动并持续持有：", " ".join(command))
            self.outputs[pin.connector] = (value, None)
            return
        process = subprocess.Popen(
            command,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.PIPE,
            text=True,
        )
        time.sleep(0.15)
        if process.poll() is not None:
            detail = process.stderr.read().strip() if process.stderr else ""
            raise GpioError(detail or "gpioset 未能持续运行，请检查版本、占用及权限")
        self.outputs[pin.connector] = (value, process)

    def release(self, connector: int, quiet: bool = False) -> bool:
        held = self.outputs.pop(connector, None)
        if held is None:
            if not quiet:
                print(f"连接器引脚 {connector} 当前未由本程序持有。")
            return False
        _, process = held
        if process is not None and process.poll() is None:
            process.send_signal(signal.SIGTERM)
            try:
                process.wait(timeout=2)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait(timeout=1)
        if not quiet:
            print(f"已释放连接器引脚 {connector}。释放后方向/电平可能由硬件恢复。")
        return True

    def close(self) -> None:
        for connector in list(self.outputs):
            self.release(connector, quiet=True)


def _edge_direction(line_text: str) -> str | None:
    """从 gpiomon 输出行中提取边沿方向；无法识别时返回 None。

    兼容 libgpiod v2（RISING_EDGE）与 v1（RISING EDGE）的输出格式。
    """
    if re.search(r"RISING[_ ]EDGE", line_text):
        return "上升沿（输入变高）"
    if re.search(r"FALLING[_ ]EDGE", line_text):
        return "下降沿（输入变低）"
    return None


def choose_pin(prompt: str = "请输入连接器引脚号 (5-12)：") -> Pin | None:
    raw = input(prompt).strip()
    if not raw:
        return None
    try:
        pin = PINS[int(raw)]
    except (ValueError, KeyError):
        print("无效引脚。只允许文档中定义的连接器引脚：5、6、7、8、9、10、11、12。")
        return None
    return pin


def show_mapping(controller: GpioController) -> None:
    print("\n连接器引脚  MMIO 地址       gpiochip/line  本程序状态")
    print("-" * 62)
    for pin in PINS.values():
        held = controller.outputs.get(pin.connector)
        state = f"输出 {held[0]}（持有中）" if held else "未持有"
        print(f"{pin.connector:^10}  {pin.mmio:<14}  {controller.chip}/{pin.line:<5}  {state}")


def show_all_status(controller: GpioController) -> None:
    """逐引脚读取一次当前电平，查看各引脚状态。

    本程序持有的输出引脚直接显示其输出值，不重新读取；
    其余引脚调用 gpioget 读取实时电平。
    """
    print("\n连接器引脚  MMIO 地址      方向  电平  说明")
    print("-" * 62)
    for pin in PINS.values():
        held = controller.outputs.get(pin.connector)
        if held is not None:
            direction, level, note = "输出", "高" if held[0] else "低", "本程序持有"
        else:
            direction, note = "—", ""
            try:
                level = "高" if controller.read(pin) else "低"
            except GpioError as exc:
                level, note = "?", f"读取失败：{exc}"
        print(
            f"{pin.connector:^10}  {pin.mmio:<14}  {direction:^6}  "
            f"{level:^6}  {note}"
        )


def output_menu(controller: GpioController) -> None:
    pin = choose_pin()
    if pin is None:
        return
    value_text = input("输出电平 (0=低, 1=高)：").strip()
    if value_text not in {"0", "1"}:
        print("无效电平，只能输入 0 或 1。")
        return
    value = int(value_text)
    controller.set_output(pin, value)
    print(
        f"连接器引脚 {pin.connector}（{controller.chip} line {pin.line}）"
        f"正在持续输出 {'高' if value else '低'}电平。"
    )


def read_once(controller: GpioController) -> None:
    pin = choose_pin()
    if pin is None:
        return
    value = controller.read(pin)
    print(
        f"连接器引脚 {pin.connector}（{controller.chip} line {pin.line}）"
        f"输入：{value}（{'高' if value else '低'}电平）"
    )


def monitor_input(controller: GpioController) -> None:
    pin = choose_pin()
    if pin is None:
        return
    edge_text = input("监测边沿 (r=上升沿, f=下降沿, b=双边沿) [b]：").strip().lower()
    edge = {"r": "rising", "f": "falling", "b": "both"}.get(edge_text, "both")
    raw_debounce = input("消抖时间 ms（0=关闭）[20]：").strip()
    try:
        debounce_ms = int(raw_debounce) if raw_debounce else 50
        if debounce_ms < 0:
            raise ValueError
    except ValueError:
        print("消抖时间必须是非负整数（毫秒）。")
        return
    controller.monitor(pin, edge, debounce_ms)


def release_menu(controller: GpioController) -> None:
    pin = choose_pin("请输入要释放的连接器引脚号 (5-12)：")
    if pin:
        controller.release(pin.connector)


def interactive(controller: GpioController) -> None:
    while True:
        print(
            "\n=== PCH GPIO 交互式控制 ===\n"
            "1. 输出高/低电平\n"
            "2. 检查一次输入信号\n"
            "3. 中断式监测输入边沿变化\n"
            "4. 释放一个输出引脚\n"
            "5. 查看引脚映射和持有状态\n"
            "6. 查看各引脚当前状态\n"
            "0. 退出（释放全部输出）"
        )
        choice = input("请选择：").strip()
        try:
            if choice == "1":
                output_menu(controller)
            elif choice == "2":
                read_once(controller)
            elif choice == "3":
                monitor_input(controller)
            elif choice == "4":
                release_menu(controller)
            elif choice == "5":
                show_mapping(controller)
            elif choice == "6":
                show_all_status(controller)
            elif choice == "0":
                return
            else:
                print("无效选项，请重新选择。")
        except GpioError as exc:
            print(f"GPIO 操作失败：{exc}", file=sys.stderr)


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="PCH GPIO 交互式调试工具")
    parser.add_argument("--chip", default=CHIP, help="GPIO 控制器名称（默认 gpiochip0）")
    parser.add_argument(
        "--dry-run", action="store_true", help="不访问硬件，仅演示命令和交互流程"
    )
    return parser.parse_args()


def main() -> int:
    args = parse_args()
    controller = GpioController(args.chip, args.dry_run)
    try:
        controller.setup()
        show_mapping(controller)
        interactive(controller)
    except (GpioError, KeyboardInterrupt, EOFError) as exc:
        if isinstance(exc, GpioError):
            print(f"启动失败：{exc}", file=sys.stderr)
            return 1
        print("\n正在退出……")
    finally:
        controller.close()
    print("已释放本程序持有的全部 GPIO。")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
