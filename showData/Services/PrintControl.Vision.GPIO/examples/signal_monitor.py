#!/usr/bin/env python3
"""
PrintControl.Vision.GPIO 信号监听分析脚本（ZMQ 订阅模式，常驻）

功能：
- 订阅 GPIO 服务发布的 `gpio/ports/state`（5578）与 `gpio/input/trigger`（5577）
- 逐口跟踪电平跳变，记录每次跳变的 方向 / 持续时长 / 采样间隔 / 双时间戳
- 输出 JSONL 原始事件流（分片 + 按天滚动），供后续信号溯源与丢失分析
- 可选总量上限：超限后自动删除最旧分片（--retention-bytes）

依赖：GPIO 服务（C++）运行中；pyzmq。
用法：

# 生产常驻

python3 signal_monitor.py --quiet &

# 临时调试（开全量快照）
python3 signal_monitor.py --log-samples --run-seconds 60

    python3 signal_monitor.py                                     # 默认：只记跳变/触发
    python3 signal_monitor.py --quiet                             # 仅写文件，不在终端打印
    python3 signal_monitor.py --run-seconds 60                    # 运行 60 秒后退出（测试用）
    python3 signal_monitor.py --log-samples                       # 额外记录每次全量快照（调试用，量大）
    python3 signal_monitor.py --out-dir /data/gpio_signal         # 自定义日志目录
    python3 signal_monitor.py --retention-bytes 0                 # 关闭总量限制

输出事件类型（JSONL 每行一个）：
    monitor_start / monitor_stop          监听生命周期
    port_state                           每口每次快照；changed=true 即跳变事件
    input_trigger                        有效触发事件（gpio/input/trigger）
    heartbeat_lost / heartbeat_restored  超过心跳超时未收到任何消息时告警

日志分片策略：
    - 单个文件最大 64MB，超出自动切新分片
    - 文件名格式：gpio-monitor-{YYYYMMDD}-{序号}.jsonl
    - 若指定 --retention-bytes，首次分片后检测总量，超出则按文件名序（时间序）删除最旧分片
    - 当前正在写的文件不会被删除
"""

from __future__ import annotations

import argparse
import json
import os
import re
import signal
import sys
import time
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path

import zmq


def _load_config(path: Path) -> dict:
    if not path.exists():
        raise FileNotFoundError(f"GPIO config not found: {path}")
    return json.loads(path.read_text(encoding="utf-8"))


def _to_local_connect_endpoint(endpoint: str, default_host: str = "127.0.0.1") -> str:
    """gpio 服务配置通常是 tcp://*:<port>（bind），这里转换成本机 connect 地址。"""
    if not endpoint.startswith("tcp://"):
        return endpoint
    rest = endpoint[len("tcp://"):]
    if rest.startswith("*:"):
        port = rest.split(":", 1)[1]
        return f"tcp://{default_host}:{port}"
    return endpoint


def _iso_now(now_ns: int) -> str:
    return datetime.fromtimestamp(now_ns / 1e9).strftime("%Y-%m-%d %H:%M:%S.%f")


@dataclass
class PerLineState:
    """单个端口的跳变跟踪状态。"""
    last_value: int | None = None
    last_change_mono_ns: int | None = None   # 上次跳变时刻（单调时钟）
    last_change_wall_ns: int | None = None   # 上次跳变时刻（墙钟）
    last_sample_mono_ns: int | None = None   # 上次采样时刻（单调时钟）


