# PrintControl.Vision.GPIO

独立 GPIO 信号服务（C++），负责：

- 轮询 GPIO 输入引脚，满足防抖条件后向上游发送触发请求（REQ/REP）
- 对外提供输出控制端口，接收输出命令并返回执行结果（REQ/REP）
- 向外部 PUB 发布输入触发事件与端口全量状态
- 接收服务控制消息（`update` 热更新 / `restart` 重启）

> 服务对外**只暴露 ZMQ 接口**。任何语言只要会用 ZeroMQ 收发 JSON 即可完整对接，无需依赖 C++/数据库。

---

## 0. 对外接口总览（语言无关）

**通用约定**

- 载荷均为 UTF-8 JSON 文本。除**服务控制订阅通道**外，均为**单帧**消息（无 multipart、无 topic 前缀帧）。
- 单帧消息的业务 `topic` 写在 JSON 体内的 `"topic"` 字段（不是 ZMQ 订阅前缀）；调用方 `subscribe ""` 收全部，再按该字段过滤。
- **唯一例外**：服务控制订阅通道（GPIO 作 SUB）是**两帧**消息 `[topic][payload]`，`topic` 为独立帧（前缀 `server/control/`），`payload` 才是 JSON。
- 除 `input_event` / `port_state` 两类 PUB 外，均为一问一答（REQ/REP）。
- 输出类动作（`set`/`pulse`/`set_level`/`edge_pulse`）**都是异步的**：REP 返回 `ok` 只代表命令已受理入队，不代表电平已经翻转或脉冲已经结束。

| 用途 | Socket | 配置项 | 默认端点 | GPIO 侧动作 | 对端动作 |
| --- | --- | --- | --- | --- | --- |
| 输出控制 | `REP` | `zmq.output_command_bind_endpoint` | `tcp://*:5571` | bind | connect |
| 触发上报（输入→上游） | `REQ` | `zmq.trigger_request_endpoint` | `tcp://127.0.0.1:5570` | connect | bind(REP) |
| 完成信号上报（输入→上游） | `REQ` | `zmq.done_request_endpoint` | `tcp://127.0.0.1:5585` | connect | bind(REP) |
| 输入事件发布 | `PUB` | `zmq.input_event_publish_bind_endpoint` | `tcp://*:5577` | bind | connect(SUB) |
| 端口状态发布 | `PUB` | `zmq.port_state_publish_bind_endpoint` | `tcp://*:5578` | bind | connect(SUB) |
| 服务控制（订阅式） | `SUB` | `zmq.control_subscriber_endpoint` | `tcp://127.0.0.1:5566` | connect | bind(PUB) |
| 服务控制（请求式） | `REP` | `zmq.control_rep_bind_endpoint` | `tcp://*:5584` | bind | connect(REQ) |

**最小接入步骤**

1. `connect` 到 `output_command_bind_endpoint`（默认 `tcp://127.0.0.1:5571`），发 REQ、收 REP 即可控制输出。
2. `connect` 到 `port_state_publish_bind_endpoint`（默认 `tcp://127.0.0.1:5578`）并 `subscribe ""`，即可持续收到端口状态快照。
3. 若需要接收输入触发事件，另订阅 `input_event_publish_bind_endpoint`（默认 `tcp://*:5577`）。
4. 若要作为上游处理触发（自行实现 REP，bind `tcp://127.0.0.1:5570`），处理 `gpio/input/trigger`。

> ⚠️ `zmq.trigger_request_endpoint` **不可为空**：服务启动时会校验，为空将直接启动失败（`trigger_request_endpoint is empty (REQ/REP required)`）。ZMQ 的 `connect` 是惰性连接，对端 REP 未就绪不会导致启动失败，但触发会超时后重试并最终输出剔除脉冲。

---

## 1. 输出下行（外部调用方 → GPIO）

- Socket：`REP`
- 端点：`zmq.output_command_bind_endpoint`（默认 `tcp://*:5571`）
- 语义：每条命令返回一个 JSON 结果。

