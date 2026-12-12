# -*- coding: utf-8 -*-
import io
import os

P = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "docs", "系统设计文档.md")
s = io.open(P, encoding="utf-8").read()

old = """| 参数 | 默认值 | 说明 |
| --- | --- | --- |
| PollIntervalMs | 20 | 采样周期 |
| StartWeightMg | 500 | 起称阈值（0.5 g） |
| StableBandMg | 20 | 稳定带宽（0.02 g） |
| StableDurationMs | 200 | 稳定持续时间 |
| MaxMeasureMs | 5000 | 单次测量最长时间 |
| ReArmRatio | 0.5 | 重量回落到起称阈值 50% 以下重新武装 |

判定逻辑：进入测量后，若最近 200 ms 内峰峰值 ≤ 稳定带宽，且持续时间 ≥ 200 ms，则判定稳定并记录；超时未稳定则生成"不稳定"记录（是否入库可配），并提示重测。

记录值取稳定窗口内采样的**均值**（默认，可配置为末值），同时保存窗口标准差 σ_within；上升、超调、下料段不参与记录值计算。"""

new = """| 参数 | 默认值 | 说明 |
| --- | --- | --- |
| PollIntervalMs | 20 | 采样周期（50 Hz），10—50 ms 可配 |
| StartWeightMg | 500 | 起称阈值（0.5 g） |
| StableBandMg | 20 | 稳定带宽，默认 2 倍分度值（0.01 g 分度值 → 20 mg） |
| StableWindowMs | 200 | 判定窗口长度（默认 10 个采样点） |
| SlopeLimitMgS | 50 | 窗口内线性斜率上限，默认 0.5 × Band / Window |
| HoldAfterStableMs | 200 | 判定后的保持窗口，用于取值 |
| MaxMeasureMs | 5000 | 单次测量最长时间 |
| ReArmRatio | 0.5 | 重量回落到起称阈值 50% 以下重新武装 |

**采样频率**：采集循环固定 20 ms 一次（50 Hz），与产品无关；产品之间变化的是目标重量、公差和稳定带宽，不是采样频率。需要更高分辨率时可把 PollIntervalMs 调到 10 ms（100 Hz），但会受 PLC 刷新周期与网络限制。

**稳定窗口的判定**：设窗口长度 Tw = 200 ms（10 个点），带宽 B = 20 mg，斜率上限 S = 50 mg/s：

1. **触发**：重量 ≥ StartWeightMg，进入测量；
2. **滑动**：每来一个采样点，取最近 Tw 内的采样，计算极差 R_w = max − min 与线性斜率 k；
3. **稳定**：当 R_w ≤ B 且 |k| ≤ S 时判定稳定；该窗口本身已覆盖 Tw 的持续时间，不再额外等待；
4. **保持**：判定后再采集 Th = 200 ms，作为取值窗口；
5. **记录**：记录值 = 保持窗口均值，σ_within = 保持窗口标准差；保持窗口内再次超差则标记不稳定；
6. **复位**：重量回落到 StartWeightMg × 0.5 以下，允许下一次测量。

> 只判极差不够：重量缓慢爬升时，200 ms 内极差可能很小，会被误判为稳定；加上斜率条件后，缓慢漂移同样会被判为"未稳定"。

**阈值的来历**：带宽取 2 倍分度值（0.01 g 分度值 → 20 mg），窗口取 10 个采样点（200 ms），斜率上限取带宽/窗口的一半（50 mg/s）。这三个值都可以在配置文件里按测点覆盖；1 g 这种小量程可以把带宽收到 10 mg、斜率收到 25 mg/s。"""
if old not in s:
    raise SystemExit("stability block not found")
s = s.replace(old, new, 1)

# 配置字段
old2 = """| repeatCount | 整数 | 否 | 该测点重复次数，缺省取全局值 |
| enabled | 布尔 | 否 | 是否参与分析与测试 |"""
new2 = """| repeatCount | 整数 | 否 | 该测点重复次数，缺省取全局值 |
| stableBandMg | 数值 | 否 | 该测点稳定带宽（mg），缺省用全局值 |
| stableWindowMs | 整数 | 否 | 该测点判定窗口（ms），缺省用全局值 |
| enabled | 布尔 | 否 | 是否参与分析与测试 |"""
if old2 not in s:
    raise SystemExit("config table not found")
s = s.replace(old2, new2, 1)

s = s.replace("每次先得到一个代表值 xᵢ（默认取稳定窗口均值，可配置为末值）",
              "每次先得到一个代表值 xᵢ（默认取保持窗口均值，可配置为末值）", 1)

# 附录 B：给 1 g 一个覆盖示例
old3 = '{ "id": "W1",   "name": "1 g 砝码",   "nominalG": 1.0,   "toleranceG": 0.02, "repeatCount": 30, "enabled": true },'
new3 = '{ "id": "W1",   "name": "1 g 砝码",   "nominalG": 1.0,   "toleranceG": 0.02, "repeatCount": 30, "stableBandMg": 10, "stableWindowMs": 200, "enabled": true },'
if old3 not in s:
    raise SystemExit("json W1 not found")
s = s.replace(old3, new3, 1)

io.open(P, "w", encoding="utf-8").write(s)
print("sampling/stability spec patched")
