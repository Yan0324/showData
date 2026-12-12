# -*- coding: utf-8 -*-
"""生成系统设计文档所需的架构图、流程图、部署图与界面原型图。"""
import math
import os

from PIL import Image, ImageDraw, ImageFont

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "docs", "assets")
os.makedirs(OUT, exist_ok=True)

S = 2  # 超采样倍数
FONT_R = "C:/Windows/Fonts/msyh.ttc"
FONT_B = "C:/Windows/Fonts/msyhbd.ttc"
_fonts = {}

NAVY = "#1F3864"
INK = "#1F2937"
GRAY = "#6B7280"
LIGHT = "#EAF1FB"
BLUE_B = "#8FAADC"
GREEN_F = "#E9F5EC"
GREEN_B = "#A9D08E"
PURPLE_F = "#F3F0FA"
PURPLE_B = "#B4A7D6"
ORANGE_F = "#FDF2E9"
ORANGE_B = "#E8A87C"
LINE = "#9CA3AF"


def font(size, bold=False):
    key = (size, bold)
    if key not in _fonts:
        _fonts[key] = ImageFont.truetype(FONT_B if bold else FONT_R, int(size * S))
    return _fonts[key]


def new_canvas(w, h, bg="white"):
    return Image.new("RGBA", (int(w * S), int(h * S)), bg)


def finish(img, w, h, name):
    out = img.resize((int(w), int(h)), Image.LANCZOS).convert("RGB")
    path = os.path.join(OUT, name)
    out.save(path, "PNG", optimize=True)
    print("saved", path, out.size)


def rbox(d, x, y, w, h, fill="white", outline="#D1D5DB", width=2, r=12):
    d.rounded_rectangle(
        [x * S, y * S, (x + w) * S, (y + h) * S],
        radius=r * S,
        fill=fill,
        outline=outline,
        width=int(width * S),
    )


def shadow_box(d, x, y, w, h, fill="white", outline="#E5E9F2", r=12):
    d.rounded_rectangle(
        [(x + 3) * S, (y + 4) * S, (x + w + 3) * S, (y + h + 4) * S],
        radius=r * S,
        fill="#EDF0F5",
    )
    rbox(d, x, y, w, h, fill=fill, outline=outline, width=1.5, r=r)


def text(d, x, y, s, size=28, color=INK, anchor="la", bold=False, align="left", spacing=6):
    d.multiline_text(
        (x * S, y * S),
        s,
        font=font(size, bold),
        fill=color,
        anchor=anchor,
        align=align,
        spacing=spacing * S,
    )


def line(d, pts, color=LINE, width=2, dash=False):
    sp = [(x * S, y * S) for x, y in pts]
    if not dash:
        d.line(sp, fill=color, width=int(width * S), joint="curve")
    else:
        for i in range(len(sp) - 1):
            x1, y1 = sp[i]
            x2, y2 = sp[i + 1]
            dist = math.hypot(x2 - x1, y2 - y1)
            n = max(1, int(dist / (12 * S)))
            for k in range(n):
                if k % 2 == 0:
                    t0, t1 = k / n, (k + 1) / n
                    d.line(
                        [x1 + (x2 - x1) * t0, y1 + (y2 - y1) * t0,
                         x1 + (x2 - x1) * t1, y1 + (y2 - y1) * t1],
                        fill=color, width=int(width * S),
                    )


def head(d, x1, y1, x2, y2, color=LINE, size=11):
    ang = math.atan2(y2 - y1, x2 - x1)
    p1 = (x2 - size * math.cos(ang - 0.42), y2 - size * math.sin(ang - 0.42))
    p2 = (x2 - size * math.cos(ang + 0.42), y2 - size * math.sin(ang + 0.42))
    d.polygon([(x2 * S, y2 * S), (p1[0] * S, p1[1] * S), (p2[0] * S, p2[1] * S)], fill=color)


def arrow(d, pts, color=LINE, width=2, dash=False, size=11):
    line(d, pts, color=color, width=width, dash=dash)
    head(d, pts[-2][0], pts[-2][1], pts[-1][0], pts[-1][1], color, size)


def label(d, x, y, s, size=21, color=GRAY, bg="white"):
    bbox = d.multiline_textbbox((x * S, y * S), s, font=font(size), anchor="la", spacing=4 * S)
    pad = 4 * S
    d.rectangle([bbox[0] - pad, bbox[1] - pad, bbox[2] + pad, bbox[3] + pad], fill=bg)
    text(d, x, y, s, size=size, color=color)


def caret(d, cx, cy, color="#6B7280", size=5):
    d.polygon([
        ((cx - size) * S, (cy - size * 0.5) * S),
        ((cx + size) * S, (cy - size * 0.5) * S),
        (cx * S, (cy + size * 0.7) * S),
    ], fill=color)