### 支持的动作

| action | 必填字段 | 可选字段 | 说明 |
| --- | --- | --- | --- |
| `set` | `line` | `on`（默认 `false`） | 设置输出“逻辑开关”，由服务端按 `active_high` 映射到物理电平 |
| `set_level` | `line` | `level`(`high`/`low`) 或 `value`(0/1) | 设置“物理电平”，由服务端完成逻辑映射 |
| `pulse` | `signal` 或 `line` | `on`（默认 `true`）、`deduct_delay_ms` | 输出脉冲：开→保持 `hold_ms`→关；`hold_ms` 来自 `outputs[].hold_ms` |
| `edge_pulse` | `line`、`edge`(`rising`/`falling`) | `revert_after`（默认 `true`） | 物理边沿脉冲：上升=low→high(hold)→low；保持时长取 `outputs[].hold_ms` |
| `read_input` | `line` | — | 读取输入引脚当前物理电平 |
| `read_all_ports_state` | — | — | 返回全部输入/输出端口状态快照（等价于一次 `gpio/ports/state`） |

**脉冲保持时长取配置值**：`edge_pulse` 请求里带 `hold_ms` 无效，实际使用该输出口 `outputs[].hold_ms`。

**语义信号**（推荐）：`pulse` 携带 `signal`（`ok`/`alarm`/`spray`/`reject`），由服务端 `signals` 配置解析到具体输出口；未配置的信号返回 `signal not configured: <name>`。`deduct_delay_ms` 用于从该口 `command_delay_ms` 中扣减工作流已耗时（受 `signals[].dynamic_delay_enabled` 控制，默认开启）。

**移位后输出**：若输出口配了 `shift_count > 0`，`pulse` 会先入队，等计数源输入口推进到指定次数后再延时执行；此时返回 `mode=shift_enqueued`。每个请求各自相对自身产品工位对齐（连续 NG 亦落在同一工位）；本地兜底剔除（busy/fail-safe）在该信号口启用移位时同样入队，未启用则立即直发。

### 请求示例

```json
{ "action": "set", "line": 54, "on": true }
```

```json
{ "action": "pulse", "line": 54, "on": true }
```

```json
{ "action": "pulse", "signal": "spray", "on": true }
```

```json
{ "action": "pulse", "signal": "reject", "on": true, "deduct_delay_ms": 120 }
```

```json
{ "action": "set_level", "line": 54, "level": "high" }
```

```json
{ "action": "set_level", "line": 54, "value": 0 }
```

```json
{ "action": "edge_pulse", "line": 54, "edge": "rising", "revert_after": true }
```

```json
{ "action": "read_input", "line": 48 }
```

### 响应示例

```json
{ "status": "ok", "action": "set", "mode": "async_delayed" }
```

```json
{ "status": "ok", "action": "pulse", "mode": "async_delayed" }
```

```json
{ "status": "ok", "action": "pulse", "mode": "shift_enqueued", "shift_count": 3, "shift_source_line": 51 }
```

```json
{ "status": "ok", "action": "read_input", "line": 48, "value": 0 }
```

```json
{ "status": "ok", "action": "read_all_ports_state", "topic": "gpio/ports/state", "timestamp": 1710000000000, "inputs": [], "outputs": [] }
```

错误响应（`status=error`）：

| message | 触发条件 |
| --- | --- |
| `line is required` | 缺少 `line` |
| `unknown output line` | `line` 不在 `outputs[]` 中 |
| `signal not configured: <name>` | `signal` 未启用 |
| `level must be 'high'/'low' or value 0/1` | `set_level` 电平非法 |
| `edge must be 'rising' or 'falling'` | `edge_pulse` 方向非法 |
| `shift queue full: <name>` | 移位队列已满 |
| `read input failed` | 读取输入失败 |
| `unknown action` | 未知 action |
| `invalid request: <err>` | JSON 解析失败 |