class SignalMonitor:
    # 单个分片最大字节数（默认 64MB）
    DEFAULT_MAX_FILE_BYTES = 64 * 1024 * 1024
    # 总量裁剪缓冲区：触发删除后，保留标为 retention - buffer，避免频繁抖动
    PRUNE_BUFFER_BYTES = 64 * 1024 * 1024
    # 分片文件名模式：gpio-monitor-{date}-{seq:04d}.jsonl
    _SHARD_PATTERN = re.compile(r"^gpio-monitor-(\d{8})-(\d{4})\.jsonl$")

    def __init__(self, cfg: dict, out_dir: Path, heartbeat_timeout_s: float,
                 log_samples: bool, quiet: bool, run_seconds: float,
                 retention_bytes: int = 0):
        self.cfg = cfg
        self.out_dir = out_dir
        self.heartbeat_timeout_s = heartbeat_timeout_s
        self.log_samples = log_samples
        self.quiet = quiet
        self.run_seconds = run_seconds
        self.retention_bytes = retention_bytes
        self.stop_event = False

        self.out_dir.mkdir(parents=True, exist_ok=True)
        self._log_file: Path | None = None
        self._fh = None
        self._current_file_bytes = 0
        self._next_seq = 0
        self._today = ""

        self.lines: dict[int, PerLineState] = {}
        # 端口全集：name 优先取快照消息内字段；配置仅用于启动提示与 name 预置
        for item in cfg.get("inputs", []):
            self.lines.setdefault(int(item["line"]), PerLineState()).last_value = None
        for item in cfg.get("outputs", []):
            self.lines.setdefault(int(item["line"]), PerLineState()).last_value = None

        self.last_recv_mono_ns = 0
        self.heartbeat_lost_emitted = False

        self.start_wall_ns = time.time_ns()
        self.start_mono_ns = time.monotonic_ns()

    # ---------------- 输出 ----------------
    def _log_line(self, record: dict) -> None:
        self._rotate_if_needed()
        line = json.dumps(record, ensure_ascii=False) + "\n"
        line_bytes = len(line.encode("utf-8"))
        if self._fh is not None:
            self._fh.write(line)
            self._fh.flush()
            self._current_file_bytes += line_bytes
        if not self.quiet:
            print(line, end="", flush=True)

    def _rotate_if_needed(self) -> None:
        today = datetime.now().strftime("%Y%m%d")

        # 换日：重置序号，强制新建分片
        if self._today != today:
            self._today = today
            self._next_seq = 0
            self._current_file_bytes = 0

        # 需要新建分片的场景：无文件 / 换日 / 当前文件超过分片上限
        need_new = (self._fh is None or self._current_file_bytes >= self.DEFAULT_MAX_FILE_BYTES)

        if not need_new:
            return

        if self._fh is not None:
            self._fh.close()
            self._fh = None

        # 构建文件名：gpio-monitor-{date}-{seq:04d}.jsonl
        path = self.out_dir / f"gpio-monitor-{today}-{self._next_seq:04d}.jsonl"
        self._log_file = path
        self._fh = path.open("a", encoding="utf-8")
        self._current_file_bytes = path.stat().st_size  # 续写已有文件时恢复字节计数
        self._next_seq += 1

        # 总量超限时裁剪旧分片
        if self.retention_bytes > 0:
            self._prune_old_shards()

    def _prune_old_shards(self) -> None:
        """扫描 out_dir 下所有 gpio-monitor-*.jsonl 分片；
        若总大小超过 retention_bytes，按文件名（日期+序号）删除最旧分片，
        直到总大小 <= retention_bytes - PRUNE_BUFFER_BYTES。"""

        shards = []
        total = 0
        try:
            for entry in os.scandir(self.out_dir):
                m = self._SHARD_PATTERN.match(entry.name)
                if not m or not entry.is_file():
                    continue
                size = entry.stat().st_size
                shards.append((entry.name, size))
                total += size
        except OSError:
            return

        if total <= self.retention_bytes:
            return

        # 按文件名排序（日期 + 序号）→ 最旧在前
        shards.sort(key=lambda x: x[0])
        target = self.retention_bytes - self.PRUNE_BUFFER_BYTES
        if target < 0:
            target = 0

        for name, size in shards:
            if total <= target:
                break
            # 不删除当前正在写的文件
            if self._log_file is not None and self._log_file.name == name:
                continue
            fpath = self.out_dir / name
            try:
                fpath.unlink()
                total -= size
                if not self.quiet:
                    print(f"[signal_monitor] 裁剪旧分片: {name} "
                          f"({size / 1024 / 1024:.1f}MB)", flush=True)
            except OSError:
                pass

    # ---------------- 事件构造 ----------------
    def _base(self, ev: str) -> dict:
        now_wall = time.time_ns()
        now_mono = time.monotonic_ns()
        return {
            "ev": ev,
            "ts_wall": _iso_now(now_wall),
            "ts_wall_ns": now_wall,
            "ts_mono_ns": now_mono,
        }

    def _emit_lifecycle(self, ev: str) -> None:
        r = self._base(ev)
        r["pid"] = __import__("os").getpid()
        self._log_line(r)

    def _emit_heartbeat(self, ev: str, since_mono_ns: int) -> None:
        r = self._base(ev)
        r["silent_since_mono_ns"] = since_mono_ns
        r["silent_seconds"] = round((r["ts_mono_ns"] - since_mono_ns) / 1e9, 3)
        self._log_line(r)

    # ---------------- 事件处理 ----------------
    def handle_ports_state(self, root: dict) -> None:
        svc_ts_ms = root.get("timestamp")
        now_mono = time.monotonic_ns()
        for grp, value_key, extra in (
            ("inputs", "value", None),
            ("outputs", "value_physical", "output"),
        ):
            for item in root.get(grp, []) or []:
                if not isinstance(item, dict):
                    continue
                if not item.get("available"):
                    continue
                line = int(item["line"])
                name = item.get("name", f"line{line}")
                value = item.get(value_key)
                if value is None or not isinstance(value, int):
                    continue
                self._handle_line_sample(
                    line, name, value, svc_ts_ms, now_mono,
                    active_high=item.get("active_high"), kind=extra,
                )

    def _handle_line_sample(self, line: int, name: str, value: int,
                            svc_ts_ms, now_mono: int, active_high=None, kind=None) -> None:
        st = self.lines.setdefault(line, PerLineState())

        changed = st.last_value is not None and st.last_value != value
        sample_interval_ms = None
        level_duration_ms = None
        if st.last_sample_mono_ns is not None:
            sample_interval_ms = round((now_mono - st.last_sample_mono_ns) / 1e6, 3)
        if st.last_change_mono_ns is not None:
            level_duration_ms = round((now_mono - st.last_change_mono_ns) / 1e6, 3)

        r = self._base("port_state" if self.log_samples else "level_change" if changed else None)
        if r is None:
            # --no-log-samples 且未变化：本事件不落盘
            st.last_value = value
            st.last_sample_mono_ns = now_mono
            return

        r.update({
            "line": line,
            "name": name,
            "value": value,
            "changed": changed,
            "svc_ts_ms": svc_ts_ms,
            "sample_interval_ms": sample_interval_ms,
        })
        if kind == "output":
            r["io_kind"] = "output"
        if active_high is not None:
            r["active_high"] = active_high
        if changed:
            r["from"] = st.last_value
            r["edge"] = "rising" if value == 1 else "falling"
            r["level_duration_ms"] = level_duration_ms
            st.last_change_mono_ns = now_mono
            st.last_change_wall_ns = time.time_ns()

        self._log_line(r)
        st.last_value = value
        st.last_sample_mono_ns = now_mono

    def handle_input_trigger(self, root: dict) -> None:
        r = self._base("input_trigger")
        r.update({
            "line": int(root.get("pin_line", -1)),
            "name": root.get("pin_name", ""),
            "value": root.get("value"),
            "request_id": root.get("request_id"),
            "svc_ts_ms": root.get("timestamp"),
        })
        self._log_line(r)

    # ---------------- 主循环 ----------------
    def run(self) -> int:
        ctx = zmq.Context.instance()
        subs: list[zmq.Socket] = []

        def make_sub(endpoint: str):
            sock = ctx.socket(zmq.SUB)
            sock.linger = 0
            sock.setsockopt_string(zmq.SUBSCRIBE, "")  # 单帧 JSON，按 topic 字段过滤
            sock.connect(endpoint)
            subs.append(sock)
            return sock

        try:
            endpoint_ports = _to_local_connect_endpoint(
                self.cfg["zmq"].get("port_state_publish_bind_endpoint", ""))
            endpoint_trig = self.cfg["zmq"].get("input_event_publish_bind_endpoint", "")
            if endpoint_trig:
                endpoint_trig = _to_local_connect_endpoint(endpoint_trig)

            if not endpoint_ports and not endpoint_trig:
                print("[signal_monitor] 错误: 配置中没有任何 PUB 端点，无法监听。", file=sys.stderr)
                return 2

            ports_sock = make_sub(endpoint_ports) if endpoint_ports else None
            trig_sock = make_sub(endpoint_trig) if endpoint_trig else None

            self.last_recv_mono_ns = time.monotonic_ns()
            self._emit_lifecycle("monitor_start")
            self._print_ready(endpoint_ports, endpoint_trig)

            end_mono = self.start_mono_ns + self.run_seconds * 1e9 if self.run_seconds > 0 else None

            while not self.stop_event:
                poller = zmq.Poller()
                for sock, key in ((ports_sock, "ports"), (trig_sock, "trig")):
                    if sock is not None:
                        poller.register(sock, zmq.POLLIN)

                events = dict(poller.poll(500))
                for sock, key in ((ports_sock, "ports"), (trig_sock, "trig")):
                    if sock is None:
                        continue
                    if sock in events:
                        try:
                            msg = sock.recv_string(flags=zmq.NOBLOCK)
                        except zmq.Again:
                            continue
                        if not msg:
                            continue
                        try:
                            root = json.loads(msg)
                        except Exception:
                            continue
                        topic = root.get("topic")
                        if topic == "gpio/ports/state":
                            self.handle_ports_state(root)
                        elif topic == "gpio/input/trigger":
                            self.handle_input_trigger(root)
                        else:
                            continue
                        self.last_recv_mono_ns = time.monotonic_ns()
                        if self.heartbeat_lost_emitted:
                            self._emit_heartbeat("heartbeat_restored", self.last_recv_mono_ns)
                            self.heartbeat_lost_emitted = False

                # 心跳超时检测
                now_mono = time.monotonic_ns()
                silent_s = (now_mono - self.last_recv_mono_ns) / 1e9
                if silent_s > self.heartbeat_timeout_s and not self.heartbeat_lost_emitted:
                    self._emit_heartbeat("heartbeat_lost", self.last_recv_mono_ns)
                    self.heartbeat_lost_emitted = True

                if end_mono is not None and now_mono >= end_mono:
                    break
            return 0
        finally:
            for sock in subs:
                sock.close(linger=0)

    def _print_ready(self, ep_ports: str, ep_trig: str) -> None:
        if self.quiet:
            return
        retention = (f" | 总量上限={self.retention_bytes / 1024 / 1024:.0f}MB"
                     if self.retention_bytes > 0 else "")
        print(f"[signal_monitor] 开始监听 -> "
              f"ports/state={ep_ports or '(未启用)'}, "
              f"input/trigger={ep_trig or '(未启用)'} "
              f"| 输出目录={self.out_dir} "
              f"| 端口数={len(self.lines)} "
              f"| 心跳超时={self.heartbeat_timeout_s}s"
              f"{retention}", flush=True)

    def shutdown(self) -> None:
        if self.stop_event:
            return
        self.stop_event = True
        self._emit_lifecycle("monitor_stop")
        if self._fh is not None:
            self._fh.close()
            self._fh = None


