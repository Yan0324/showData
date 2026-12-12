#!/usr/bin/env python3
"""
PrintControl.Vision.GPIO 测试脚本（接收 + 输出控制）

特点：
- 输出控制：通过 GPIO 服务 REP（输出命令端点）执行 `set_level / edge_pulse / read_input` 等动作
- 接收：订阅 PUB（`gpio/ports/state`、可选 `gpio/input/trigger`）实时打印端口状态变化
- 全端口状态：不再使用 `read_all_ports_state`（REQ/REP），而是等待 `gpio/ports/state` 的 PUB 快照（GPIO 服务会周期性发布）

依赖：运行 GPIO 服务后再启动本脚本。
"""

from __future__ import annotations

import json
import threading
import time
from dataclasses import dataclass
from pathlib import Path
from queue import Queue, Empty

import zmq


def _load_gpio_service_config(default_path: Path) -> dict:
    if not default_path.exists():
        raise FileNotFoundError(f"GPIO config not found: {default_path}")
    return json.loads(default_path.read_text(encoding="utf-8"))


def _to_local_connect_endpoint(endpoint: str, default_host: str = "127.0.0.1") -> str:
    """
    gpio 服务配置通常是 tcp://*:<port>（bind），这里转换成本机 connect 地址。
    """
    if not endpoint.startswith("tcp://"):
        return endpoint

    rest = endpoint[len("tcp://") :]
    if rest.startswith("*:"):
        port = rest.split(":", 1)[1]
        return f"tcp://{default_host}:{port}"

    return endpoint


def _json_dumps(obj) -> str:
    return json.dumps(obj, ensure_ascii=False)


def zmq_req(endpoint: str, payload: dict, timeout_ms: int = 3000) -> str:
    ctx = zmq.Context.instance()
    sock = ctx.socket(zmq.REQ)
    sock.linger = 0
    sock.rcvtimeo = timeout_ms
    sock.sndtimeo = timeout_ms
    sock.connect(endpoint)
    try:
        sock.send_string(_json_dumps(payload))
        return sock.recv_string()
    finally:
        sock.close(linger=0)


def _parse_ports_state(payload: str) -> dict | None:
    try:
        root = json.loads(payload)
    except Exception:
        return None
    if root.get("topic") != "gpio/ports/state":
        return None
    return root


@dataclass(frozen=True)
class PortLine:
    line: int
    name: str
    active_high: bool | None = None
    default_on: bool | None = None


class ZmqSubscriberPrinter:
    def __init__(self, endpoint: str, topics: tuple[str, ...], queue: Queue):
        self.endpoint = endpoint
        self.topics = set(topics)
        self.queue = queue
        self._stop_event = threading.Event()
        self._thread: threading.Thread | None = None

    def start(self):
        if self._thread is not None:
            return
        self._thread = threading.Thread(target=self._loop, daemon=True)
        self._thread.start()

    def stop(self):
        self._stop_event.set()
        if self._thread is not None:
            self._thread.join(timeout=1.0)
        self._thread = None

    def _loop(self):
        ctx = zmq.Context.instance()
        sock = ctx.socket(zmq.SUB)
        sock.linger = 0
        sock.connect(self.endpoint)
        # gpio 服务是“单帧 JSON”，不做 multipart，因此用空订阅接收全部，再用 JSON 的 topic 过滤
        sock.setsockopt_string(zmq.SUBSCRIBE, "")

        try:
            while not self._stop_event.is_set():
                try:
                    msg = sock.recv_string(flags=zmq.NOBLOCK)
                except zmq.Again:
                    time.sleep(0.02)
                    continue

                if not msg:
                    continue

                # 解析 topic（用于过滤）
                try:
                    root = json.loads(msg)
                except Exception:
                    continue

                topic = root.get("topic")
                if topic in self.topics:
                    self.queue.put((topic, root, time.time()))
        finally:
            sock.close(linger=0)


def wait_for_ports_state(queue: Queue, line: int, desired_physical: int, timeout_s: float = 3.0):
    """
    等待下一条 gpio/ports/state 中，指定 line 的输出/输入 physical 达到 desired_physical。
    输入物理值字段名：value
    输出物理值字段名：value_physical
    """
    end = time.time() + timeout_s
    last_snapshot = None

    while time.time() < end:
        try:
            topic, root, _ts = queue.get(timeout=0.1)
        except Empty:
            continue

        if topic != "gpio/ports/state":
            continue

        last_snapshot = root

        # 输入
        for item in root.get("inputs", []) or []:
            if item.get("line") == line and item.get("available"):
                if item.get("value") == desired_physical:
                    return True, root

        # 输出
        for item in root.get("outputs", []) or []:
            if item.get("line") == line and item.get("available"):
                if item.get("value_physical") == desired_physical:
                    return True, root

    return False, last_snapshot