---

## 2. 触发上行（GPIO → 上游）

### 2.1 触发请求（`gpio/input/trigger`）

- Socket：`REQ`（GPIO connect 上游 REP）
- 端点：`zmq.trigger_request_endpoint`（默认 `tcp://127.0.0.1:5570`，**必填**）
- 语义：每次输入触发发送 REQ，仅等待上游的**快速应答**（`zmq.trigger_ack_timeout_ms`，默认 100ms），**不等待**整条检测流程结束。

请求：

```json
{
  "topic": "gpio/input/trigger",
  "request_id": "gpio-1710000000000-48",
  "pin_line": 48,
  "pin_name": "I1",
  "value": 0,
  "timestamp": 1710000000000
}
```

> **字段语义（跨芯片组稳定契约）**：
> - `pin_name`：逻辑端口 ID（输入 `I1`~`I4`，输出 `O5`~`O8`），由芯片组预设统一命名，**新旧芯片组一致**，是上游用于业务判别的稳定字段。
> - `pin_line`：gpiochip 物理 line offset（旧 48-51 / 新 75,74,73,72），**仅作诊断与兼容用途**，随芯片组变化，上游不得用它做业务判别。
> - `request_id`：服务生成的唯一 ID（`gpio-<timestamp>-<line>`）。

上游应答与 GPIO 行为：

| 上游 `status` | GPIO 行为 |
| --- | --- |
| `accepted` / `ignored` | 视为已处理，结束本次触发 |
| `busy` | 输出一次 `trigger.busy_response` 剔除脉冲（不进入检测） |
| 其它 / 超时 / 解析失败 | 若信号仍 Active 则限次重试；重试耗尽后 fail-safe 输出一次剔除脉冲 |

受理示例：

```json
{ "status": "accepted", "message": "已受理", "request_id": "gpio-1710000000000-48" }
```

忙碌示例：

```json
{ "status": "busy", "message": "检测进行中，信号不进入检测流程" }
```

### 2.2 完成信号请求（`gpio/input/done`）

- 触发源：`inputs[].role = "done"` 的输入口（全配置至多 1 路）
- Socket：`REQ`，端点 `zmq.done_request_endpoint`（默认 `tcp://127.0.0.1:5585`）
- 与 trigger 通道完全隔离：**不参与忙碌剔除、绝不输出剔除脉冲**；通道未启用时仅告警（由主控看门狗超时兜底）。

请求与 `gpio/input/trigger` 字段相同，仅 `topic` 不同：

```json
{
  "topic": "gpio/input/done",
  "request_id": "gpio-1710000000000-51",
  "pin_line": 51,
  "pin_name": "I4",
  "value": 0,
  "timestamp": 1710000000000
}
```

上游应答 `ok` / `accepted` / `ignored` 均视为已处理；其它则限次重试，最终静默丢弃并告警。

### 2.3 输入口角色（`inputs[].role`）

| role | 行为 |
| --- | --- |
| `trigger`（默认） | 检测触发口，经 `gpio/input/trigger` 上报，参与 busy 剔除/本地剔除/移位推进 |
| `done` | 完成/到位信号，经 `gpio/input/done` 独立上报；不触发工作流 |
| `none` | 未用/本地监测口（不上报任何事件，仍可作移位计数源） |

> 一个输入口同一时刻只有一个角色；全配置 `role="done"` 至多 1 路（`validate()` 把关，超过 1 路拒绝启动）。

### 2.4 信号兜底设计（不丢信号、不排队、忙碌剔除）

检测（轮询/事件）与触发发送（REQ/REP）**线程分离**，保证任何脉宽 >= 轮询间隔的信号都不会被静默丢弃：