# ---------------------------------------------------------------- 架构图
def fig_architecture():
    W, H = 1800, 1150
    img = new_canvas(W, H)
    d = ImageDraw.Draw(img)

    text(d, 50, 24, "称重传感器精度验证与稳定性分析系统 · 分层架构", size=34, bold=True, color=NAVY)

    rows = [
        ("展示层", "Presentation", 82, "blue",
         ["测试运行", "测量记录", "稳定性分析", "传感器对比", "系统设置"]),
        ("应用层", "Application", 262, "blue",
         ["采集调度", "曲线采集", "稳定判定", "会话管理", "分析服务", "配置管理"]),
        ("领域层", "Domain", 442, "purple",
         ["传感器", "标准重量", "测量记录", "判据模型", "指标口径"]),
        ("基础设施层", "Infrastructure", 622, "green",
         ["Modbus TCP\n客户端", "SQLite 仓储", "曲线编码", "Serilog 日志", "配置中心"]),
    ]
    fills = {"blue": (LIGHT, BLUE_B), "purple": (PURPLE_F, PURPLE_B), "green": (GREEN_F, GREEN_B)}

    for title, en, y, kind, items in rows:
        fill, border = fills[kind]
        rbox(d, 50, y, 250, 146, fill=NAVY, outline=NAVY, r=14)
        text(d, 175, y + 52, title, size=32, color="white", anchor="mm", bold=True)
        text(d, 175, y + 96, en, size=17, color="#C9D6EA", anchor="mm")

        n = len(items)
        gap = 16 if n <= 5 else 12
        bw = (1420 - gap * (n - 1)) / n
        for i, it in enumerate(items):
            x = 330 + i * (bw + gap)
            rbox(d, x, y, bw, 146, fill=fill, outline=border, width=2, r=12)
            text(d, x + bw / 2, y + 73, it, size=27, color=NAVY, anchor="mm", align="center")

    # 外部系统
    y = 802
    rbox(d, 50, y, 250, 146, fill="#374151", outline="#374151", r=14)
    text(d, 175, y + 54, "外部系统", size=32, color="white", anchor="mm", bold=True)
    text(d, 175, y + 98, "External", size=17, color="#D1D5DB", anchor="mm")
    ext = ["信捷 PLC\nD100 称重值", "称重传感器\n/ 称重仪表", "Linux\n工控机", "文件系统\n/ 导出"]
    gap = 16
    bw = (1420 - gap * 3) / 4
    for i, it in enumerate(ext):
        x = 330 + i * (bw + gap)
        rbox(d, x, y, bw, 146, fill=ORANGE_F, outline=ORANGE_B, width=2, r=12)
        text(d, x + bw / 2, y + 73, it, size=26, color="#8A4B1E", anchor="mm", align="center")

    # 层间箭头
    for yy in (228, 408, 588):
        for x in (465, 1040, 1615):
            arrow(d, [(x, yy), (x, yy + 34)], color="#94A3B8", width=2.5, size=10)
    for x in (465, 1040, 1615):
        arrow(d, [(x, 768), (x, 802)], color="#94A3B8", width=2.5, size=10)

    # 数据流说明
    rbox(d, 50, 1000, 1700, 110, fill="#F8FAFC", outline="#E2E8F0", r=12)
    text(d, 80, 1022, "数据流", size=22, bold=True, color=NAVY)
    text(d, 170, 1022,
         "PLC(D100)  →  Modbus TCP  →  采集调度  →  曲线缓冲  →  稳定判定  →  压缩存储  →  会话统计 / 稳定性分析  →  测试与对比",
         size=23, color="#334155")
    text(d, 80, 1066, "依赖方向", size=22, bold=True, color=NAVY)
    text(d, 170, 1066, "自上而下：展示层 → 应用层 → 领域层 → 基础设施层；上层不直接访问数据库与 PLC",
         size=23, color=GRAY)

    finish(img, W, H, "fig-architecture.png")


# ---------------------------------------------------------------- 状态机
def fig_flow():
    W, H = 1600, 930
    img = new_canvas(W, H)
    d = ImageDraw.Draw(img)

    text(d, 50, 14, "采集与称重判定的状态流转", size=32, bold=True, color=NAVY)

    def node(x, y, title, sub="", w=240, h=110, fill="white", border="#94A3B8", color=NAVY):
        shadow_box(d, x, y, w, h, fill=fill, outline=border, r=14)
        if sub:
            text(d, x + w / 2, y + h / 2 - 18, title, size=26, bold=True, color=color, anchor="mm")
            text(d, x + w / 2, y + h / 2 + 24, sub, size=17, color=GRAY, anchor="mm")
        else:
            text(d, x + w / 2, y + h / 2, title, size=26, bold=True, color=color, anchor="mm")

    node(170, 150, "未连接", "上电 / 断线")
    node(510, 150, "连接中", "TCP 建链")
    node(850, 150, "空闲", "等待上秤")
    node(1190, 150, "测量中", "累积采样")
    node(1190, 390, "稳定判定", "极差 / 斜率达标")
    node(1190, 630, "记录入库", "去重 / 持久化")
    node(850, 630, "冷却", "等待下秤", fill="#FFF7ED", border=ORANGE_B, color="#9A3412")
    node(510, 390, "异常处理", "超时 / 突变", fill="#FEF2F2", border="#FCA5A5", color="#991B1B")

    arrow(d, [(410, 205), (510, 205)], color="#475569", width=3)
    label(d, 418, 168, "发起连接", size=17)

    # 连接失败回环
    arrow(d, [(630, 150), (630, 110), (290, 110), (290, 150)], color="#EF4444", width=2.5, dash=True)
    label(d, 300, 68, "失败：退避重连 1→30 s", size=18, color="#B91C1C")

    arrow(d, [(750, 205), (850, 205)], color="#475569", width=3)
    label(d, 758, 168, "连接成功", size=17)

    arrow(d, [(1090, 205), (1190, 205)], color="#475569", width=3)
    label(d, 1094, 168, "重量达阈值", size=17)

    arrow(d, [(1310, 260), (1310, 390)], color="#475569", width=3)
    label(d, 1322, 300, "波动收窄", size=17)

    arrow(d, [(1310, 500), (1310, 630)], color="#475569", width=3)
    label(d, 1322, 540, "判定完成", size=17)

    arrow(d, [(1190, 685), (1090, 685)], color="#475569", width=3)
    label(d, 1098, 650, "写入成功", size=17)

    arrow(d, [(970, 630), (970, 260)], color="#475569", width=3)
    label(d, 982, 396, "重量回落至\n阈值 × 0.5 以下", size=17)

    # 测量中超时 -> 异常
    arrow(d, [(1240, 260), (1240, 320), (630, 320), (630, 390)],
          color="#EF4444", width=2.5, dash=True)
    label(d, 760, 286, "超时 / 重量跌落", size=17, color="#B91C1C")

    arrow(d, [(750, 445), (800, 445), (800, 685), (850, 685)],
          color="#EF4444", width=2.5, dash=True)
    label(d, 758, 414, "记录异常", size=17, color="#B91C1C")

    # 断线说明卡
    rbox(d, 40, 530, 560, 170, fill="#FFFBEB", outline="#FCD34D", r=12)
    text(d, 64, 552, "断线与补采", size=22, bold=True, color="#92400E")
    text(d, 64, 594, "任意状态连续 3 次读取超时 → 未连接。\n重连后按流水号补采；无流水号时只提示可能漏记，\n不伪造数据。", size=18, color="#78350F", spacing=8)

    # 关键规则卡片
    cards = [
        ("稳定判据", "窗口 200 ms 内极差 ≤ 带宽\n且斜率 ≤ 50 mg/s"),
        ("防重复", "记录后进入冷却，重量回落到\n起称阈值 50% 以下才重新武装"),
        ("幂等写入", "同一设备同一流水号\n只允许一条记录"),
    ]
    for i, (t, s) in enumerate(cards):
        x = 40 + i * 520
        rbox(d, x, 770, 480, 130, fill="#F8FAFC", outline="#CBD5E1", r=12)
        text(d, x + 24, 790, t, size=22, bold=True, color=NAVY)
        text(d, x + 24, 830, s, size=19, color="#475569", spacing=8)

    finish(img, W, H, "fig-acquisition-flow.png")


