# 称重传感器精度验证与稳定性分析系统

对**实际产品**逐袋称重，记录每一袋的实际重量和完整曲线，按产品分类统计；由人结合统计结果和曲线趋势判断传感器精度。系统只提供数据和参考判据，不替人下“合格/不合格”结论。

![界面截图](docs/images/app.png)

## 已实现功能

- **连续产品称重**：开始记录后等待产品，检测到重量上升或收到 GPIO 触发即测量，稳定后记录一袋，产品取下后自动进入下一袋，直到手动停止
- **GPIO 触发**：订阅 GPIO 服务的输入事件 PUB（`tcp://127.0.0.1:5577`，旁路，可与视觉主控并存），同时可选作为上游 REP（`5570`）应答 `accepted / busy / ignored`；两条通道按 `request_id` 去重，一次触发只计一袋
- **产品管理**：界面可新增/修改/删除产品，每个产品维护名称、参考重量、公差；数据按产品分类
- **界面**：测试运行、测量记录（含曲线详情）、稳定性分析、设置；无系统标题栏，右上角提供“重启/退出”
- **重启**：Linux 插件由 `start.sh` 通过退出码 77 重新拉起；Windows 开发环境自动拉起新进程
- **采集**：20 ms 轮询；Modbus RTU（FC03）直连数字重量变送器 + 模拟传感器；断线重试
- **判定**：200 ms 滑动窗口、极差 ≤ 20 mg、斜率 ≤ 50 mg/s；稳定后 200 ms 保持窗口取值；5 s 超时记“不稳定”
- **记录**：每条记录含实际重量、偏差、稳定时长、曲线；记录页可按**产品**和**日期**筛选（默认近 7 天，可切今天/全部），选中后可查看该袋曲线与详情
- **统计**：实时均值、样本标准差、极差、偏差；分析页按产品汇总；人工判断精度
- **配置**：`config/standards.json` 保存产品与判据，界面保存后 500 ms 热加载
- **Linux**：已产出 `linux-x64` 自包含发布包

## 快速开始

```bash
dotnet build
dotnet run --project showData
```

默认使用模拟传感器和 3 个示例产品（产品 A 5 g、产品 B 10 g、产品 C 100 g）。选择产品 → 点“开始记录”，模拟器会自动“放上/取下”产品，持续产生记录。

运行单元测试：

```bash
dotnet test
```

## 产品与统计口径

- 产品在“设置 → 产品与参考重量”中维护，参考重量由你手动输入（g）；
- 每袋记录都会关联当前选中的产品；
- 统计只纳入状态为“有效”的记录；不稳定记录保留曲线，但不进入均值/σ；
- 分析页按产品分组展示样本数、均值、偏差、标准差、极差；
- “参考最小稳定重量”只是按当前判据算出的参考值，最终精度结论由人判断。

## 配置

首次运行生成：

```
config/standards.json    # 产品、参考重量、公差、判据
config/appsettings.json  # 采集模式、串口参数、寄存器地址、采样周期
data/weighsense.db       # SQLite 数据库
```

结构示例：

```json
{
  "schemaVersion": 1,
  "criteria": {
    "sigmaLimitG": 0.02,
    "rangeLimitG": 0.05,
    "minSamples": 30,
    "emptyDetectMs": 3000,
    "stableBandMg": 20,
    "stableWindowMs": 200,
    "holdAfterStableMs": 200,
    "slopeLimitMgS": 50,
    "maxMeasureMs": 5000,
    "measureTimeoutMs": 8000,
    "startWeightMg": 500
  },
  "standards": [
    { "id": "P1", "name": "产品 A", "nominalG": 5, "toleranceG": 0.1, "repeatCount": 1, "enabled": true }
  ]
}
```

### 单次测量的四层超时

| 层级 | 配置项 | 默认值 | 含义 |
|---|---|---|---|
| 单次串口读 | `sensor.readTimeoutMs`（appsettings.json） | 500 ms | 一次 Modbus 读无应答即失败，1 秒后重试，无限重试 |
| 空转 | `criteria.emptyDetectMs` | 3000 ms | 触发后重量始终 < `startWeightMg`，记「空转」 |
| 不稳定 | `criteria.maxMeasureMs` | 5000 ms | 有数据但稳不住，记「不稳定」 |
| 兜底看门狗 | `criteria.measureTimeoutMs` | 8000 ms | **连样本都没有**时（传感器全哑），超时取消测量并强制记「不稳定」 |