- **检测线程（永不阻塞）**：轮询模式每 `polling_interval_ms` 采样电平。确认窗口采用**非阻塞两次采样**（两次一致且等于边沿目标电平才确认；不一致时有限重试 `kMaxConfirmRetries` 后丢弃）。
- **发送线程（单槽）**：确认成功的触发投递到独立发送线程执行 REQ/REP（最多阻塞 `trigger_ack_timeout_ms`），**不阻塞检测线程**；REQ 失败且信号仍 Active 时限次重试（`kMaxSendRetries`），重试耗尽则 fail-safe 输出一次剔除脉冲。
- **忙碌剔除（不排队）**：发送线程忙（上一触发处理中/重试中）时，新确认信号**立即本地输出 `busy_response` 剔除脉冲**，不排队、不静默丢失；上游回复 `busy` 同样输出剔除脉冲。（若该 `busy_response` 信号口配置了 `shift_count>0`，则改为按工位入队、延迟执行，见第 1 节"移位后输出"）
- 每个确认信号**二选一**：投递 REQ（由上游裁决）或本地忙碌剔除，不存在静默丢失。

---

## 3. 输入事件 PUB（可选，便于排障/其他语言订阅）

- Socket：`PUB`，端点 `zmq.input_event_publish_bind_endpoint`（默认 `tcp://*:5577`）
- 触发时机：输入防抖确认后发布一次，`topic` 按角色区分：`gpio/input/trigger` / `gpio/input/done`（`role="none"` 不发布）
- 消息格式：与对应 REQ 请求一致

```json
{
  "topic": "gpio/input/trigger",
  "request_id": "gpio-1710000000000-48",
  "pin_line": 48,
  "pin_name": "I1",
  "value": 0,
  "timestamp": 1710000000000
}
```

---

## 4. 端口全量状态 PUB

- Socket：`PUB`，端点 `zmq.port_state_publish_bind_endpoint`（默认 `tcp://*:5578`）
- 触发时机：任意端口电平在服务检测或输出命令执行后发生变化时发布一次；同时按 `polling.state_publish_interval_ms`（默认 1000ms，`<=0` 关闭周期发布）周期发布
- `topic` 固定为 `gpio/ports/state`

```json
{
  "topic": "gpio/ports/state",
  "timestamp": 1710000000000,
  "inputs": [
    { "line": 48, "name": "I1", "value": 0, "available": true }
  ],
  "outputs": [
    {
      "line": 52,
      "name": "O5",
      "active_high": false,
      "value_physical": 1,
      "value_logic": false,
      "available": true
    }
  ]
}
```

字段说明：

- `inputs[]`：`value` 为物理电平 0/1；不可读时 `value=null`、`available=false`。
- `outputs[]`：`value_physical` 为物理电平 0/1；`value_logic` 为逻辑“开”的含义（由 `active_high` 决定）；不可读时两者为 `null`、`available=false`。
- `timestamp`：毫秒 Unix 时间戳。

---

## 5. 服务控制（update / restart）

两种方式，任选其一：

- **订阅式**：GPIO 作为 `SUB` connect 到 `zmq.control_subscriber_endpoint`（默认 `tcp://127.0.0.1:5566`），订阅前缀 `zmq.topic_server_control`（默认 `server/control/`）。发布方须发送**两帧** `[topic][payload]`，其中 `topic` 帧需以该前缀开头（如 `server/control/gpio`），`payload` 为下方 JSON。
- **请求式**：GPIO 作为 `REP` bind `zmq.control_rep_bind_endpoint`（默认 `tcp://*:5584`），单帧 REQ 发送下方 JSON、收单帧 JSON 应答。

控制消息体（两种方式一致）：

```json
{
  "service_name": "gpio",
  "control_type": "update",
  "request_id": "ctrl-0001"
}
```

- `service_name`：`gpio`（不区分大小写）或 `all` 才被本服务处理。
- `control_type`（或 `type`）：`update`（从 DB 重同步配置并热重载，拓扑变化时回退重启）/ `restart`（重启服务）。

请求式应答（REP）：

