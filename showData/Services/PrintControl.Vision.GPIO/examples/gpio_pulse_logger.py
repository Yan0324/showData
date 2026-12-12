#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
gpio_pulse_logger.py — GPIO 输出口循环脉冲测试/持续信号输出脚本

用途：
    连接 PrintControl.Vision.GPIO 服务（ZMQ REQ/REP，默认 tcp://127.0.0.1:5571），
    按固定间隔对输出口持续发送脉冲（信号）请求，并在脚本所在目录写日志，
    记录：发送时间、计数（序号）、目标口、命令、服务端回复、成功/失败。

运行示例：
    # 轮流控制全部输出口（O5~O8），每 1s 向一个口发一次脉冲，无限循环（Ctrl+C 停止）
    python3 gpio_pulse_logger.py

    # 只对 O5 口，每 1 秒发一次脉冲，共 60 次后退出
    python3 gpio_pulse_logger.py --port O5 --interval 1.0 --count 60

    # 按 line 指定多口轮询，间隔 0.5s，发 100 次后退出
    python3 gpio_pulse_logger.py --line 71 --line 70 --interval 0.5 --count 100

    # 按语义信号（ok/alarm/spray/reject）发脉冲
    python3 gpio_pulse_logger.py --signal ok --interval 1.0

    # 只解析配置/校验服务连通，不发脉冲（安全验证）
    python3 gpio_pulse_logger.py --dry-run
    python3 gpio_pulse_logger.py --probe-once