# ---------------------------------------------------------------- 部署图
def fig_deployment():
    W, H = 1600, 900
    img = new_canvas(W, H)
    d = ImageDraw.Draw(img)

    text(d, 50, 22, "现场部署拓扑", size=32, bold=True, color=NAVY)

    # 现场区域
    d.rounded_rectangle([40 * S, 80 * S, 730 * S, 660 * S], radius=18 * S,
                        outline="#94A3B8", width=int(2 * S), fill="#F8FAFC")
    text(d, 64, 96, "称重现场", size=24, bold=True, color="#475569")

    def device(x, y, w, h, title, sub="", fill="white", border="#94A3B8", color=NAVY):
        rbox(d, x, y, w, h, fill=fill, outline=border, width=2, r=12)
        if sub:
            text(d, x + w / 2, y + h / 2 - 18, title, size=25, bold=True, color=color, anchor="mm")
            text(d, x + w / 2, y + h / 2 + 24, sub, size=18, color=GRAY, anchor="mm", align="center")
        else:
            text(d, x + w / 2, y + h / 2, title, size=25, bold=True, color=color, anchor="mm")

    device(80, 150, 250, 110, "称重传感器", "称重仪表 / 变送器")
    device(80, 330, 250, 160, "信捷 PLC", "以太网机型\nD100 = 当前重量", fill="#EAF1FB", border=BLUE_B)
    device(440, 370, 220, 100, "工业交换机", "千兆 / 屏蔽网线")

    arrow(d, [(205, 260), (205, 330)], color="#475569", width=3)
    label(d, 214, 280, "模拟量 / 串口", size=17)

    arrow(d, [(330, 420), (440, 420)], color="#475569", width=3)
    label(d, 340, 432, "以太网", size=17)

    # 现场提示
    rbox(d, 80, 530, 580, 92, fill="#FFFBEB", outline="#FCD34D", r=10)
    text(d, 100, 548, "PLC 作为 Modbus 服务器，最多 4 个 TCP 连接；", size=17, color="#92400E")
    text(d, 100, 578, "本系统只读采集，默认不写 D 区。", size=17, color="#92400E")

    # 工控机（Linux）
    d.rounded_rectangle([860 * S, 120 * S, 1300 * S, 580 * S], radius=16 * S,
                        outline=BLUE_B, width=int(2 * S), fill="white")
    text(d, 880, 138, "工控机（Linux）", size=23, bold=True, color=NAVY)
    for i, (t, sub) in enumerate([("采集与判定", "后台常驻 · 自动重连"),
                                  ("SQLite 数据库", "本地文件 · 每日备份"),
                                  ("测试界面", "Avalonia · 实时曲线")]):
        y = 190 + i * 120
        rbox(d, 890, y, 380, 96, fill="#F1F5F9", outline="#CBD5E1", r=10)
        text(d, 914, y + 30, t, size=22, bold=True, color=NAVY)
        text(d, 914, y + 62, sub, size=17, color=GRAY)

    arrow(d, [(660, 420), (860, 420)], color="#0F766E", width=3.5)
    label(d, 745, 356, "Modbus TCP\n端口 502", size=17, color="#0F766E")

    device(1360, 320, 200, 110, "显示器 / 触摸屏", "本地操作", fill="white", border="#94A3B8")
    arrow(d, [(1300, 375), (1360, 375)], color="#475569", width=3)

    # 数据与配置
    d.rounded_rectangle([860 * S, 640 * S, 1560 * S, 840 * S], radius=16 * S,
                        outline="#F59E0B", width=int(2 * S), fill="#FFFBEB")
    text(d, 880, 656, "本机数据与配置", size=23, bold=True, color="#92400E")
    device(890, 700, 310, 110, "SQLite 数据库", "/var/lib/weighsense", fill="white", border="#FCD34D", color="#92400E")
    device(1230, 700, 310, 110, "标准重量配置", "/etc/weighsense", fill="white", border="#FCD34D", color="#92400E")
    arrow(d, [(1080, 580), (1080, 640)], color="#F59E0B", width=3, dash=True)
    label(d, 1092, 596, "本地读写", size=17, color="#92400E")

    text(d, 50, 858, "说明：单机部署，采集、分析、存储、界面同机运行；配置与数据分离，便于备份与迁移。",
         size=19, color=GRAY)

    finish(img, W, H, "fig-deployment.png")