```json
{ "status": "ack", "request_id": "ctrl-0001", "control_type": "restart", "action": "restart", "estimated_duration_ms": 600 }
```

```json
{ "status": "ack", "request_id": "ctrl-0001", "control_type": "update" }
```

未知 `control_type` 返回 `{ "status": "error", "message": "unknown control_type: ..." }`。

---

## 6. 双芯片组切换

服务兼容两种控制主板（芯片组），切换只改 `chipset` 一个字段（持久化在 DB `product.gpio_config`），其余参数由服务内嵌**预设 + 默认值**自动展开，无需维护两份完整配置。

| 芯片组 | 输入方式 | 输入 line | 输出 line | 说明 |
| --- | --- | --- | --- | --- |
| `legacy`（旧，默认） | `polling` 轮询 | 48,49,50,51 | 52,53,54,55 | 现状行为，零回归 |
| `new`（新） | `polling` 轮询 | 75,74,73,72 | 71,70,76,44 | 连接器 5-8 输入 / 9-12 输出 |

> **输入方式说明（2026-08-29 实测）**：`new` 预设曾采用 `edge_event`（中断式边沿事件），但实测对现场“保持型 + 抖动”触发信号无法触发：状态机只在边沿事件到达时推进防抖，保持型信号在下降沿后无新事件，防抖检查永远不执行。切回 `polling`（10ms 轮询 + 50ms 防抖）后与 legacy 行为一致，保持型信号正常触发。若未来需要中断低延迟，需先修复 `eventLoop`（边沿事件 + 周期电平重读混合驱动）。

> **芯片组最终由硬件判别决定**：`initialize()` 调用 `detectChipsetFromHardware()`，检测到 `/sys/bus/platform/devices/INT344B:00` → `new`；否则若当前 `chipset=legacy` → `legacy`。判别失败将拒绝启动。因此 DB/配置里的 `chipset` 是兜底值，实际 line 映射以硬件为准。

展开规则：输入按预设 `input_names` 命名 `I1..I4`，输出按预设 `output_names` 命名 `O5..O8`（端子 1-4 为输入、5-8 为输出）；逻辑端口 ID 跨芯片组稳定，仅物理 line 映射随芯片组不同。语义信号 `signal_order`（ok/alarm/spray/reject）按输出数组顺序映射；busy 拒收口 = `busy_response`（默认 `reject`）对应输出口。`active_high` 默认 `false`（ActiveLow）。

切换操作：

```sql
-- 切到新芯片组（只改这一个值）
UPDATE product SET gpio_config = '{"chipset":"new"}' WHERE enabled = 1;
```

然后发 `update` 控制消息（SUB 5566 / REP 5584）或重启服务进程；日志确认：

```text
[CFG] chipset=new, input_mode=polling, input_lines=[75,74,73,72], output_lines=[71,70,76,44]
```

> 兼容性：DB 中若为旧完整格式 `gpio_config`（含 `inputs`/`outputs` 数组）将直接使用并按位置套用硬件 line 映射；新格式只含 `chipset` 字段。

---

## 7. 配置

配置有两个来源，运行时**以 DB 为准**：

1. **默认配置文件 `config/gpio_service.json`**：提供 `defaults`（共用默认值）与 `chipset_presets`（两套芯片组差异），并作为 DB 不可用时的兜底配置。
2. **DB `product.gpio_config`（`enabled=1`）**：启动/`update` 时同步为运行时配置 `config.json`（位于可执行文件同目录），DB 内容即最终配置。

与 EthernetIO 共用产品业务配置时，数据库可以保留 O5～O11 七路输出；GPIO 在加载文件和同步数据库时只提取 O5～O8，随后应用当前硬件的 line 映射，不会把 O9～O11 的逻辑编号（如 1009）作为硬件引脚申请，也不会删除数据库中的额外输出。若语义信号或忙碌剔除引用额外三路，切换前必须显式改用 GPIO 支持的输出，不能静默丢弃业务动作。