`measureTimeoutMs` 决定"触发后多久没读到数据就算超时"：

- 写 `0`（或负数、或缺省该键）= **自动**，取 `maxMeasureMs + 3000`，并跟随 `maxMeasureMs` 变化；
- 写具体毫秒数 = 固定值，独立于 `maxMeasureMs`；
- 建议不小于 `maxMeasureMs`，否则会先于判据自身的测量窗口超时。

注意：空转与不稳定两层由**样本驱动**，一次样本都没有时它们不会触发，只有 `measureTimeoutMs` 这层兜底能把测量结束掉。

上表这些参数**都能在设置页里改**：

- 「采集设置」→ 采样周期 / 读取超时（`sensor.readTimeoutMs`，保存后需重启）；
- 「判据与超时」→ 空转判定、最长测量、兜底超时、起称重量、稳定带宽/窗口/保持、斜率上限、最少样本数、σ 上限、极差上限（保存后写入 `standards.json`，**下一袋触发起生效**，无需重启）；
- 「采集设置」→ GPIO **REP 监听地址**与 **订阅地址**（保存后需重启）。

`standards.json` 改动后 500 ms 内热加载，**从下一袋触发起生效**，不需要重启程序，也不需要停止当前的连续称重。

### 切换到真实传感器（Y201 数字重量变送器 / Modbus RTU）

```json
{
  "sensor": {
    "mode": "ModbusRtu",
    "sensorName": "称重传感器",
    "capacityMg": 2000000,
    "resolutionMg": 1000,
    "portName": "COM3",
    "baudRate": 9600,
    "dataBits": 8,
    "parity": "None",
    "stopBits": "One",
    "slaveId": 1,
    "readTimeoutMs": 500,
    "startAddress": 80,
    "registerCount": 2,
    "dataType": "Int32",
    "wordOrder": "HighLow",
    "scale": 1000.0,
    "pollIntervalMs": 20
  },
  "trigger": {
    "mode": "Gpio",
    "bindEndpoint": "tcp://*:5570",
    "pinName": "I1"
  }
}
```

- `mode`：`Simulator`（模拟传感器）或 `ModbusRtu`（真实传感器）；
- `portName`：Windows 如 `COM3`，Linux 如 `/dev/ttyUSB0`；
- `baudRate` / `dataBits` / `parity` / `stopBits` / `slaveId`：必须与变送器 F7 通信参数一致。出厂默认 9600、8-n-1、站号 1；
- `startAddress` / `registerCount`：Y201 毛重为 40081-40082，即十进制 **80 起 2 个**寄存器；
- `dataType` / `wordOrder`：Y201 为 `Int32` + `HighLow`（32 位有符号、高字在前，负数按补码）；
- `scale`：原始值 × scale = 毫克（mg），**按变送器分度填**：分度 0.01 g → `10`，0.1 g → `100`，1 g → `1000`。现场这台 Y201 的「称台分度」寄存器 `0x0058` 读到 `0x000C`，即 1 g，对应 `scale = 1000`（146 g 砝码读数正好 146）；
- `capacityMg` / `resolutionMg`：量程与分度（mg），取自变送器「最大称量」`0x0056` 与「称台分度」`0x0058`。现场读到 2000 g / 1 g，故填 `2000000` / `1000`；
- `pollIntervalMs`：采样周期，10—50 ms；
- `readTimeoutMs`：单次读串口超时，设备应答慢时放宽。

变送器侧要确认：

- F7-01 协议类型 = `rtu`（Modbus RTU），F7-06 CRC 校验项保持默认关闭；
- 波特率提高后同样要改这里。**定时上限按实测**：9600 下一次「读 2 个寄存器」收发约 37 ms，稳态天花板约 27 Hz，所以 `pollIntervalMs = 20`（期望 50 Hz）实际只能跑到约 17 Hz；要真跑到 50 Hz，需把 F7-02 与这里同时改成 ≥38400（38400 约 5 ms/次）；
- **RS485 只能有一个主站**：若原 PLC 正在读这台变送器，必须先断开 PLC 的 485 接线（或改由 PLC 转发），否则两个主站互斥，谁都读不到。