def wait_for_ports_state_snapshot(queue: Queue, timeout_s: float = 3.0):
    """
    等待下一条 gpio/ports/state PUB 快照。
    """
    end = time.time() + timeout_s
    last_snapshot = None
    while time.time() < end:
        try:
            topic, root, _ts = queue.get(timeout=0.1)
        except Empty:
            continue
        if topic != "gpio/ports/state":
            continue
        last_snapshot = root
        return True, root
    return False, last_snapshot


def run_test(cfg: dict):
    outputs = [PortLine(line=o["line"], name=o.get("name", f"OUT{o['line']}"), active_high=o.get("active_high"), default_on=o.get("default_on"))
               for o in cfg.get("outputs", [])]
    inputs = [PortLine(line=i["line"], name=i.get("name", f"IN{i['line']}"))
              for i in cfg.get("inputs", [])]

    if not outputs and not inputs:
        raise RuntimeError("No IO defined in config/gpio_service.json")

    out0 = outputs[0] if outputs else None
    in0 = inputs[0] if inputs else None

    endpoint_output_rep = _to_local_connect_endpoint(cfg["zmq"]["output_command_bind_endpoint"])
    endpoint_port_state_pub = _to_local_connect_endpoint(cfg["zmq"]["port_state_publish_bind_endpoint"])
    endpoint_input_event_pub = cfg["zmq"].get("input_event_publish_bind_endpoint", "")
    endpoint_input_event_pub_local = _to_local_connect_endpoint(endpoint_input_event_pub) if endpoint_input_event_pub else ""

    queue: Queue = Queue()

    subs = []
    # 端口状态：必须有（文档/默认配置中有），用于验证动作后的变化
    subs.append(ZmqSubscriberPrinter(endpoint_port_state_pub, ("gpio/ports/state",), queue))
    # 输入事件（可选）：若 GPIO 配置里启用，会在真实输入触发后收到
    if endpoint_input_event_pub_local:
        subs.append(ZmqSubscriberPrinter(endpoint_input_event_pub_local, ("gpio/input/trigger",), queue))

    for s in subs:
        s.start()

    try:
        print("\n[1] 等待 gpio/ports/state 下一条 PUB 快照 ...")
        ok, snapshot = wait_for_ports_state_snapshot(queue, timeout_s=3.0)
        if not ok or snapshot is None:
            print("  [警告] 未在超时内收到 ports/state 推送。后续操作仍会继续。")
        else:
            ts = snapshot.get("timestamp")
            print(f"  收到快照: timestamp={ts}")

        if not out0:
            print("[跳过] 没有输出口配置，无法进行 OUT 控制测试。")
            return

        print(f"\n[2] OUT set_level 低->高：OUT={out0.name} (line={out0.line})")
        for physical_value, label in [(0, "LOW(0)"), (1, "HIGH(1)")]:
            cmd = {"action": "set_level", "line": out0.line, "value": physical_value}
            print(f"  - set_level {label} -> sending: {cmd}")
            reply = zmq_req(endpoint_output_rep, cmd, timeout_ms=3000)
            print(f"    REPLY: {reply}")

            ok, snapshot = wait_for_ports_state(queue, out0.line, physical_value, timeout_s=3.0)
            print(f"    wait ports/state => ok={ok}")
            if snapshot is not None:
                # 打印输出数组中该 line 的项
                for item in snapshot.get("outputs", []) or []:
                    if item.get("line") == out0.line:
                        print("    output item:", item)
                        break

        print(f"\n[3] OUT edge_pulse rising：OUT={out0.name} (line={out0.line})")
        # edge_pulse 使用“物理电平”语义：rising = low->high
        cmd = {"action": "edge_pulse", "line": out0.line, "edge": "rising", "hold_ms": 200, "revert_after": True}
        reply = zmq_req(endpoint_output_rep, cmd, timeout_ms=3000)
        print("  - sending:", cmd)
        print("    REPLY:", reply)

        # 给一点时间等待 PUB 更新
        time.sleep(0.5)
        # 不强校验 rising 后最终值，因为 revert_after=True 会回到 pre_physical
        ok, snapshot = wait_for_ports_state(queue, out0.line, 0, timeout_s=3.0)
        print("    wait ports/state (expect eventually LOW(0) after revert)=> ok=", ok)

        if in0:
            print(f"\n[4] 查询 read_input：IN={in0.name} (line={in0.line})")
            cmd = {"action": "read_input", "line": in0.line}
            reply = zmq_req(endpoint_output_rep, cmd, timeout_ms=3000)
            print("  - REPLY:", reply)

        print("\n[5] 接收演示：等待 5 秒监听 PUB（如果你有真实输入触发，会打印 gpio/input/trigger）")
        t_end = time.time() + 5.0
        while time.time() < t_end:
            try:
                topic, root, _ts = queue.get(timeout=0.5)
            except Empty:
                continue
            if topic == "gpio/ports/state":
                # 只打印最关键的更新时间/该端口状态，避免刷屏
                print(f"[ports/state] timestamp={root.get('timestamp')}")
            elif topic == "gpio/input/trigger":
                print("[input/trigger]", root)

        print("\n✅ 测试流程完成。")

    finally:
        for s in subs:
            s.stop()


