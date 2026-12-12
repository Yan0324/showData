#ifndef PRINT_CONTROL_GPIO_CONFIG_H
#define PRINT_CONTROL_GPIO_CONFIG_H

#include <nlohmann/json.hpp>

#include <string>
#include <unordered_map>
#include <vector>

namespace GPIOService {

struct InputPinConfig {
    int line = -1;
    std::string name;
    /// 输入口角色（信号语义唯一配置面，全部在 GPIO 内决定）：
    /// - "trigger"（默认）：检测触发口。触发事件经 trigger 通道上报主控（启动工作流）；
    /// - "done"：喷码效果检验的"完成/到位"信号。经独立 done 通道上报，
    ///   绝不触发工作流、不参与 busy 剔除/移位推进/本地剔除；
    /// - "none"：未用/本地监测口（不上报任何事件，仍可作移位计数源 shift_source_line）。
    /// 一个输入口同一时刻只有一个角色（触发与完成天然互斥）；
    /// 全配置 role="done" 至多 1 路（validate() 把关）。
    std::string role = "trigger";
    bool trigger_on_rising = false;
    bool trigger_on_falling = true;
    // Per-input sync delay before publishing trigger message.
    int event_delay_ms = 0;
};

struct OutputPinConfig {
    int line = -1;
    std::string name;
    bool active_high = true;
    bool default_on = false;
    // Per-output async delay before executing output command.
    int command_delay_ms = 0;
    // Per-output hold duration for pulse/edge_pulse.
    int hold_ms = 100;
    // 移位后输出：>0 启用。pulse 请求先入队，等待 shift_source_line 输入口
    // 再触发 shift_count 次后，才按 command_delay_ms（扣除 deduct_delay_ms）延时执行输出。
    // 以"产品计数"对齐输出位置，避免现场传送带速度波动导致打偏/剔错。
    int shift_count = 0;
    // 移位计数源输入口 line（必须属于 inputs[]）；仅 shift_count > 0 时有效。
    int shift_source_line = -1;
};

/// 语义信号 → 输出口（outputs 中的 name）映射，如 ok / alarm / reject / spray。
/// 主控只发送语义请求（pulse+signal），由 GPIO 服务按此配置解析到具体输出口输出。
struct SignalConfig {
    /// 信号名：ok / alarm / reject / spray（与主控请求一致）。
    std::string name;
    /// 对应 outputs 数组中的输出口 name；未配置的信号即未启用。
    std::string output;
    /// 动态延时开关（默认开启）：开启后主控携带的 deduct_delay_ms 会从 command_delay_ms 中扣减，
    /// 关闭后忽略 deduct_delay_ms，使用配置延时原值。
    bool dynamic_delay_enabled = true;
};

struct PollingConfig {
    int debounce_ms = 50;
    int polling_interval_ms = 10;
    // Publish full port snapshot periodically (PUB), even if unchanged.
    // Set <= 0 to disable periodic publish (only publish on changes).
    int state_publish_interval_ms = 1000;
};

struct BusyResponseConfig {
    std::vector<int> output_lines;
};

struct TriggerConfig {
    BusyResponseConfig busy_response;
};

struct ZmqConfig {
    std::string trigger_request_endpoint = "tcp://127.0.0.1:5570";
    int trigger_ack_timeout_ms = 100;
    /// 完成信号（role="done"）独立上报目标（REQ/REP，主控 gpio_done_bind_endpoint）。
    /// 与 trigger 通道隔离：不参与 trigger 单槽/忙碌剔除；为空则 done 通道未启用（主控看门狗兜底）。
    /// 端口 5585，避免与相机控制 REP 的 5579 冲突。
    std::string done_request_endpoint = "tcp://127.0.0.1:5585";
    std::string output_command_bind_endpoint = "tcp://*:5571";
    std::string control_subscriber_endpoint = "tcp://127.0.0.1:5566";
    std::string topic_server_control = "server/control/";
    std::string input_event_publish_bind_endpoint = "";
    std::string port_state_publish_bind_endpoint = "tcp://*:5578";
    int request_timeout_ms = 3000;
    std::string control_rep_bind_endpoint = "tcp://*:5584";
};

struct RuntimeConfig {
    bool mock_mode = false;
};

struct LoggingConfig {
    std::string dir = "/home/qt/logs/gpio";
    std::string level = "debug";
    int retention_days = 0;
};

/// 芯片组预设：两套控制主板的差异项（line 映射、输入监测方式）。
/// legacy = 旧芯片组（输入 line 48-51 / 输出 52-55，轮询）；new = 新芯片组（输入 75,74,73,72 / 输出 71,70,76,44，轮询）。
/// 注：new 曾采用 edge_event（中断式），实测对"保持型+抖动"信号无法触发，统一改回 polling（详见 README）。
struct ChipsetPreset {
    /// 输入监测方式：polling（轮询）/ edge_event（中断式边沿事件）。
    std::string input_mode = "polling";
    /// 输入 line 列表（按顺序展开；name 缺省为 I1..I4）。
    std::vector<int> input_lines;
    /// 输出 line 列表（按顺序展开；name 缺省为 O1..O4）。
    std::vector<int> output_lines;
    /// 可选：输入口物理名称（长度与 input_lines 一致时使用；缺省按 I1..I4 命名）。
    std::vector<std::string> input_names;
    /// 可选：输出口物理名称（长度与 output_lines 一致时使用；缺省按 O1..O4 命名）。
    std::vector<std::string> output_names;
};

/// 共用默认值：大部分参数默认，不出现在 DB，仅默认配置文件内嵌。
struct DefaultsConfig {
    /// 缺省输入监测方式（preset 未指定时使用）。
    std::string input_mode = "polling";
    /// 事件模式软件消抖（毫秒，基于事件时间戳窗口）。
    int event_debounce_ms = 20;
    /// 输出口通用参数（展开时应用到每个输出口）。
    bool outputs_active_high = false;
    bool outputs_default_on = false;
    int outputs_command_delay_ms = 0;
    int outputs_hold_ms = 20;
    /// 语义信号顺序：signal_order[k] 映射到 outputs 数组第 k 个输出口（O{k+1}）。
    std::vector<std::string> signal_order = {"ok", "alarm", "spray", "reject"};
    /// busy 拒收口：busy_response 指定的信号名所对应的输出口 line。
    std::string busy_response = "reject";
};

struct AppConfig {
    std::string database_path = "/home/qt/run/main.db";
    int gpio_chip = 0;
    /// 当前芯片组：legacy / new。切换只改这一个字段（DB 持久化）。
    std::string chipset = "legacy";
    /// 输入监测方式：polling / edge_event（由芯片组预设展开决定）。
    std::string input_mode = "polling";
    /// 事件模式软件消抖（毫秒）。
    int event_debounce_ms = 20;
    PollingConfig polling;
    ZmqConfig zmq;
    RuntimeConfig runtime;
    LoggingConfig logging;
    std::vector<InputPinConfig> inputs;
    std::vector<OutputPinConfig> outputs;
    std::vector<SignalConfig> signals;
    TriggerConfig trigger;
};

class ConfigManager {
public:
    static ConfigManager& instance();
    bool loadFromFile(const std::string& path);
    /// 仅加载芯片组预设与默认值（defaults / chipset_presets 段），不覆盖主配置。
    /// 用途：DB 同步的运行时配置（build/config.json）不含 presets 段，
    /// 需先从默认配置文件（config/gpio_service.json）独立预载，chipset 才能展开/应用。
    bool loadPresetsFromFile(const std::string& path);
    /// 硬件判别结果应用芯片组（唯一来源）：覆盖 inputs/outputs 的 line 与 name，
    /// 保留 DB 全量配置中的用户参数（延时/极性/移位/信号/busy）。
    /// 无显式 line（最小格式）时按预设完整展开。
    bool applyHardwareChipset(const std::string& hw_chipset);
    const AppConfig& config() const { return config_; }
    AppConfig loadSnapshot(const std::string& path) const;
    /// 供热重载/快照加载使用：让临时实例继承本实例已加载的芯片组预设与默认值，
    /// 使只含 {"chipset":...} 的运行时配置也能正确展开。
    void inheritPresets(const ConfigManager& other);

private:
    /// 解析 defaults 与 chipset_presets 段（loadFromFile / loadPresetsFromFile 共用）。
    void parseDefaultsAndPresets(const nlohmann::json& j);
    /// 按 config_.chipset 展开预设：生成 inputs/outputs/signals/trigger.busy_response。
    /// 仅当当前文件未显式提供 inputs（新格式 {"chipset":...}）时调用。
    bool expandChipset();
    /// 配置一致性校验（busy 引用、移位源、信号映射）。
    bool validate() const;

    AppConfig config_{};
    std::unordered_map<std::string, ChipsetPreset> chipset_presets_;
    DefaultsConfig defaults_;
    bool presets_loaded_ = false;
};

} // namespace GPIOService

#endif