装好线以后用设置页的「**测试读取**」验收，不需要先保存配置：

- 点一下开始按当前界面参数连续读，实时显示重量（大字号），下面一行是本次统计：原始计数、样本数、均值、极差、标准差、实际帧率；
- 再点一下（按钮变成「停止测试」）结束，并给出本次样本数与用时；
- 采集正在运行时不做二次开串口，直接复用采集线程的样本，所以不会出现「串口被占用」；
- 报错会翻译成可执行的动作：串口不存在（查 USB 转接器 / 点「刷新串口」）、串口被占用（先停止采集）、读取超时（查波特率、站号、A/B 接线）。

### 屏幕输入法（kiosk 无系统输入法时）

Ubuntu Server / kiosk 镜像一般不装输入法，`TextBox` 既没法打字也没法改数。程序内置了屏幕键盘，**不需要装 fcitx/ibus**：

- 任何**可编辑文本框**获得焦点时，键盘自动出现在窗口底部（内容区自动收缩，不遮挡正在编辑的控件）；
- 按键只有数字、英文（`大写` 切换大小写）和一页常用符号：
  `! @ # $ % ^ & * ( )` / `- _ = + [ ] { } < >` / `; : ' " , . / ? | \`；
- 底部固定 `符号`/`英文` 切页、`空格`、`退格`、`清空`、`完成`（收起键盘）；
- 右上角「键盘」按钮可随时重新呼出（接着编辑上次的文本框），再点一次收起；
- 按键 `Focusable=false`，点击键盘**不会**让文本框失焦，光标位置和选区保持不变；
- 编辑逻辑在 `showData/Services/Input/TextEditing.cs`（纯函数，有单测），控件是 `showData/Controls/SoftKeyboard.cs`。

窗口打开时会把自身尺寸钳进屏幕工作区并重新居中：1280×720、150% 缩放这类小屏也不会再把底部的键盘挤到屏幕外。

### 切换到真实 PLC（已移除）

采集层已改为直连变送器，`ModbusTcp` 客户端与其配置段（`plc.ipAddress` / `plc.port` 等）已删除。旧配置文件里的 `plc` 段会被忽略，程序只读 `sensor` 段；现场若仍由 PLC 负责采集，需要 PLC 侧转发或自行改造，本程序不再支持。

- `trigger.mode`：`Weight`（重量上升触发）或 `Gpio`（GPIO 服务触发）；
- `trigger.bindEndpoint`：本程序作为 REP 绑定的地址，必须与 GPIO 服务的 `zmq.trigger_request_endpoint` 对应；
- `trigger.pinName`：只接受该逻辑输入口（如 `I1`），留空表示接受任意口。

- 切换采集模式后需重启程序生效。

## 触发方式（Weight / GPIO）

采集**默认关闭**：程序启动后不会打开串口、也不会刷新实时重量；点“开始记录”后才打开采集并开始检测，点“停止”后再次关闭。

- **Weight**：开始记录后等待重量超过 `startWeightMg` 再测量；
- **Gpio**：开始记录后等待 GPIO 服务的 `gpio/input/trigger`，收到后立即开始一袋测量。

GPIO 集成同时支持**两条通道**，与 `/home/qt/win/auto-feeding` 的 AutoFeeding 插件做法一致：

```text
① SUB（主用，旁路，可与视觉主控并存）
GPIO 服务 (PUB, bind tcp://*:5577)
        ↓  单帧 JSON {"topic":"gpio/input/trigger","pin_name":"I1",...}
本程序 (SUB, connect tcp://127.0.0.1:5577，空前缀订阅 + 按 topic 字段过滤)

② REP（可选，一问一答；端口常被视觉主控占用，绑定失败自动降级）
GPIO 服务 (REQ, connect tcp://127.0.0.1:5570)
        ↓  {"topic":"gpio/input/trigger","pin_name":"I1",...}
本程序 (REP, bind tcp://*:5570)
        ↓  {"status":"accepted" | "busy" | "ignored"}
```

- `accepted`：已受理，后台开始测量，不阻塞 GPIO 的 100 ms 快速应答；
- `busy`：上一袋还在测量或产品未取下，GPIO 会输出剔除脉冲（**仅 REP 通道具备该语义**）；
- `ignored`：未开始记录，或触发口与 `pinName` 不匹配。

两条通道携带**同一个** `request_id`（`gpio-<ts_ms>-<pin_line>`），内部按 `request_id` 去重：
一次物理触发只测量一次，后到的那条通道回放首次判定，不会重复计袋。

- `subscribeEndpoint` 留空 = 不订阅（仅 REP）；
- `bindEndpoint` 留空 = 不监听（仅订阅）；
- 机器上有视觉主控 `main-service` 占用 5570 时，用订阅即可，无需停任何服务。

触发口使用 `pin_name`（I1~I4）做业务判别，不使用随芯片组变化的 `pin_line`。测量开始后如果重量一直不上升，会按空转记录（`emptyDetectMs`）。

GPIO 服务侧需要确认：

- 触发输入口 `inputs[].role` 为 `trigger`（默认）；
- `zmq.trigger_request_endpoint` 指向本程序 `trigger.bindEndpoint` 所在主机和端口（默认 `tcp://127.0.0.1:5570`）；
- 如果配置了 `trigger.pinName`，GPIO 上报的 `pin_name` 必须一致（如 `I1`）。

> 当前接入的是 trigger 通道（5570）；done 通道（5585）和输出控制（5571）尚未接入。忙剔除由 GPIO 服务自己完成，本程序不需要额外发剔除命令。

![GPIO 触发](docs/images/gpio.png)

## Linux 部署

```bash
dotnet publish showData/showData.csproj -c Release -r linux-x64 --self-contained true -o publish/linux-x64

sudo mkdir -p /opt/weighsense /etc/weighsense /var/lib/weighsense
sudo cp -r publish/linux-x64/* /opt/weighsense/
sudo chown -R weighsense:weighsense /opt/weighsense /etc/weighsense /var/lib/weighsense
```

开机自启（桌面会话）：

```bash
mkdir -p ~/.config/autostart
cat > ~/.config/autostart/weighsense.desktop <<'EOF'
[Desktop Entry]
Type=Application
Name=WeighSense
Exec=/opt/weighsense/showData
X-GNOME-Autostart-enabled=true
EOF
```

中文字体：

```bash
sudo apt install fonts-noto-cjk
```

详见 `docs/称重传感器精度验证与稳定性分析系统-系统设计文档-V2.0.pdf` 第 8 章。

## 项目结构

```
showData/
  Models/        产品、参考重量、测量记录、配置模型
  Services/      采集、判定、曲线压缩、SQLite 仓储、分析、连续称重
  Services/Sensor/  Modbus RTU 客户端与模拟传感器
  ViewModels/    MVVM 页面模型
  Views/         Avalonia 界面
  Controls/      自绘曲线控件
showData.Tests/  xUnit 单元测试（判定、压缩、统计、配置）
docs/            系统设计文档与截图
```

## 内置到主程序（/home/qt/win 插件）

主程序会自动扫描 `/home/qt/win/*/start.sh` + `readme.txt`，满足约定的目录会显示为“其他程序”卡片，不需要改主程序。

构建安装包：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\build-plugin.ps1
```

生成 `dist/weighing-verification-linux-x64.tar.gz`，包含：

```
weighing-verification/
  install.sh
  start.sh
  readme.txt
  WeighSense/
    showData
    appsettings.json
    standards.json
    data/
```

在设备上安装：

```bash
tar -xzf weighing-verification-linux-x64.tar.gz
sudo bash weighing-verification/install.sh
```

安装目标为 `/home/qt/win/weighing-verification`，运行用户 `qt`；主程序“其他程序”页会出现“称重传感器精度验证”卡片。启动脚本使用工作区 4，退出后自动切回主程序工作区。

`WeighSense/appsettings.json`、`WeighSense/standards.json` 存放配置，`WeighSense/data/` 存放数据库；升级时这三个位置保留，首次安装使用发布包内的默认配置（`trigger.mode=Gpio`、`subscribeEndpoint=tcp://127.0.0.1:5577`、`bindEndpoint=tcp://*:5570`）。

## 数据导出与前端分析

### 导出

「测量记录」页右上角 **导出** 按钮，按**当前筛选条件**（产品 + 日期范围）导出两份文件到程序目录下的 `export/`：

| 文件 | 内容 | 用途 |
|---|---|---|
| `weighsense-<时间戳>.json` | 全部记录（含每袋完整曲线）+ 产品清单 + 判据 | 前端分析页 |
| `weighsense-<时间戳>.csv` | 汇总（不含曲线），UTF-8 带 BOM | Excel 直接双击打开 |

用固定目录而不是文件选择对话框，因为 kiosk 环境（无 xdg-desktop-portal）下系统文件选择器常常不可用。导出完成后界面会显示完整路径。

JSON 结构（重量单位统一为 **mg 整数**）：

```json
{
  "schemaVersion": 1,
  "exportedAt": "2026-12-12T14:50:00+08:00",
  "range": { "productId": null, "from": null, "toExclusive": null, "count": 420 },
  "criteria": { "maxMeasureMs": 5000, "measureTimeoutMs": 8000, "...": "..." },
  "products": [{ "id": "P1", "name": "产品 A", "nominalG": 5, "toleranceG": 0.1, "enabled": true }],
  "measurements": [{
    "id": 1, "productId": "P1", "productName": "产品 A",
    "nominalMg": 5000, "weightMg": 5003, "deviationMg": 3,
    "status": "Valid", "statusText": "有效", "measuredAt": "2026-12-11T08:00:09+08:00",
    "stableMs": 420, "sampleCount": 61, "stableStdMg": 3, "peakMg": 5012, "minMg": 4990,
    "curve": [[0, 10], [20, 4800], "..."]
  }]
}
```

### 分析页

`analysis/index.html`：纯静态页，ECharts 已本地化（`analysis/echarts.min.js`），**离线可用、数据不上传**。浏览器直接打开，把导出的 JSON 拖进去即可；也可以一次拖多个文件合并分析。

| 页签 | 内容 |
|---|---|
| 总览 | 记录总数 / 有效 / 不稳定 / 空转 / 平均偏差 / σ / 合格率；各产品记录构成（堆叠柱） |
| 单产品分析 | 偏差分布直方图（带均值线）、逐袋偏差趋势（带 ±2σ 参考线）、重量曲线叠加（可选条数） |
| 多产品对比 | 各产品 平均偏差 / σ / 极差 对比柱、偏差分布箱线图、合格率对比、汇总表 |

统计口径：

- **均值 / σ / 极差**只纳入状态为 `Valid`（有效）的记录，与主程序分析页一致；
- **合格** = 有效记录 且 `|偏差| ≤ 产品公差`（公差取 `standards.json` 里的 `toleranceG`）；
- 曲线叠加默认取最近 8 条有效记录，可在页面上调整（1–40）。

联调用的样例数据：

```bash
cd analysis/sample && python3 make_sample.py sample-export.json 420
```

生成的 `sample-export.json` 可直接拖进分析页。用本地静态服务器时也支持 `index.html?data=sample/sample-export.json` 自动载入（`file://` 下浏览器禁止 fetch，只能用拖放）。

## 当前限制

- Modbus RTU 只实现 FC03 读取保持寄存器（Y201 毛重 40081-40082）；起始地址、字序、量纲需现场标定，改完用设置页“测试连接”回显原始值。
- 串口为独占资源：本程序打开串口期间，同机其它软件（含串口助手）打不开；RS485 上也只能有它一个主站。
- GPIO 只接入了 trigger 通道（SUB `5577` + REP `5570`）；done 通道的 REQ（`5585`）和输出控制（`5571`）未接入。订阅会收到 `gpio/input/done`，但只做忽略、不参与测量；忙剔除（GPIO 输出剔除脉冲）只在 REP 通道生效，纯订阅模式下不产生剔除脉冲。
- 分析按产品累计全部有效记录，暂未提供按时间段/批次筛选、清空测试数据和 Excel/CSV 导出。
- 多传感器对比尚未做界面。
- 系统设计文档仍按“标准重量/砝码”表述，代码已改为“产品称重”，文档需要下一轮同步。
- 系统设计文档第 4/5 章仍按“Modbus TCP + 信捷 PLC”编写，采集代码已改为 Modbus RTU 直连变送器，文档需要下一轮同步。