# ---------------------------------------------------------------- 看板原型
def fig_dashboard():
    W, H = 1200, 760
    img = new_canvas(W, H, "#F4F6FA")
    d = ImageDraw.Draw(img)

    # 顶栏
    d.rectangle([0, 0, W * S, 56 * S], fill=NAVY)
    text(d, 24, 14, "袋装调料称重数据统计系统", size=22, bold=True, color="white")
    text(d, 1176, 18, "2026-12-10 10:20", size=15, color="#C9D6EA", anchor="ra")

    # 导航
    d.rectangle([0, 56 * S, W * S, 100 * S], fill="white")
    tabs = ["看板", "称重记录", "统计分析", "报表", "设置"]
    x = 24
    for i, t in enumerate(tabs):
        w = 20 + len(t) * 15
        if i == 0:
            text(d, x, 68, t, size=17, bold=True, color=NAVY)
            d.rectangle([x * S, 94 * S, (x + w) * S, 97 * S], fill=NAVY)
        else:
            text(d, x, 68, t, size=17, color="#4B5563")
        x += w + 26

    # KPI
    kpis = [("今日袋数", "12,860", "袋", "环比 +6.2%", "#0F766E"),
            ("今日重量", "1.29", "t", "环比 +5.8%", "#1D4ED8"),
            ("平均袋重", "100.2", "g", "标准差 0.35 g", "#7C3AED"),
            ("合格率", "99.2", "%", "超差 103 袋", "#B45309")]
    for i, (t, v, u, sub, c) in enumerate(kpis):
        x = 24 + i * 288
        shadow_box(d, x, 118, 272, 108)
        text(d, x + 18, 132, t, size=15, color=GRAY)
        text(d, x + 18, 158, v, size=36, bold=True, color=c)
        tw = d.textlength(v, font=font(36, True)) / S
        text(d, x + 24 + tw, 178, u, size=15, color=GRAY)
        text(d, x + 18, 202, sub, size=13, color="#9CA3AF")

    # 趋势图
    shadow_box(d, 24, 244, 700, 268)
    text(d, 44, 258, "近 7 日重量趋势（t）", size=17, bold=True, color=NAVY)
    text(d, 704, 262, "单位：t", size=12, color="#9CA3AF", anchor="ra")

    px0, py0, px1, py1 = 84, 300, 690, 470
    for i in range(5):
        y = py0 + i * (py1 - py0) / 4
        d.line([px0 * S, y * S, px1 * S, y * S], fill="#EEF2F7", width=int(1 * S))
        text(d, px0 - 10, y, f"{1.35 - i * 0.05:.2f}", size=11, color="#9CA3AF", anchor="rm")
    values = [1.18, 1.21, 1.19, 1.25, 1.27, 1.24, 1.29]
    days = ["12-04", "12-05", "12-06", "12-07", "12-08", "12-09", "12-10"]
    pts = []
    for i, v in enumerate(values):
        x = px0 + i * (px1 - px0) / 6
        y = py1 - (v - 1.10) / (1.35 - 1.10) * (py1 - py0)
        pts.append((x, y))
    d.polygon([(p[0] * S, p[1] * S) for p in pts] + [(px1 * S, py1 * S), (px0 * S, py1 * S)],
              fill="#E4EDFB")
    line(d, pts, color="#1D4ED8", width=3)
    for (x, y) in pts:
        d.ellipse([(x - 4) * S, (y - 4) * S, (x + 4) * S, (y + 4) * S], fill="#1D4ED8")
    for i, day in enumerate(days):
        x = px0 + i * (px1 - px0) / 6
        text(d, x, py1 + 14, day, size=11, color="#6B7280", anchor="ma")

    # 班次对比
    shadow_box(d, 744, 244, 432, 268)
    text(d, 764, 258, "班次产量对比（t）", size=17, bold=True, color=NAVY)
    bars = [("白班", 0.52, "#1D4ED8"), ("中班", 0.43, "#3B82F6"), ("夜班", 0.34, "#93C5FD")]
    base = 470
    for i, (name, v, c) in enumerate(bars):
        x = 800 + i * 118
        h = v / 0.60 * 150
        d.rounded_rectangle([x * S, (base - h) * S, (x + 62) * S, base * S], radius=6 * S, fill=c)
        text(d, x + 31, base - h - 20, f"{v:.2f}", size=13, color="#374151", anchor="mm")
        text(d, x + 31, base + 14, name, size=13, color="#6B7280", anchor="ma")

    # 最近记录
    shadow_box(d, 24, 530, 700, 206)
    text(d, 44, 544, "最近称重记录", size=17, bold=True, color=NAVY)
    cols = [44, 150, 250, 350, 470, 600]
    heads = ["完成时间", "实际重量(g)", "产品", "班次", "状态"]
    for i, h in enumerate(heads):
        text(d, cols[i], 580, h, size=13, color="#6B7280")
    rows = [("10:19:52", "100.2", "调料 A", "白班", "有效"),
            ("10:18:31", "99.8", "调料 A", "白班", "有效"),
            ("10:16:04", "96.5", "调料 B", "白班", "超差"),
            ("10:13:47", "100.4", "调料 A", "白班", "有效")]
    for i, r in enumerate(rows):
        y = 608 + i * 30
        for j, c in enumerate(r):
            color = "#B91C1C" if (j == 4 and c == "超差") else "#374151"
            text(d, cols[j], y, c, size=13, color=color)

    # 设备状态
    shadow_box(d, 744, 530, 432, 206)
    text(d, 764, 544, "设备状态", size=17, bold=True, color=NAVY)
    d.ellipse([764 * S, 588 * S, 780 * S, 604 * S], fill="#10B981")
    text(d, 792, 584, "包装机 1# · 在线", size=16, bold=True, color="#065F46")
    info = [("最后通讯", "10:19:58"), ("今日异常", "103 条"), ("重连次数", "0 次"), ("数据库", "3.6 GB")]
    for i, (k, v) in enumerate(info):
        y = 626 + i * 27
        text(d, 764, y, k, size=13, color=GRAY)
        text(d, 1156, y, v, size=13, color="#374151", anchor="ra")

    finish(img, W, H, "fig-dashboard.png")