这项兼容能力需要重新编译并更新本模块的 `build/GPIOService`，只更新 Main 或 EthernetIO 无法更新已部署的 GPIO 程序。可运行 `./build/GPIOService --capabilities` 查看能力声明：`shared_io_config_version=1`、`output_names=["O5","O6","O7","O8"]`。该命令不访问硬件或数据库；新版 EthernetIO 安装入口会以 qt 用户执行此检查，在安装和服务启停前拒绝不兼容的旧程序。

> **不使用数据库**：将 `database_path` 置为 `""`（或让 DB 文件不存在）即可。DB 不可用时服务打印 `[DB] gpio config sync skipped/failed: ...` 后继续使用本地配置文件，不影响启动。

### 7.1 默认配置文件字段（`config/gpio_service.json`）

- `chipset`：当前芯片组（`legacy`/`new`）；实际以硬件判别为准
- `database_path`：`main.db` 路径；置空表示不使用数据库
- `gpio_chip`：GPIO 芯片号，对应 `/dev/gpiochip{N}`
- `defaults`：共用默认值
  - `input_mode`：`polling`/`edge_event`
  - `event_debounce_ms`：事件模式软件消抖
  - `polling.debounce_ms` / `polling.polling_interval_ms` / `polling.state_publish_interval_ms`
  - `outputs_common`：`active_high`/`default_on`/`command_delay_ms`/`hold_ms`（展开时应用到每个输出口）
  - `zmq`：各端点与超时（见第 0 节表格）
  - `signal_order`：信号顺序，`signal_order[k]` 映射到第 k 个输出口
  - `busy_response`：忙碌拒收信号名（默认 `reject`）
- `chipset_presets`：各芯片组的 `input_mode` / `input_lines` / `output_lines` / `input_names` / `output_names`
- `runtime.mock_mode`：是否使用 mock 模式（不访问真实 GPIO 芯片）
- `logging`：`dir` / `level` / `retention_days`

### 7.2 运行时配置字段（DB `gpio_config` 或本地 `config.json`）

- `inputs[]`：`line`（gpiochip line offset）、`name`、`role`（`trigger`/`done`/`none`，默认 `trigger`）、`trigger_on_rising`、`trigger_on_falling`、`event_delay_ms`
- `outputs[]`：`line`、`name`、`active_high`、`default_on`、`command_delay_ms`、`hold_ms`；`shift_count`（>0 启用移位）/ `shift_source_line`（移位计数源输入口 line）
- `signals`：语义信号映射，键为信号名（`ok`/`alarm`/`spray`/`reject`），值为 `{ "output": "<outputs[].name>", "dynamic_delay_enabled": true }`
  - 未显式配置的信号使用**内置默认映射**：`spray→O7` / `reject→O8` / `alarm→O6` / `ok→O5`（默认启用）
  - `output` 为空表示**显式禁用**该信号（`pulse` 返回 `signal not configured`）
  - `dynamic_delay_enabled` 默认开启：主控携带的 `deduct_delay_ms` 从该口 `command_delay_ms` 中扣减
- `trigger.busy_response.output_lines`：忙碌时脉冲输出的 line 列表
- `zmq`：可覆盖默认端点（含 `done_request_endpoint`、`control_rep_bind_endpoint`、`request_timeout_ms`）

> 启动顺序：先 `loadPresetsFromFile("config/gpio_service.json")` 预载预设，再加载运行时配置；只有 `{"chipset":...}` 的最小格式会按预设完整展开，含显式 `inputs` 的完整格式则按位置套用硬件 line 映射。

当前实现使用 `libgpiod` 访问 `/dev/gpiochipN`，不再依赖旧式 `/sys/class/gpio` 全局编号。

---

## 8. 构建与运行

```bash
cd /path/to/src/services/PrintControl.Vision.GPIO
chmod +x rebuild.sh
./rebuild.sh --clean
```