依赖：pyzmq（已安装到 ~/.local/lib/python3.12/site-packages）
"""

from __future__ import annotations

import argparse
import csv
import datetime as _dt
import json
import os
import signal
import sys
import time
from pathlib import Path

# ---------------------------------------------------------------------------
# 常量与默认值
# ---------------------------------------------------------------------------
DEFAULT_CONFIG = (
    "/home/qt/services/PrintControl.Vision.GPIO/build/config.json"
)  # 运行中的 GPIO 服务实际加载的运行时配置
DEFAULT_ENDPOINT = "tcp://127.0.0.1:5571"  # zmq.output_command_bind_endpoint
LOG_FILE_NAME = "gpio_output_log_{date}.csv"  # 脚本同目录下，按天滚动

try:
    import zmq
except ImportError as e:  # pragma: no cover
    print(
        "[错误] 未找到 pyzmq 模块。请先安装：\n"
        "  python3 -m pip install --user pyzmq\n"
        "或确认 ~/.local/lib/python3.12/site-packages 在 PYTHONPATH 中。",
        file=sys.stderr,
    )
    raise SystemExit(f"ImportError: {e}")


# ---------------------------------------------------------------------------
# 配置/输出口解析
# ---------------------------------------------------------------------------
def load_gpio_config(config_path: str) -> dict:
    p = Path(config_path)
    if not p.exists():
        raise FileNotFoundError(f"GPIO 配置文件不存在: {p}")
    with p.open("r", encoding="utf-8") as f:
        return json.load(f)


def list_outputs(cfg: dict) -> list[dict]:
    """输出口统一为 dict 列表：{line, name, signal, hold_ms}。"""
    outs: list[dict] = []
    for o in cfg.get("outputs", []) or []:
        if isinstance(o, dict) and o.get("line") is not None:
            outs.append(
                {
                    "line": int(o["line"]),
                    "name": str(o.get("name", f"O{o['line']}")),
                    "signal": "",
                    "hold_ms": int(o.get("hold_ms", 0) or 0),
                }
            )
    # 语义信号（如 ok→O5）也登记为可发脉冲的目标
    signals = cfg.get("signals", {}) or {}
    for sig_name, sig_cfg in signals.items():
        if isinstance(sig_cfg, dict):
            target = str(sig_cfg.get("output", ""))
            for o in outs:
                if o["name"] == target and not o["signal"]:
                    o["signal"] = sig_name
                    break
    return outs


def select_outputs(outs: list[dict], args) -> list[dict]:
    """按 --port/--name/--line/--signal 过滤；均未指定则全部。"""
    chosen = list(outs)
    if args.port:
        names = {str(x).strip() for x in args.port}
        chosen = [o for o in chosen if o["name"] in names]
    elif args.line:
        lines = set()
        for v in args.line:
            for part in str(v).split(","):
                part = part.strip()
                if part:
                    lines.add(int(part))
        chosen = [o for o in chosen if o["line"] in lines]
    elif args.signal:
        sigs = {str(x).strip().lower() for x in args.signal}
        chosen = [o for o in chosen if o["signal"].lower() in sigs]
    return chosen


# ---------------------------------------------------------------------------
# ZMQ REQ/REP 发送
# ---------------------------------------------------------------------------
def zmq_req_once(endpoint: str, payload: dict, timeout_ms: int) -> str:
    """每次新建 REQ socket：避免超时后 REQ 状态机损坏无法复用的问题。"""
    ctx = zmq.Context.instance()
    sock = ctx.socket(zmq.REQ)
    sock.linger = 0
    sock.sndtimeo = timeout_ms
    sock.rcvtimeo = timeout_ms
    try:
        sock.connect(endpoint)
        sock.send_string(json.dumps(payload, ensure_ascii=False))
        reply = sock.recv_string()
        return reply
    finally:
        sock.close(linger=0)


def probe_service(endpoint: str, timeout_ms: int) -> str:
    """只读查询全部端口状态，用于校验服务连通（不发脉冲）。"""
    return zmq_req_once(endpoint, {"action": "read_all_ports_state"}, timeout_ms)


def build_pulse_cmd(o: dict, action: str, hold_ms: int) -> dict:
    """构建脉冲命令。action: pulse / edge_pulse。"""
    if action == "edge_pulse":
        return {
            "action": "edge_pulse",
            "line": o["line"],
            "edge": "rising",
            "revert_after": True,
            "hold_ms": hold_ms,
        }
    return {"action": "pulse", "line": o["line"], "on": True}


def is_success(reply: str) -> tuple[bool, str]:
    """解析 REP 回复：status=="ok" 视为成功，否则失败。"""
    try:
        j = json.loads(reply)
    except Exception:
        return False, "非 JSON 回复"
    status = str(j.get("status", ""))
    if status == "ok":
        return True, "ok"
    if status == "busy":
        return False, "busy(忙碌)"
    return False, f"status={status or '未知'}"


# ---------------------------------------------------------------------------
# 日志
# ---------------------------------------------------------------------------
class PulseLogger:
    """按天滚动的 CSV 日志：发送时间、计数、目标、命令、回复、成功/失败。"""

    HEADER = [
        "send_time",      # 发送时间（本地时间，毫秒精度）
        "seq",            # 全局计数（从 1 开始）
        "port_name",      # 输出口名称（O5/O6...）
        "line",           # GPIO line
        "action",         # 命令动作
        "request",        # 发送的请求 JSON
        "reply",          # 服务端回复原文
        "result",         # 成功 / 失败
        "note",           # 备注（失败原因/超时等）
        "latency_ms",     # 请求往返耗时
    ]

    def __init__(self, directory: str | Path):
        self.dir = Path(directory)
        self.dir.mkdir(parents=True, exist_ok=True)
        self._fh = None
        self._writer = None
        self._cur_date = None

    def _ensure_file(self):
        today = _dt.date.today()
        if self._fh is not None and today == self._cur_date:
            return
        self.close()
        self._cur_date = today
        path = self.dir / LOG_FILE_NAME.format(date=today.strftime("%Y%m%d"))
        new_file = not path.exists()
        self._fh = path.open("a", newline="", encoding="utf-8")
        self._writer = csv.writer(self._fh)
        if new_file:
            self._writer.writerow(self.HEADER)
            self._fh.flush()

    def log(
        self,
        seq: int,
        o: dict,
        cmd: dict,
        reply: str,
        success: bool,
        note: str = "",
        latency_ms: float = 0.0,
    ):
        self._ensure_file()
        now = _dt.datetime.now().strftime("%Y-%m-%d %H:%M:%S.%f")[:-3]
        self._writer.writerow(
            [
                now,
                seq,
                o.get("name", ""),
                o.get("line", ""),
                cmd.get("action", ""),
                json.dumps(cmd, ensure_ascii=False),
                (reply or "").replace("\n", " "),
                "成功" if success else "失败",
                note,
                f"{latency_ms:.1f}",
            ]
        )
        self._fh.flush()

    def summary(self, seq: int, ok: int, fail: int):
        self._ensure_file()
        now = _dt.datetime.now().strftime("%Y-%m-%d %H:%M:%S.%f")[:-3]
        self._writer.writerow(
            [
                now,
                seq,
                "SUMMARY",
                "",
                "",
                "",
                "",
                f"成功={ok} 失败={fail}",
                "脚本结束汇总",
                "",
            ]
        )
        self._fh.flush()

    def close(self):
        if self._fh is not None:
            self._fh.flush()
            self._fh.close()
            self._fh = None
            self._writer = None


# ---------------------------------------------------------------------------
# 主循环
# ---------------------------------------------------------------------------
def main(argv=None) -> int:
    parser = argparse.ArgumentParser(
        description="GPIO 输出口循环脉冲（持续信号）测试，含 CSV 日志。",
        formatter_class=argparse.ArgumentDefaultsHelpFormatter,
    )
    parser.add_argument("--config", default=DEFAULT_CONFIG,
                        help="GPIO 服务运行时配置文件路径（读取 outputs/zmq 定义）")
    parser.add_argument("--endpoint", default="",
                        help="GPIO 输出命令端点（默认从配置文件 zmq.output_command_bind_endpoint 读取）")
    parser.add_argument("--port", action="append", default=None,
                        help="指定输出口名称（可多次，如 --port O5 --port O6）；缺省=配置全部输出口轮流")
    parser.add_argument("--line", action="append", default=None,
                        help="指定 GPIO line 编号（可多次/逗号分隔）")
    parser.add_argument("--signal", action="append", default=None,
                        help="按语义信号名发脉冲（如 ok/alarm/spray/reject，取配置 signals 段）")
    parser.add_argument("--interval", type=float, default=1.0,
                        help="相邻两次脉冲的间隔（秒）")
    parser.add_argument("--count", type=int, default=0,
                        help="总脉冲次数（0=无限循环，直到 Ctrl+C）")
    parser.add_argument("--action", choices=["pulse", "edge_pulse"], default="pulse",
                        help="脉冲动作：pulse=on→hold→off（按输出口配置 hold_ms）；edge_pulse=上升沿脉冲")
    parser.add_argument("--hold-ms", type=int, default=0,
                        help="edge_pulse 的 hold_ms（0=按输出口配置 hold_ms）")
    parser.add_argument("--timeout-ms", type=int, default=3000,
                        help="ZMQ 请求超时（毫秒）")
    parser.add_argument("--log-dir", default="",
                        help="日志目录（默认=脚本所在目录）")
    parser.add_argument("--dry-run", action="store_true",
                        help="只解析配置并打印将要执行的口/参数，不发任何请求")
    parser.add_argument("--probe-once", action="store_true",
                        help="只发一次 read_all_ports_state 校验服务连通后退出（不发脉冲）")
    args = parser.parse_args(argv)

    # ---- 配置加载 ----
    cfg = load_gpio_config(args.config)
    outs_all = list_outputs(cfg)
    if not outs_all:
        print(f"[错误] 配置中未找到任何输出口: {args.config}", file=sys.stderr)
        return 2

    chosen = select_outputs(outs_all, args)
    if not chosen:
        print("[错误] 按 port/line/signal 过滤后没有匹配的输出口。", file=sys.stderr)
        print("当前配置输出口: " + ", ".join(f"{o['name']}(line={o['line']})" for o in outs_all))
        return 2

    endpoint = args.endpoint or cfg.get("zmq", {}).get("output_command_bind_endpoint", "") \
        or DEFAULT_ENDPOINT
    # bind 地址形如 tcp://*:5571 时转换为本机连接地址
    if endpoint.startswith("tcp://*"):
        endpoint = endpoint.replace("tcp://*", "tcp://127.0.0.1")

    log_dir = args.log_dir or str(Path(__file__).resolve().parent)
    logger = PulseLogger(log_dir)

    targets = ", ".join(f"{o['name']}(line={o['line']})" for o in chosen)
    print("=" * 70)
    print(f"GPIO 脉冲脚本启动 @ {_dt.datetime.now():%Y-%m-%d %H:%M:%S}")
    print(f"配置文件 : {args.config}")
    print(f"服务端点 : {endpoint}")
    print(f"控制口   : {targets}")
    print(f"动作     : {args.action}（edge_pulse hold_ms={'配置默认' if args.hold_ms <= 0 else args.hold_ms}）")
    print(f"间隔     : {args.interval}s | 次数: {'无限循环' if args.count <= 0 else args.count}")
    print(f"日志文件 : {(Path(log_dir) / LOG_FILE_NAME).parent / LOG_FILE_NAME.format(date=_dt.date.today().strftime('%Y%m%d'))}")
    print("=" * 70)

    if args.dry_run:
        print("\n[dry-run] 配置解析正常，未发送任何请求。")
        return 0

    if args.probe_once:
        print("\n[probe] 发送 read_all_ports_state ...")
        try:
            reply = probe_service(endpoint, args.timeout_ms)
            print("[probe] 服务连通，回复摘要:")
            try:
                j = json.loads(reply)
                print("        status =", j.get("status"))
                print("        outputs =", [(o.get("name"), o.get("value_physical")) for o in j.get("outputs", [])])
                print("        inputs  =", [(i.get("name"), i.get("value")) for i in j.get("inputs", [])])
            except Exception:
                print("        (非 JSON 回复):", reply[:200])
            return 0
        except Exception as ex:
            print(f"[probe] 失败: {ex}", file=sys.stderr)
            return 1

    # ---- Ctrl+C 优雅退出 ----
    stop_flag = {"v": False}

    def _on_sig(signum, _frame):
        stop_flag["v"] = True
        print(f"\n收到信号 {signum}，正在停止...")

    signal.signal(signal.SIGINT, _on_sig)
    signal.signal(signal.SIGTERM, _on_sig)

    seq = 0
    ok = 0
    fail = 0
    idx = 0
    start_wall = time.monotonic()
    try:
        while not stop_flag["v"]:
            o = chosen[idx % len(chosen)]
            idx += 1
            seq += 1

            hold_ms = args.hold_ms if args.hold_ms > 0 else (o.get("hold_ms") or 100)
            cmd = build_pulse_cmd(o, args.action, hold_ms)

            t0 = time.monotonic()
            try:
                reply = zmq_req_once(endpoint, cmd, args.timeout_ms)
                latency = (time.monotonic() - t0) * 1000.0
                success, note = is_success(reply)
                if success:
                    ok += 1
                else:
                    fail += 1
                line = (f"[{seq:>5}] {_dt.datetime.now():%H:%M:%S} -> "
                        f"{o['name']}(line={o['line']}) {args.action}: "
                        f"{'成功' if success else '失败'} ({note}) 回复={reply[:120]} 耗时={latency:.0f}ms")
                print(line)
                logger.log(seq, o, cmd, reply, success, note, latency)
            except zmq.ZMQError as ex:
                fail += 1
                latency = (time.monotonic() - t0) * 1000.0
                note = f"ZMQ错误: {ex}"
                print(f"[{seq:>5}] {_dt.datetime.now():%H:%M:%S} -> "
                      f"{o['name']}(line={o['line']}) 失败 ({note})")
                logger.log(seq, o, cmd, "", False, note, latency)
            except Exception as ex:  # noqa: BLE001
                fail += 1
                latency = (time.monotonic() - t0) * 1000.0
                note = f"异常: {ex}"
                print(f"[{seq:>5}] {_dt.datetime.now():%H:%M:%S} -> "
                      f"{o['name']}(line={o['line']}) 失败 ({note})")
                logger.log(seq, o, cmd, "", False, note, latency)

            if args.count > 0 and seq >= args.count:
                break
            time.sleep(max(0.0, args.interval))
    finally:
        elapsed = time.monotonic() - start_wall
        logger.summary(seq, ok, fail)
        logger.close()
        print("-" * 70)
        print(f"结束：总脉冲={seq} 成功={ok} 失败={fail} 运行时长={elapsed:.1f}s")
        print(f"日志已写入: {log_dir}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
