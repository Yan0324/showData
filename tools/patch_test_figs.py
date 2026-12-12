# -*- coding: utf-8 -*-
import io
import os

P = os.path.join(os.path.dirname(os.path.abspath(__file__)), "make_diagrams.py")
s = io.open(P, encoding="utf-8").read()


def rep(old, new):
    global s
    if old not in s:
        raise SystemExit("NOT FOUND: " + old[:70])
    s = s.replace(old, new, 1)


# 架构：分层组件
rep('''         ["实时监控", "称重记录", "统计分析", "报表中心", "系统设置"]),''',
    '''         ["测试运行", "测量记录", "稳定性分析", "传感器对比", "系统设置"]),''')
rep('''         ["采集调度", "曲线采集", "称重判定", "记录服务", "统计服务", "导出服务", "权限审计"]),''',
    '''         ["采集调度", "曲线采集", "稳定判定", "会话管理", "分析服务", "配置管理"]),''')
rep('''         ["称重模型", "班次规则", "指标口径", "异常规则", "产品公差"]),''',
    '''         ["传感器", "标准重量", "测量记录", "判据模型", "指标口径"]),''')
rep('''         ["Modbus TCP\\n客户端", "SQLite 仓储", "曲线编码", "Serilog 日志", "Excel 导出", "配置中心"]),''',
    '''         ["Modbus TCP\\n客户端", "SQLite 仓储", "曲线编码", "Serilog 日志", "配置中心"]),''')
rep('''    ext = ["信捷 PLC\\nD100 称重值", "称重传感器\\n/ 称重仪表", "Windows\\n工控机", "文件系统\\n/ 打印机"]''',
    '''    ext = ["信捷 PLC\\nD100 称重值", "称重传感器\\n/ 称重仪表", "Linux\\n工控机", "文件系统\\n/ 导出"]''')
rep('''         "PLC(D100)  →  Modbus TCP  →  采集调度  →  曲线缓冲  →  判定  →  压缩存储  →  统计 / 曲线分析  →  看板 / 明细",''',
    '''         "PLC(D100)  →  Modbus TCP  →  采集调度  →  曲线缓冲  →  稳定判定  →  压缩存储  →  会话统计 / 稳定性分析  →  测试与对比",''')

# 部署：Linux
start = s.index("    # 工控机\n")
end = s.index('    finish(img, W, H, "fig-deployment.png")')
new_block = '''    # 工控机（Linux）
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
    label(d, 745, 356, "Modbus TCP\\n端口 502", size=17, color="#0F766E")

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

'''
s = s[:start] + new_block + s[end:]

io.open(P, "w", encoding="utf-8").write(s)
print("architecture/deployment patched")