def query_all_ports_once(cfg: dict):
    endpoint_port_state_pub = _to_local_connect_endpoint(cfg["zmq"]["port_state_publish_bind_endpoint"])
    print("\n[1] 等待 gpio/ports/state 下一条 PUB 快照 ...")

    ctx = zmq.Context.instance()
    sock = ctx.socket(zmq.SUB)
    sock.linger = 0
    sock.connect(endpoint_port_state_pub)
    sock.setsockopt_string(zmq.SUBSCRIBE, "")
    sock.rcvtimeo = 3000

    try:
        while True:
            msg = sock.recv_string()
            parsed = _parse_ports_state(msg)
            if parsed is not None:
                print("topic:", parsed.get("topic"))
                print("timestamp:", parsed.get("timestamp"))
                print("\nInputs:")
                for item in parsed.get("inputs", []) or []:
                    if not isinstance(item, dict):
                        continue
                    print(
                        f"  line={item.get('line')} name={item.get('name')} "
                        f"available={item.get('available')} value={item.get('value')}"
                    )

                print("\nOutputs:")
                for item in parsed.get("outputs", []) or []:
                    if not isinstance(item, dict):
                        continue
                    print(
                        f"  line={item.get('line')} name={item.get('name')} active_high={item.get('active_high')} "
                        f"available={item.get('available')} value_physical={item.get('value_physical')} "
                        f"value_logic={item.get('value_logic')}"
                    )
                return
    except zmq.Again:
        print("  [警告] 3 秒内未收到 ports/state。请确认 GPIO 服务已运行且订阅端点正确。")
    finally:
        sock.close(linger=0)


def query_inputs_once(cfg: dict):
    endpoint_output_rep = _to_local_connect_endpoint(cfg["zmq"]["output_command_bind_endpoint"])
    inputs = cfg.get("inputs", []) or []
    if not inputs:
        print("\n[2] 未在配置中找到 inputs，跳过 read_input 测试。")
        return

    print("\n[2] 查询每个输入口 read_input ...")
    for inp in inputs:
        line = inp.get("line")
        name = inp.get("name", f"IN{line}")
        if line is None:
            continue
        cmd = {"action": "read_input", "line": line}
        reply = zmq_req(endpoint_output_rep, cmd, timeout_ms=3000)
        print(f"  {name}(line={line}) -> {reply}")


def main():
    script_dir = Path(__file__).resolve().parent
    default_cfg = script_dir.parent / "config" / "gpio_service.json"
    cfg = _load_gpio_service_config(default_cfg)

    print("GPIO 测试脚本准备就绪。")
    print("执行前请确保 GPIO 服务已运行。")
    print("选择测试项编号：")
    print("  输入 1：等待端口全量状态（gpio/ports/state PUB）")
    print("  输入 2：查询每个输入口电平（read_input）")
    print("  输入 123：运行完整测试流程（OUT set_level/edge_pulse + 可选 IN 查询 + SUB 接收演示）")
    print("其他输入：退出")

    user = input("请输入测试项编号（例如 1 / 2 / 123）：").strip()
    if user == "1":
        query_all_ports_once(cfg)
    elif user == "2":
        query_inputs_once(cfg)
    elif user == "123":
        run_test(cfg)
    else:
        print("用户选择非测试项编号，退出。")


if __name__ == "__main__":
    main()
