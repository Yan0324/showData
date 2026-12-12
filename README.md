# 称重传感器精度验证与稳定性分析系统

对**实际产品**逐袋称重，记录每一袋的实际重量和完整曲线，按产品分类统计；由人结合统计结果和曲线趋势判断传感器精度。系统只提供数据和参考判据，不替人下“合格/不合格”结论。

![界面截图](docs/images/app.png)

## 已实现功能

- **连续产品称重**：开始记录后等待产品，检测到重量上升或收到 GPIO 触发即测量，稳定后记录一袋，产品取下后自动进入下一袋，直到手动停止
- **GPIO 触发**：作为 GPIO 服务的 ZeroMQ 上游 REP，接收 `gpio/input/trigger`，按 `accepted / busy / ignored` 快速应答；忙时由 GPIO 输出剔除脉冲
- **产品管理**：界面可新增/修改/删除产品，每个产品维护名称、参考重量、公差；数据按产品分类
- **界面**：测试运行、测量记录（含曲线详情）、稳定性分析、设置；无系统标题栏，右上角提供“重启/退出”
- **重启**：Linux 插件由 `start.sh` 通过退出码 77 重新拉起；Windows 开发环境自动拉起新进程
- **采集**：20 ms 轮询；Modbus TCP FC03 客户端 + 模拟传感器；断线重试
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
config/appsettings.json  # 采集模式、PLC 地址、端口、采样周期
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
    "startWeightMg": 500
  },
  "standards": [
    { "id": "P1", "name": "产品 A", "nominalG": 5, "toleranceG": 0.1, "repeatCount": 1, "enabled": true }
  ]
}
```

### 切换到真实 PLC

```json
{
  "plc": {
    "mode": "ModbusTcp",
    "ipAddress": "192.168.1.10",
    "port": 502,
    "unitId": 1,
    "startAddress": 100,
    "dataType": "Int16",
    "wordOrder": "LowHigh",
    "scale": 1.0,
    "pollIntervalMs": 20
  },
  "trigger": {
    "mode": "Gpio",
    "bindEndpoint": "tcp://*:5570",
    "pinName": "I1"
  }
}
```

- `trigger.mode`：`Weight`（重量上升触发）或 `Gpio`（GPIO 服务触发）；
- `trigger.bindEndpoint`：本程序作为 REP 绑定的地址，必须与 GPIO 服务的 `zmq.trigger_request_endpoint` 对应；
- `trigger.pinName`：只接受该逻辑输入口（如 `I1`），留空表示接受任意口。

- `scale`：原始值 × scale = 毫克（mg）。例如 PLC 值单位是 0.01 g，则 `scale = 10`。
- `dataType`：`Int16` / `UInt16` / `Int32` / `Float32`；32 位时 `wordOrder` 可配 `LowHigh` / `HighLow`。
- 切换采集模式后需重启程序。

## 触发方式（Weight / GPIO）

采集**默认关闭**：程序启动后不会连接 PLC、也不会刷新实时重量；点“开始记录”后才打开采集并开始检测，点“停止”后再次关闭。

- **Weight**：开始记录后等待重量超过 `startWeightMg` 再测量；
- **Gpio**：开始记录后等待 GPIO 服务的 `gpio/input/trigger`，收到后立即开始一袋测量。

GPIO 集成采用 GPIO 服务文档中的上游 REP 方式：

```text
GPIO 服务 (REQ, connect tcp://127.0.0.1:5570)
        ↓  {"topic":"gpio/input/trigger","pin_name":"I1",...}
本程序 (REP, bind tcp://*:5570)
        ↓  {"status":"accepted" | "busy" | "ignored"}
```

- `accepted`：已受理，后台开始测量，不阻塞 GPIO 的 100 ms 快速应答；
- `busy`：上一袋还在测量或产品未取下，GPIO 会输出剔除脉冲；
- `ignored`：未开始记录，或触发口与 `pinName` 不匹配。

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
  Services/Plc/  Modbus TCP 客户端与模拟传感器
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

`WeighSense/appsettings.json`、`WeighSense/standards.json` 存放配置，`WeighSense/data/` 存放数据库；升级时这三个位置保留，首次安装使用发布包内的默认配置（`trigger.mode=Gpio`、`tcp://*:5570`）。

## 当前限制

- Modbus TCP 只实现 FC03 读取保持寄存器；真实 PLC 的地址、字序、量纲需现场标定。
- GPIO 只接入了 trigger 通道（REP 5570）；done 通道（5585）和输出控制（5571）未接入，忙剔除依赖 GPIO 服务的 `busy_response` 本地输出。
- 分析按产品累计全部有效记录，暂未提供按时间段/批次筛选、清空测试数据和 Excel/CSV 导出。
- 多传感器对比尚未做界面。
- 系统设计文档仍按“标准重量/砝码”表述，代码已改为“产品称重”，文档需要下一轮同步。