systemd 单元：`gpio-service.service`（`ExecStart` 指向 `build/GPIOService`，默认在可执行文件同目录找 `config.json`，找不到则回退 `config/gpio_service.json`）。

单独运行（命令行）：

```bash
./build/GPIOService -c config/gpio_service.json
```

- `-c, --config <path>`：指定配置文件
- `-h, --help`：查看帮助

---

## 9. Python 示例（examples/）

其他语言可直接照第 0~4 节的 JSON 契约实现；`examples/` 下提供了 Python（依赖 `pyzmq`）参考实现：

| 脚本 | 用途 | 使用的接口 |
| --- | --- | --- |
| [output_client_demo.py](examples/output_client_demo.py) | 输出控制 + 端口状态/事件订阅综合演示 | REP `5571` + SUB `5578`/`5577` |
| [gpio_pulse_logger.py](examples/gpio_pulse_logger.py) | 按固定间隔持续发脉冲并写日志 | REP `5571` |
| [signal_monitor.py](examples/signal_monitor.py) | 常驻监听端口状态与输入事件，输出 JSONL 事件流 | SUB `5578`/`5577` |
| [analyze_signals.py](examples/analyze_signals.py) | 分析 `signal_monitor.py` 产出的 JSONL，生成自包含 HTML 报告 | 离线分析 |
| [gpio_control.py](examples/gpio_control.py) | 直接用 `gpioget/gpioset/gpiomon` 调试硬件 | 不经过 GPIO 服务 |

最简 REQ/REP 客户端（Python）：

```python
import json
import zmq

ctx = zmq.Context.instance()
sock = ctx.socket(zmq.REQ)
sock.linger = 0
sock.sndtimeo = 3000   # ms
sock.rcvtimeo = 3000   # ms
sock.connect("tcp://127.0.0.1:5571")

sock.send_string(json.dumps({"action": "pulse", "signal": "spray", "on": True}))
print(sock.recv_string())
sock.close(linger=0)
```

订阅端口状态（Python）：

```python
import zmq

ctx = zmq.Context.instance()
sub = ctx.socket(zmq.SUB)
sub.linger = 0
sub.connect("tcp://127.0.0.1:5578")
sub.setsockopt_string(zmq.SUBSCRIBE, "")  # 单帧 JSON，订阅全部后按体内 topic 过滤
while True:
    print(sub.recv_string())
```

**注意事项**

- 示例脚本会读取配置文件来发现端口（`outputs[]`/`signals`）。当运行时配置为最小格式（仅 `{"chipset":...}`）时不含 `outputs[]`，此时请用 `--line`/`--signal` 显式指定目标，或改用含完整 `inputs`/`outputs` 的配置。
- `gpio_pulse_logger.py` 的默认配置路径指向部署环境（`/home/qt/services/.../build/config.json`），本地运行请用 `--config` 指定。

---

## 10. 故障排查

`/dev` 下没有 `gpiochip*`：说明内核侧 GPIO 控制器设备节点还没生成，单靠 gpio-service 的 systemd 启动是没用的。`/dev/gpiochipN` 由内核驱动（如 IT87 类 SuperIO 的 `gpio-it87`）提供，需先使能/加载驱动。

```bash
# 1) 确认 device 节点是否存在
ls -l /dev/gpiochip* 2>/dev/null || echo "no /dev/gpiochip*"

# 2) 加载 IT87 驱动
sudo modprobe gpio-it87

# 3) 再确认设备节点是否出现
ls -l /dev/gpiochip* 2>/dev/null || echo "still no /dev/gpiochip*"

# 4) 重启并查看 gpio-service 日志
sudo systemctl restart gpio-service.service
journalctl -u gpio-service.service -n 80 --no-pager
```

服务拒绝启动（日志提示 `硬件判别失败`）：既未检测到 `/sys/bus/platform/devices/INT344B:00`，当前 `chipset` 也不是 `legacy`。请确认硬件型号或配置中的 `chipset` 兜底值。
