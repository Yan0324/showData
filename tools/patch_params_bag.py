# -*- coding: utf-8 -*-
import io

P = r"D:\develop\ShowData\showData\docs\系统设计文档.md"
s = io.open(P, encoding="utf-8").read()

pairs = [
    ("- **读取策略**：一次读取 D100 起始的连续 10 个寄存器（20 字节），同时获得重量、状态、流水号等，减少请求次数；",
     "- **读取策略**：一次读取 D100 起始的连续 10 个寄存器（20 字节），同时获得重量、状态、流水号等，减少请求次数；袋装场景采样周期默认 20 ms；"),
    ("| PollIntervalMs | 采样周期 | 100 ms | 网络差可放宽到 200—500 ms |",
     "| PollIntervalMs | 采样周期 | 20 ms | 袋装节拍快，10—50 ms；网络差可放宽到 50 ms |"),
    ("| StartWeightG | 起称阈值 | 量程的 1% 或 5 kg | 略高于空秤抖动 |",
     "| StartWeightG | 起称阈值 | 皮重 + 5 g | 略高于空秤抖动与袋重皮重 |"),
    ("| StableBandG | 稳定带宽 | 2 倍分度值 | 现场振动大时适当放宽 |",
     "| StableBandG | 稳定带宽 | 2 倍分度值（约 0.2—1 g） | 现场振动大时适当放宽 |"),
    ("| StableDurationMs | 稳定持续时间 | 500 ms | 与仪表稳定时间匹配 |",
     "| StableDurationMs | 稳定持续时间 | 200 ms | 袋装节拍快，取 100—300 ms |"),
    ("| MaxCycleMs | 单次称重最长时间 | 120 s | 大车称重可放宽 |",
     "| MaxCycleMs | 单次称重最长时间 | 10 s | 袋装 2—5 s；大车称重可放宽 |"),
    ("- 体积预算：30 s × 100 ms = 300 点，压缩后约 0.6—1.2 KB，单条上限 2 KB；",
     "- 体积预算：单袋 2.56 s × 20 ms = 128 点，压缩后约 120—200 B，单条上限 2 KB；"),
    ("- 点数上限：单条曲线最多 2000 点；超长称重按 LTTB 抽稀并记录实际采样间隔，保证图形形态不失真；",
     "- 点数上限：单条曲线默认 128 点（慢速场景可放宽到 2000 点）；超出按 LTTB 抽稀并记录实际采样间隔，保证图形形态不失真；"),
    ('"PollIntervalMs": 100,', '"PollIntervalMs": 20,'),
    ('"StartWeightG": 5000,', '"StartWeightG": 5,'),
    ('"StableBandG": 40,', '"StableBandG": 1,'),
    ('"StableDurationMs": 500,', '"StableDurationMs": 200,'),
    ('"MaxCycleMs": 120000,', '"MaxCycleMs": 10000,'),
    ('"PreTriggerMs": 2000,', '"PreTriggerMs": 500,'),
    ('"MaxPoints": 2000,', '"MaxPoints": 128,'),
    ('"MaxCurveSeconds": 180,', '"MaxCurveSeconds": 10,'),
]

for old, new in pairs:
    if old not in s:
        raise SystemExit("NOT FOUND: " + old[:50])
    s = s.replace(old, new, 1)

io.open(P, "w", encoding="utf-8").write(s)
print("params patched")