def main() -> int:
    parser = argparse.ArgumentParser(description="GPIO 信号监听分析（ZMQ 订阅）")
    parser.add_argument("--config", type=Path,
                        default=Path(__file__).resolve().parent.parent / "config" / "gpio_service.json")
    parser.add_argument("--out-dir", type=Path, default=Path(__file__).resolve().parent,
                        help="JSONL 日志输出目录（默认：脚本同级目录）")
    parser.add_argument("--heartbeat-timeout", type=float, default=5.0,
                        help="超过该秒数未收到任何消息则记录 heartbeat_lost（默认 5）")
    parser.add_argument("--log-samples", action="store_true", default=False,
                        help="记录每次全量快照（默认不记录，仅记跳变/触发/生命周期事件）")
    parser.add_argument("--quiet", action="store_true", help="仅写文件，不在终端打印")
    parser.add_argument("--run-seconds", type=float, default=0.0,
                        help="运行指定秒数后自动退出（0=持续运行）")
    parser.add_argument("--retention-bytes", type=int, default=524288000,
                        help="日志总量上限（字节），超限后删除最旧分片；默认 500MB。"
                             "设为 0 则不限制。建议不低于单个分片大小（64MB）的 2 倍")
    args = parser.parse_args()

    # 配置回退：若 --config 不存在（相对路径常见于从其它目录运行），
    # 回退到脚本父目录的 config/gpio_service.json（仓库标准部署结构）。
    cfg_path = args.config
    if not cfg_path.exists():
        fallback = Path(__file__).resolve().parent.parent / "config" / "gpio_service.json"
        if fallback != cfg_path.resolve() and fallback.exists():
            print(f"[signal_monitor] 警告: 配置不存在 {cfg_path}，回退到 {fallback}",
                  file=sys.stderr)
            cfg_path = fallback

    cfg = _load_config(cfg_path)
    monitor = SignalMonitor(cfg, args.out_dir, args.heartbeat_timeout,
                            args.log_samples, args.quiet, args.run_seconds,
                            retention_bytes=args.retention_bytes)

    def _sig(_signum, _frame):
        monitor.shutdown()

    signal.signal(signal.SIGINT, _sig)
    if hasattr(signal, "SIGTERM"):
        signal.signal(signal.SIGTERM, _sig)

    try:
        code = monitor.run()
    finally:
        monitor.shutdown()
    return code


if __name__ == "__main__":
    sys.exit(main())
