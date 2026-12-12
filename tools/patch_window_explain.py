# -*- coding: utf-8 -*-
import io
import os

P = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "docs", "系统设计文档.md")
s = io.open(P, encoding="utf-8").read()

anchor = "这三个值都可以在配置文件里按测点覆盖；1 g 这种小量程可以把带宽收到 10 mg、斜率收到 25 mg/s。"
if anchor not in s:
    raise SystemExit("anchor not found")

addition = anchor + """

**三个概念的直观解释：**

- **滑动窗口**：一个固定 200 ms 长的"取景框"，每来一个新采样点就向前移动一格——丢掉最老的、加入最新的，再算一次框内的极差和斜率。窗口在时间轴上滑过去，只有框内的数据足够平，才叫稳定。
- **极差 R_w**：窗口内最大值减最小值，即"这 200 ms 里最高点和最低点差多少"。它衡量抖动幅度。
- **斜率 k**：对窗口内的 10 个点做最小二乘直线拟合，k = Σ((tᵢ−t̄)(wᵢ−w̄)) / Σ(tᵢ−t̄)²，单位 mg/s，表示"平均每秒上涨或下降多少"。它衡量缓慢漂移。

**一个 200 ms 窗口的示例：** 10 个采样点为 100.00、100.01、100.00、100.02、100.01、100.00、100.01、100.00、100.02、100.01 g。

- 极差 = 100.02 − 100.00 = 0.02 g（20 mg），刚好在 20 mg 带宽内；
- 若这 10 个点整体以每 20 ms 上涨 1.5 mg 的速度爬升，极差约 13.5 mg（仍小于 20 mg），但斜率约 75 mg/s，超过 50 mg/s，因此判为未稳定——这就是增加斜率条件的原因；
- 每来一个新点，窗口向前滑动一格并重新计算；连续满足条件的最后一个窗口，就是本次的稳定窗口。"""

s = s.replace(anchor, addition, 1)
io.open(P, "w", encoding="utf-8").write(s)
print("explanation added")