# ---------------------------------------------------------------- 明细页原型
def fig_records():
    W, H = 1200, 760
    img = new_canvas(W, H, "#F4F6FA")
    d = ImageDraw.Draw(img)

    d.rectangle([0, 0, W * S, 56 * S], fill=NAVY)
    text(d, 24, 14, "袋装调料称重数据统计系统", size=22, bold=True, color="white")
    text(d, 1176, 18, "2026-12-10 10:20", size=15, color="#C9D6EA", anchor="ra")

    d.rectangle([0, 56 * S, W * S, 100 * S], fill="white")
    tabs = ["看板", "称重记录", "统计分析", "报表", "设置"]
    x = 24
    for i, t in enumerate(tabs):
        w = 20 + len(t) * 15
        if i == 1:
            text(d, x, 68, t, size=17, bold=True, color=NAVY)
            d.rectangle([x * S, 94 * S, (x + w) * S, 97 * S], fill=NAVY)
        else:
            text(d, x, 68, t, size=17, color="#4B5563")
        x += w + 26

    # 筛选卡
    shadow_box(d, 24, 112, 1152, 104)
    text(d, 44, 126, "时间范围", size=13, color=GRAY)
    rbox(d, 44, 148, 250, 34, fill="white", outline="#D1D5DB", r=6, width=1)
    text(d, 56, 156, "2026-12-01  至  2026-12-10", size=13, color="#374151")

    text(d, 316, 126, "班次", size=13, color=GRAY)
    rbox(d, 316, 148, 130, 34, fill="white", outline="#D1D5DB", r=6, width=1)
    text(d, 328, 156, "全部", size=13, color="#374151")
    caret(d, 430, 165)

    text(d, 468, 126, "产品", size=13, color=GRAY)
    rbox(d, 468, 148, 150, 34, fill="white", outline="#D1D5DB", r=6, width=1)
    text(d, 480, 156, "全部", size=13, color="#374151")
    caret(d, 602, 165)

    text(d, 640, 126, "状态", size=13, color=GRAY)
    rbox(d, 640, 148, 130, 34, fill="white", outline="#D1D5DB", r=6, width=1)
    text(d, 652, 156, "有效", size=13, color="#374151")
    caret(d, 754, 165)

    text(d, 44, 188, "批次号", size=13, color=GRAY)
    rbox(d, 100, 182, 170, 30, fill="white", outline="#D1D5DB", r=6, width=1)
    text(d, 110, 189, "请输入", size=13, color="#9CA3AF")

    rbox(d, 862, 140, 82, 38, fill=NAVY, outline=NAVY, r=6)
    text(d, 903, 151, "查询", size=14, color="white", anchor="mm")
    rbox(d, 954, 140, 82, 38, fill="white", outline="#D1D5DB", r=6)
    text(d, 995, 151, "重置", size=14, color="#374151", anchor="mm")
    rbox(d, 1046, 140, 110, 38, fill="white", outline="#1D4ED8", r=6)
    text(d, 1101, 151, "导出 Excel", size=14, color="#1D4ED8", anchor="mm")

    # 表格卡
    shadow_box(d, 24, 232, 1152, 448, r=10)
    text(d, 44, 246, "称重记录明细", size=17, bold=True, color=NAVY)
    text(d, 1156, 250, "共 12,860 袋", size=13, color=GRAY, anchor="ra")

    cols = [44, 90, 235, 325, 475, 585, 690, 905]
    heads = ["#", "完成时间", "工位", "实际重量(g)", "产品", "班次", "批次", "状态"]
    hy = 282
    d.rectangle([32 * S, hy * S, 1168 * S, (hy + 34) * S], fill="#EEF3FA")
    for i, h in enumerate(heads):
        text(d, cols[i], hy + 9, h, size=13, bold=True, color="#334155")

    rows = [
        ("1", "12-10 10:19:52", "8#", "100.2", "调料 A", "白班", "B20261210-03", "有效"),
        ("2", "12-10 10:19:51", "1#", "99.8", "调料 A", "白班", "B20261210-03", "有效"),
        ("3", "12-10 10:19:50", "2#", "96.5", "调料 B", "白班", "B20261210-02", "超差"),
        ("4", "12-10 10:19:48", "3#", "100.4", "调料 A", "白班", "B20261210-03", "有效"),
        ("5", "12-10 10:19:47", "4#", "98.6", "调料 A", "白班", "B20261210-03", "有效"),
        ("6", "12-10 10:19:45", "5#", "101.1", "调料 B", "白班", "B20261210-02", "有效"),
    ]
    for i, r in enumerate(rows):
        y = 316 + i * 56
        if i % 2 == 1:
            d.rectangle([32 * S, y * S, 1168 * S, (y + 56) * S], fill="#FAFBFD")
        for j, c in enumerate(r):
            color = "#B91C1C" if (j == 7 and c == "超差") else "#374151"
            if j == 7:
                badge_fill = "#FEE2E2" if c == "超差" else "#DCFCE7"
                badge_text = "#991B1B" if c == "超差" else "#166534"
                d.rounded_rectangle([cols[j] * S, (y + 15) * S, (cols[j] + 60) * S, (y + 39) * S],
                                    radius=12 * S, fill=badge_fill)
                text(d, cols[j] + 30, y + 27, c, size=12, color=badge_text, anchor="mm")
            else:
                text(d, cols[j], y + 18, c, size=13, color=color)
        d.line([32 * S, (y + 56) * S, 1168 * S, (y + 56) * S], fill="#EEF2F7", width=int(1 * S))

    # 分页
    text(d, 44, 700, "共 12,860 袋   每页 100 条", size=13, color=GRAY)
    for i, t in enumerate(["‹", "1", "2", "3", "…", "129", "›"]):
        x = 940 + i * 30
        if t == "1":
            rbox(d, x, 692, 26, 26, fill=NAVY, outline=NAVY, r=5)
            text(d, x + 13, 705, t, size=12, color="white", anchor="mm")
        else:
            text(d, x + 13, 705, t, size=13, color="#4B5563", anchor="mm")

    finish(img, W, H, "fig-records.png")


# ---------------------------------------------------------------- 单次称重曲线
def weight_curve(t, target=25.0, zeta=0.72, wn=0.55):
    """二阶欠阻尼阶跃响应，模拟上秤—爬升—超调—稳定—下料。"""
    if t < 2:
        return 0.0
    if t > 36:
        return max(0.0, target * (1 - (t - 36) / 2.2))
    tr = t - 2
    wd = wn * math.sqrt(1 - zeta * zeta)
    e = math.exp(-zeta * wn * tr)
    v = target * (1 - e * (math.cos(wd * tr) + (zeta * wn / wd) * math.sin(wd * tr)))
    return max(0.0, v)


def vtext(img, x, y, s, size=24, color=GRAY):
    f = font(size)
    bbox = f.getbbox(s)
    tw, th = bbox[2] - bbox[0], bbox[3] - bbox[1]
    tmp = Image.new("RGBA", (tw + 8, th + 8), (255, 255, 255, 0))
    td = ImageDraw.Draw(tmp)
    td.text((4, 4), s, font=f, fill=color)
    tmp = tmp.rotate(90, expand=True)
    img.alpha_composite(tmp, (int(x * S) - tmp.width, int(y * S) - tmp.height // 2))


def fig_curve():
    W, H = 1600, 900
    img = new_canvas(W, H)
    d = ImageDraw.Draw(img)

    x0, x1, y0, y1 = 150, 1530, 80, 760
    xmax, ymax = 40.0, 30.0

    def px(t):
        return x0 + t / xmax * (x1 - x0)

    def py(w):
        return y1 - w / ymax * (y1 - y0)

    # 公差带、稳定区间
    d.rectangle([x0 * S, py(25.25) * S, x1 * S, py(24.75) * S], fill="#E8F5E9")
    d.rectangle([px(22) * S, y0 * S, px(36) * S, y1 * S], fill="#F1F5FD")

    # 网格
    for t in range(0, 41, 5):
        d.line([px(t) * S, y0 * S, px(t) * S, y1 * S], fill="#E5E7EB", width=int(1.2 * S))
        text(d, px(t), y1 + 14, str(t), size=24, color=GRAY, anchor="ma")
    for w in range(0, 31, 5):
        d.line([x0 * S, py(w) * S, x1 * S, py(w) * S], fill="#E5E7EB", width=int(1.2 * S))
        text(d, x0 - 12, py(w), str(w), size=24, color=GRAY, anchor="rm")

    # 目标值
    line(d, [(px(0), py(25)), (px(36), py(25))], color="#2E7D32", width=2, dash=True)
    text(d, x0 + 12, py(26.2), "目标 25.00 kg", size=22, color="#2E7D32")

    # 曲线
    pts = []
    t = 0.0
    while t <= 39:
        pts.append((px(t), py(weight_curve(t) + 0.015 * math.sin(t * 9))))
        t += 0.05
    d.line([(p[0] * S, p[1] * S) for p in pts], fill="#1D4ED8", width=int(3.2 * S), joint="curve")

    # 峰值、上升时间
    peak_t = max((t for t in [i * 0.05 for i in range(800)] if t >= 2), key=lambda tt: weight_curve(tt))
    peak_w = weight_curve(peak_t)
    t90 = next(tt for tt in [i * 0.05 for i in range(800)]
               if tt >= 2 and weight_curve(tt) >= 22.5)

    # 上升时间双箭头
    y_arrow = 27.0
    d.line([px(2) * S, py(y_arrow) * S, px(t90) * S, py(y_arrow) * S], fill="#7C3AED", width=int(2 * S))
    for xx, sgn in ((px(2), 1), (px(t90), -1)):
        d.polygon([(xx * S, py(y_arrow) * S),
                   ((xx + sgn * 12) * S, (py(y_arrow) + 6) * S),
                   ((xx + sgn * 12) * S, (py(y_arrow) - 6) * S)], fill="#7C3AED")
    label(d, (px(2) + px(t90)) / 2 - 80, py(y_arrow) - 42, "上升时间 5.5 s", size=23, color="#6D28D9")

    # 稳定判定竖线
    line(d, [(px(22), y0), (px(22), y1)], color="#F59E0B", width=2, dash=True)
    text(d, px(22) + 12, y0 + 14, "稳定判定 / 记录时刻", size=22, color="#B45309")

    # 标注
    text(d, px(2) + 16, py(1.6) - 58, "起称 t₀\n（含 2 s 预触发）", size=23, color=NAVY, bold=True)
    arrow(d, [(px(2) + 90, py(1.6) - 10), (px(2) + 8, py(0.7))], color=NAVY, width=2, size=9)

    text(d, px(peak_t) + 22, py(peak_w) - 96, f"峰值 {peak_w:.2f} kg\n超调 {peak_w - 25:.2f} kg",
         size=23, color="#B91C1C", bold=True)
    arrow(d, [(px(peak_t) + 18, py(peak_w) - 44), (px(peak_t) + 2, py(peak_w) - 8)],
          color="#B91C1C", width=2, size=9)

    label(d, px(29) - 80, py(23.5) + 14, "稳定段  σ = 0.012 kg", size=22, color="#1D4ED8")
    d.line([px(22) * S, py(23.5) * S, px(36) * S, py(23.5) * S], fill="#1D4ED8", width=int(2 * S))
    for xx in (px(22), px(36)):
        d.line([xx * S, py(23.5) * S, xx * S, py(23.2) * S], fill="#1D4ED8", width=int(2 * S))

    text(d, px(36) - 30, py(10), "下料", size=23, color=GRAY, bold=True)
    arrow(d, [(px(36) + 30, py(11)), (px(37.2), py(3))], color=GRAY, width=2, size=9)

    # 轴标签
    text(d, (x0 + x1) / 2, y1 + 48, "时间（s）", size=26, color=INK, anchor="ma")
    vtext(img, 50, (y0 + y1) / 2 + 40, "重量（kg）", size=26, color=INK)

    # 图例
    lx, ly = x0 + 10, 22
    rbox(d, lx - 10, ly - 14, 540, 50, fill="white", outline="#E5E7EB", width=1, r=8)
    d.line([(lx + 8) * S, (ly + 12) * S, (lx + 48) * S, (ly + 12) * S], fill="#1D4ED8", width=int(3 * S))
    text(d, lx + 58, ly + 1, "重量曲线", size=22, color=INK)
    line(d, [(lx + 190, ly + 12), (lx + 230, ly + 12)], color="#2E7D32", width=2, dash=True)
    text(d, lx + 244, ly + 1, "目标值", size=22, color=INK)
    d.rectangle([(lx + 330) * S, (ly + 2) * S, (lx + 370) * S, (ly + 22) * S], fill="#E8F5E9")
    text(d, lx + 388, ly + 1, "公差带", size=22, color=INK)

    finish(img, W, H, "fig-curve.png")


# ---------------------------------------------------------------- 记录详情原型
def fig_detail():
    W, H = 1200, 760
    img = new_canvas(W, H, "#F4F6FA")
    d = ImageDraw.Draw(img)

    d.rectangle([0, 0, W * S, 56 * S], fill=NAVY)
    text(d, 24, 14, "PLC 称重数据统计系统", size=22, bold=True, color="white")
    text(d, 1176, 18, "2026-12-10 10:20", size=15, color="#C9D6EA", anchor="ra")

    d.rectangle([0, 56 * S, W * S, 100 * S], fill="white")
    tabs = ["看板", "称重记录", "统计分析", "报表", "设置"]
    x = 24
    for i, t in enumerate(tabs):
        w = 20 + len(t) * 15
        if i == 1:
            text(d, x, 68, t, size=17, bold=True, color=NAVY)
            d.rectangle([x * S, 94 * S, (x + w) * S, 97 * S], fill=NAVY)
        else:
            text(d, x, 68, t, size=17, color="#4B5563")
        x += w + 26

    text(d, 24, 112, "称重记录详情", size=20, bold=True, color=NAVY)
    text(d, 160, 118, "#20261210-001286  ·  1# 称重台", size=13, color=GRAY)

    for i, (t, v, u) in enumerate([("净重", "25.00", "kg"), ("峰值", "25.96", "kg"),
                                   ("上升时间", "5.5", "s"), ("稳定时间", "11.0", "s")]):
        x = 24 + i * 288
        shadow_box(d, x, 146, 272, 76)
        text(d, x + 16, 158, t, size=13, color=GRAY)
        text(d, x + 16, 180, v, size=26, bold=True, color=NAVY)
        tw = d.textlength(v, font=font(26, True)) / S
        text(d, x + 22 + tw, 192, u, size=13, color=GRAY)

    # 曲线卡
    shadow_box(d, 24, 238, 760, 306)
    text(d, 44, 252, "重量曲线", size=16, bold=True, color=NAVY)
    text(d, 120, 256, "采样间隔 100 ms · 共 312 点 · 时长 31.2 s", size=12, color=GRAY)

    cx0, cx1, cy0, cy1 = 96, 756, 290, 500
    xmax, ymax = 40, 30

    def px(t):
        return cx0 + t / xmax * (cx1 - cx0)

    def py(w):
        return cy1 - w / ymax * (cy1 - cy0)

    d.rectangle([cx0 * S, py(25.25) * S, cx1 * S, py(24.75) * S], fill="#E8F5E9")
    d.rectangle([px(22) * S, cy0 * S, px(36) * S, cy1 * S], fill="#F7F9FD")
    for t in range(0, 41, 10):
        d.line([px(t) * S, cy0 * S, px(t) * S, cy1 * S], fill="#EEF1F6", width=int(1 * S))
        text(d, px(t), cy1 + 8, str(t), size=11, color="#9CA3AF", anchor="ma")
    for w in range(0, 31, 10):
        d.line([cx0 * S, py(w) * S, cx1 * S, py(w) * S], fill="#EEF1F6", width=int(1 * S))
        text(d, cx0 - 8, py(w), str(w), size=11, color="#9CA3AF", anchor="rm")

    line(d, [(px(0), py(25)), (px(36), py(25))], color="#2E7D32", width=1.5, dash=True)
    pts = []
    t = 0.0
    while t <= 39:
        pts.append((px(t), py(weight_curve(t) + 0.015 * math.sin(t * 9))))
        t += 0.08
    d.line([(p[0] * S, p[1] * S) for p in pts], fill="#1D4ED8", width=int(2.4 * S), joint="curve")
    line(d, [(px(22), cy0), (px(22), cy1)], color="#F59E0B", width=1.5, dash=True)
    text(d, px(22) + 6, cy0 + 8, "记录", size=11, color="#B45309")
    text(d, px(8.6), py(28.3) - 6, "峰值 25.96", size=11, color="#B91C1C")
    text(d, px(23), py(24.3), "目标 25.00", size=11, color="#2E7D32")
    text(d, (cx0 + cx1) / 2, cy1 + 26, "时间（s）", size=11, color=GRAY, anchor="ma")

    # 记录信息
    shadow_box(d, 800, 238, 376, 306)
    text(d, 820, 252, "记录信息", size=16, bold=True, color=NAVY)
    info = [("称重时间", "2026-12-10 10:19:52"), ("产品", "产品 A"),
            ("班次", "白班"), ("车牌", "苏A·12345"), ("操作员", "张伟")]
    for i, (k, v) in enumerate(info):
        y = 286 + i * 30
        text(d, 820, y, k, size=12, color=GRAY)
        text(d, 1060, y, v, size=12, color="#374151")
    d.line([820 * S, 440 * S, 1156 * S, 440 * S], fill="#EEF1F6", width=int(1 * S))
    text(d, 820, 452, "过程指标", size=14, bold=True, color=NAVY)
    metrics = [("超调量", "0.96 kg"), ("稳定段标准差", "0.012 kg"), ("采样点数", "312")]
    for i, (k, v) in enumerate(metrics):
        y = 482 + i * 24
        text(d, 820, y, k, size=12, color=GRAY)
        text(d, 1156, y, v, size=12, color="#374151", anchor="ra")

    # 对比卡
    shadow_box(d, 24, 556, 760, 180)
    text(d, 44, 570, "同产品最近 5 次曲线对比", size=16, bold=True, color=NAVY)
    ox0, ox1, oy0, oy1 = 64, 740, 600, 706

    def opx(t):
        return ox0 + t / 30 * (ox1 - ox0)

    def opy(w):
        return oy1 - w / 27 * (oy1 - oy0)

    for t in range(0, 31, 10):
        d.line([opx(t) * S, oy0 * S, opx(t) * S, oy1 * S], fill="#EEF1F6", width=int(1 * S))
        text(d, opx(t), oy1 + 4, str(t), size=9, color="#9CA3AF", anchor="ma")
    for zeta, wn, color_ in [(0.55, 0.60, "#93C5FD"), (0.70, 0.55, "#60A5FA"),
                             (0.85, 0.50, "#BFDBFE"), (0.62, 0.58, "#3B82F6"),
                             (0.78, 0.52, "#2563EB")]:
        pp = []
        t = 0.0
        while t <= 30:
            pp.append((opx(t), opy(weight_curve(t, zeta=zeta, wn=wn))))
            t += 0.2
        d.line([(p[0] * S, p[1] * S) for p in pp], fill=color_, width=int(1.4 * S))
    line(d, [(ox0, opy(25)), (ox1, opy(25))], color="#2E7D32", width=1.2, dash=True)
    text(d, ox0, oy1 + 16, "时间（s）", size=9, color="#9CA3AF")

    # 质量标记
    shadow_box(d, 800, 556, 376, 180)
    text(d, 820, 570, "质量标记与操作", size=16, bold=True, color=NAVY)
    for i, (label_, fill, fg) in enumerate([("有效", "#DCFCE7", "#166534"),
                                            ("曲线完整", "#DBEAFE", "#1E40AF")]):
        x = 820 + i * 96
        d.rounded_rectangle([x * S, 598 * S, (x + 84) * S, 620 * S], radius=10 * S, fill=fill)
        text(d, x + 42, 609, label_, size=11, color=fg, anchor="mm")
    for i, (t, primary) in enumerate([("导出 CSV", False), ("打印", False), ("作废", True)]):
        x = 820 + i * 118
        rbox(d, x, 650, 106, 34, fill="white", outline="#EF4444" if primary else "#D1D5DB", r=6, width=1)
        text(d, x + 53, 667, t, size=12, color="#B91C1C" if primary else "#374151", anchor="mm")
    text(d, 820, 700, "备注：曲线用于过程追溯，不可编辑。", size=10, color="#9CA3AF")

    finish(img, W, H, "fig-detail.png")


if __name__ == "__main__":
    fig_architecture()
    fig_flow()
    fig_deployment()
    fig_dashboard()
    fig_records()
    fig_curve()
    fig_detail()
