#include "Config.h"
#include "IoConfigProjection.h"

#include <cctype>
#include <fstream>
#include <iostream>
#include <utility>
#include <nlohmann/json.hpp>

namespace GPIOService {

namespace {

/// 归一化输入口角色："trigger"（默认）/ "done" / "none"；非法值回退 trigger 并告警。
std::string normalizeInputRole(const std::string& raw) {
    std::string s;
    s.reserve(raw.size());
    for (const char c : raw) {
        s.push_back(static_cast<char>(std::tolower(static_cast<unsigned char>(c))));
    }
    if (s == "done" || s == "completion" || s == "finish" || s == "完成") return "done";
    if (s == "none" || s == "disabled" || s == "unused" || s == "off" || s == "未用") return "none";
    if (s == "trigger" || s == "start" || s == "detect" || s == "检测触发") return "trigger";
    std::cerr << "[CFG] inputs[].role 非法值，按 trigger(默认) 处理: " << raw << std::endl;
    return "trigger";
}

} // namespace

ConfigManager& ConfigManager::instance() {
    static ConfigManager instance;
    return instance;
}

void ConfigManager::inheritPresets(const ConfigManager& other) {
    chipset_presets_ = other.chipset_presets_;
    defaults_ = other.defaults_;
    presets_loaded_ = other.presets_loaded_;
}

bool ConfigManager::loadPresetsFromFile(const std::string& path) {
    std::ifstream ifs(path);
    if (!ifs.is_open()) {
        std::cerr << "打开预设配置文件失败: " << path << std::endl;
        return false;
    }
    nlohmann::json j;
    try {
        ifs >> j;
    } catch (const std::exception& ex) {
        std::cerr << "解析预设配置文件失败: " << ex.what() << std::endl;
        return false;
    }
    parseDefaultsAndPresets(j);
    return true;
}

void ConfigManager::parseDefaultsAndPresets(const nlohmann::json& j) {
    // ===== 共用默认值（defaults 段；顶层 polling/zmq 解析仍兼容旧格式）=====
    if (j.contains("defaults") && j["defaults"].is_object()) {
        const auto& d = j["defaults"];
        if (d.contains("input_mode")) defaults_.input_mode = d["input_mode"].get<std::string>();
        if (d.contains("event_debounce_ms")) defaults_.event_debounce_ms = d["event_debounce_ms"].get<int>();
        if (d.contains("busy_response")) defaults_.busy_response = d["busy_response"].get<std::string>();
        if (d.contains("signal_order") && d["signal_order"].is_array()) {
            defaults_.signal_order.clear();
            for (const auto& name : d["signal_order"]) {
                defaults_.signal_order.push_back(name.get<std::string>());
            }
        }
        if (d.contains("outputs_common") && d["outputs_common"].is_object()) {
            const auto& oc = d["outputs_common"];
            if (oc.contains("active_high")) defaults_.outputs_active_high = oc["active_high"].get<bool>();
            if (oc.contains("default_on")) defaults_.outputs_default_on = oc["default_on"].get<bool>();
            if (oc.contains("command_delay_ms")) defaults_.outputs_command_delay_ms = oc["command_delay_ms"].get<int>();
            if (oc.contains("hold_ms")) defaults_.outputs_hold_ms = oc["hold_ms"].get<int>();
        }
        if (d.contains("polling") && d["polling"].is_object()) {
            const auto& p = d["polling"];
            if (p.contains("debounce_ms")) config_.polling.debounce_ms = p["debounce_ms"].get<int>();
            if (p.contains("polling_interval_ms")) config_.polling.polling_interval_ms = p["polling_interval_ms"].get<int>();
            if (p.contains("state_publish_interval_ms")) config_.polling.state_publish_interval_ms = p["state_publish_interval_ms"].get<int>();
        }
        if (d.contains("zmq") && d["zmq"].is_object()) {
            const auto& z = d["zmq"];
            if (z.contains("trigger_request_endpoint")) config_.zmq.trigger_request_endpoint = z["trigger_request_endpoint"].get<std::string>();
            if (z.contains("output_command_bind_endpoint")) config_.zmq.output_command_bind_endpoint = z["output_command_bind_endpoint"].get<std::string>();
            if (z.contains("control_subscriber_endpoint")) config_.zmq.control_subscriber_endpoint = z["control_subscriber_endpoint"].get<std::string>();
            if (z.contains("topic_server_control")) config_.zmq.topic_server_control = z["topic_server_control"].get<std::string>();
            if (z.contains("input_event_publish_bind_endpoint")) config_.zmq.input_event_publish_bind_endpoint = z["input_event_publish_bind_endpoint"].get<std::string>();
            if (z.contains("port_state_publish_bind_endpoint")) config_.zmq.port_state_publish_bind_endpoint = z["port_state_publish_bind_endpoint"].get<std::string>();
            if (z.contains("request_timeout_ms")) config_.zmq.request_timeout_ms = z["request_timeout_ms"].get<int>();
            if (z.contains("trigger_ack_timeout_ms")) config_.zmq.trigger_ack_timeout_ms = z["trigger_ack_timeout_ms"].get<int>();
            if (z.contains("control_rep_bind_endpoint")) config_.zmq.control_rep_bind_endpoint = z["control_rep_bind_endpoint"].get<std::string>();
            if (z.contains("done_request_endpoint")) config_.zmq.done_request_endpoint = z["done_request_endpoint"].get<std::string>();
        }
    }

    // ===== 芯片组预设（chipset_presets 段）=====
    if (j.contains("chipset_presets") && j["chipset_presets"].is_object()) {
        for (auto it = j["chipset_presets"].begin(); it != j["chipset_presets"].end(); ++it) {
            if (!it.value().is_object()) {
                continue;
            }
            ChipsetPreset preset;
            const auto& v = it.value();
            if (v.contains("input_mode")) preset.input_mode = v["input_mode"].get<std::string>();
            if (v.contains("input_lines") && v["input_lines"].is_array()) {
                for (const auto& line : v["input_lines"]) {
                    preset.input_lines.push_back(line.get<int>());
                }
            }
            if (v.contains("output_lines") && v["output_lines"].is_array()) {
                for (const auto& line : v["output_lines"]) {
                    preset.output_lines.push_back(line.get<int>());
                }
            }
            if (v.contains("input_names") && v["input_names"].is_array()) {
                for (const auto& name : v["input_names"]) {
                    preset.input_names.push_back(name.get<std::string>());
                }
            }
            if (v.contains("output_names") && v["output_names"].is_array()) {
                for (const auto& name : v["output_names"]) {
                    preset.output_names.push_back(name.get<std::string>());
                }
            }
            chipset_presets_[it.key()] = std::move(preset);
        }
        presets_loaded_ = true;
    }
}

bool ConfigManager::loadFromFile(const std::string& path) {
    std::ifstream ifs(path);
    if (!ifs.is_open()) {
        std::cerr << "打开配置文件失败: " << path << std::endl;
        return false;
    }

    nlohmann::json j;
    try {
        ifs >> j;
    } catch (const std::exception& ex) {
        std::cerr << "解析配置文件失败: " << ex.what() << std::endl;
        return false;
    }

    try {
        projectGpioConfig(j);
    } catch (const std::exception& ex) {
        std::cerr << "GPIO configuration incompatible: " << ex.what() << std::endl;
        return false;
    }
    if (j.contains("database_path")) config_.database_path = j["database_path"].get<std::string>();
    if (j.contains("gpio_chip")) config_.gpio_chip = j["gpio_chip"].get<int>();

    // ===== 芯片组：切换只改这一个字段（DB 持久化）=====
    if (j.contains("chipset")) config_.chipset = j["chipset"].get<std::string>();

    // ===== 共用默认值（defaults 段）+ 芯片组预设（chipset_presets 段）=====
    parseDefaultsAndPresets(j);

    if (j.contains("polling")) {
        const auto& p = j["polling"];
        if (p.contains("debounce_ms")) config_.polling.debounce_ms = p["debounce_ms"].get<int>();
        if (p.contains("polling_interval_ms")) config_.polling.polling_interval_ms = p["polling_interval_ms"].get<int>();
        if (p.contains("state_publish_interval_ms")) config_.polling.state_publish_interval_ms = p["state_publish_interval_ms"].get<int>();
    }

    if (j.contains("runtime")) {
        const auto& r = j["runtime"];
        if (r.contains("mock_mode")) config_.runtime.mock_mode = r["mock_mode"].get<bool>();
    }

    if (j.contains("logging")) {
        const auto& l = j["logging"];
        if (l.contains("dir")) config_.logging.dir = l["dir"].get<std::string>();
        if (l.contains("level")) config_.logging.level = l["level"].get<std::string>();
        if (l.contains("retention_days")) config_.logging.retention_days = l["retention_days"].get<int>();
    }

    if (j.contains("zmq")) {
        const auto& z = j["zmq"];
        if (z.contains("trigger_request_endpoint")) config_.zmq.trigger_request_endpoint = z["trigger_request_endpoint"].get<std::string>();
        if (z.contains("output_command_bind_endpoint")) config_.zmq.output_command_bind_endpoint = z["output_command_bind_endpoint"].get<std::string>();
        if (z.contains("control_subscriber_endpoint")) config_.zmq.control_subscriber_endpoint = z["control_subscriber_endpoint"].get<std::string>();
        if (z.contains("topic_server_control")) config_.zmq.topic_server_control = z["topic_server_control"].get<std::string>();
        if (z.contains("input_event_publish_bind_endpoint")) config_.zmq.input_event_publish_bind_endpoint = z["input_event_publish_bind_endpoint"].get<std::string>();
        if (z.contains("port_state_publish_bind_endpoint")) config_.zmq.port_state_publish_bind_endpoint = z["port_state_publish_bind_endpoint"].get<std::string>();
        if (z.contains("request_timeout_ms")) config_.zmq.request_timeout_ms = z["request_timeout_ms"].get<int>();
        if (z.contains("trigger_ack_timeout_ms")) {
            config_.zmq.trigger_ack_timeout_ms = z["trigger_ack_timeout_ms"].get<int>();
        }
        if (z.contains("control_rep_bind_endpoint")) {
            config_.zmq.control_rep_bind_endpoint = z["control_rep_bind_endpoint"].get<std::string>();
        }
        if (z.contains("done_request_endpoint")) {
            config_.zmq.done_request_endpoint = z["done_request_endpoint"].get<std::string>();
        }
    }

    if (j.contains("trigger") && j["trigger"].is_object()) {
        const auto& t = j["trigger"];
        if (t.contains("busy_response") && t["busy_response"].is_object()) {
            const auto& b = t["busy_response"];
            if (b.contains("output_lines") && b["output_lines"].is_array()) {
                config_.trigger.busy_response.output_lines.clear();
                for (const auto& line : b["output_lines"]) {
                    config_.trigger.busy_response.output_lines.push_back(line.get<int>());
                }
            }
        }
    }

    // 是否显式提供了完整 inputs（旧格式）：提供则直接使用，不展开预设。
    const bool has_explicit_inputs = j.contains("inputs") && j["inputs"].is_array();
    config_.inputs.clear();
    if (has_explicit_inputs) {
        for (const auto& item : j["inputs"]) {
            InputPinConfig pin;
            if (item.contains("line")) pin.line = item["line"].get<int>();
            if (item.contains("name")) pin.name = item["name"].get<std::string>();
            // 角色：缺省 = trigger（旧配置零迁移）；非法值回退 trigger 并告警。
            if (item.contains("role") && item["role"].is_string()) {
                pin.role = normalizeInputRole(item["role"].get<std::string>());
            }
            if (item.contains("trigger_on_rising")) pin.trigger_on_rising = item["trigger_on_rising"].get<bool>();
            if (item.contains("trigger_on_falling")) pin.trigger_on_falling = item["trigger_on_falling"].get<bool>();
            if (item.contains("event_delay_ms")) pin.event_delay_ms = item["event_delay_ms"].get<int>();
            config_.inputs.push_back(pin);
        }
    }

    config_.outputs.clear();
    if (j.contains("outputs") && j["outputs"].is_array()) {
        for (const auto& item : j["outputs"]) {
            OutputPinConfig pin;
            if (item.contains("line")) pin.line = item["line"].get<int>();
            if (item.contains("name")) pin.name = item["name"].get<std::string>();
            if (item.contains("active_high")) pin.active_high = item["active_high"].get<bool>();
            if (item.contains("default_on")) pin.default_on = item["default_on"].get<bool>();
            if (item.contains("command_delay_ms")) pin.command_delay_ms = item["command_delay_ms"].get<int>();
            if (item.contains("hold_ms")) pin.hold_ms = item["hold_ms"].get<int>();
            if (item.contains("shift_count")) pin.shift_count = item["shift_count"].get<int>();
            if (item.contains("shift_source_line")) pin.shift_source_line = item["shift_source_line"].get<int>();
            config_.outputs.push_back(pin);
        }
    }

    config_.signals.clear();
    // 显式出现在 signals 段中的信号名；未显式出现的信号使用内置默认映射（默认启用）。
    std::vector<std::string> explicit_signals;
    if (j.contains("signals") && j["signals"].is_object()) {
        for (auto it = j["signals"].begin(); it != j["signals"].end(); ++it) {
            explicit_signals.push_back(it.key());
            SignalConfig sc;
            sc.name = it.key();
            if (it.value().is_object()) {
                if (it.value().contains("output")) sc.output = it.value()["output"].get<std::string>();
                // 动态延时开关，默认开启；省略字段视为 true。
                if (it.value().contains("dynamic_delay_enabled") &&
                    it.value()["dynamic_delay_enabled"].is_boolean()) {
                    sc.dynamic_delay_enabled = it.value()["dynamic_delay_enabled"].get<bool>();
                }
            } else if (it.value().is_string()) {
                sc.output = it.value().get<std::string>();
            }
            if (!sc.output.empty()) {
                config_.signals.push_back(sc);
            }
            // output 为空：显式禁用该信号，不加入映射（pulse 时返回 signal not configured）。
        }
    }

    // 内置默认信号映射：未显式配置的信号使用默认输出口（不再视为未启用）。
    // 显式配置可覆盖；默认均开启动态延时。
    {
        static const struct DefaultSignal { const char* name; const char* output; } kDefaultSignals[] = {
            {"spray", "O7"},
            {"reject", "O8"},
            {"alarm", "O6"},
            {"ok", "O5"},
        };
        for (const auto& d : kDefaultSignals) {
            bool found = false;
            for (const auto& s : config_.signals) {
                if (s.name == d.name) {
                    found = true;
                    break;
                }
            }
            if (found) {
                continue;
            }
            // 显式出现但被禁用（output 为空）的信号不补默认。
            bool explicitly_present = false;
            for (const auto& name : explicit_signals) {
                if (name == d.name) {
                    explicitly_present = true;
                    break;
                }
            }
            if (explicitly_present) {
                continue;
            }
            SignalConfig sc;
            sc.name = d.name;
            sc.output = d.output;
            sc.dynamic_delay_enabled = true;
            config_.signals.push_back(sc);
        }
    }

    // ===== 芯片组预设应用 =====
    // 1) 无显式 inputs（新格式仅 {"chipset":...}）→ 完整展开（line 映射 + 输入方式 + 信号/busy）；
    // 2) 有显式 inputs（主控 UI 全量保存）→ 仅应用芯片组的输入监测方式
    //    （input_mode/event_debounce_ms 由 chipset 预设决定，line 映射用显式值）。
    if (j.contains("chipset")) {
        if (!presets_loaded_) {
            // 防静默降级：chipset 存在但预设未加载（默认配置文件缺失/损坏）时拒绝启动，
            // 避免新芯片组以轮询方式运行导致短脉冲信号遗漏。
            std::cerr << "配置包含 chipset 字段但芯片组预设未加载"
                      << "（默认配置文件 config/gpio_service.json 缺失或损坏？）。"
                      << "拒绝启动以避免信号遗漏。" << std::endl;
            return false;
        }
        const auto preset_it = chipset_presets_.find(config_.chipset);
        if (preset_it == chipset_presets_.end()) {
            std::cerr << "未找到芯片组预设: " << config_.chipset << std::endl;
            return false;
        }
        if (!has_explicit_inputs) {
            if (!expandChipset()) {
                return false;
            }
        } else {
            // 有显式 inputs（主控 UI 全量保存）：应用芯片组的输入监测方式。
            // 注意：line 与 chipset 的一致性校验不再在此处执行（否则硬件判别无法介入），
            // 改由 GpioServiceManager::initialize 硬件判别后调用 validateChipsetConsistency() 把关。
            config_.input_mode = preset_it->second.input_mode.empty()
                                     ? defaults_.input_mode
                                     : preset_it->second.input_mode;
            config_.event_debounce_ms = defaults_.event_debounce_ms;
        }
    }

    return validate();
}

bool ConfigManager::applyHardwareChipset(const std::string& hw_chipset) {
    const auto it = chipset_presets_.find(hw_chipset);
    if (it == chipset_presets_.end()) {
        std::cerr << "硬件判别出的芯片组无预设: " << hw_chipset << std::endl;
        return false;
    }
    const ChipsetPreset& preset = it->second;
    config_.chipset = hw_chipset;
    config_.input_mode = preset.input_mode.empty() ? defaults_.input_mode : preset.input_mode;
    config_.event_debounce_ms = defaults_.event_debounce_ms;

    if (config_.inputs.empty() && config_.outputs.empty()) {
        // 最小格式（无显式 line）：按预设完整展开（默认参数）。
        return expandChipset();
    }
    // 有显式 line（DB 全量配置）：按位置覆盖 line 与 name（硬件唯一来源），
    // 保留用户参数（延时/极性/移位等）。
    std::unordered_map<int, int> input_remap, output_remap;
    for (size_t i = 0; i < preset.input_lines.size() && i < config_.inputs.size(); ++i) {
        input_remap[config_.inputs[i].line] = preset.input_lines[i];
        config_.inputs[i].line = preset.input_lines[i];
        config_.inputs[i].name = (i < preset.input_names.size() && !preset.input_names[i].empty())
                                     ? preset.input_names[i]
                                     : "I" + std::to_string(i + 1);
    }
    for (size_t i = 0; i < preset.output_lines.size() && i < config_.outputs.size(); ++i) {
        output_remap[config_.outputs[i].line] = preset.output_lines[i];
        config_.outputs[i].line = preset.output_lines[i];
        config_.outputs[i].name = (i < preset.output_names.size() && !preset.output_names[i].empty())
                                      ? preset.output_names[i]
                                      : "O" + std::to_string(i + 1);
    }
    for (auto& output : config_.outputs) {
        const auto source = input_remap.find(output.shift_source_line);
        if (source != input_remap.end()) output.shift_source_line = source->second;
    }
    for (auto& line : config_.trigger.busy_response.output_lines) {
        const auto output = output_remap.find(line);
        if (output != output_remap.end()) line = output->second;
    }
    return validate();
}

bool ConfigManager::expandChipset() {
    const auto it = chipset_presets_.find(config_.chipset);    if (it == chipset_presets_.end()) {
        std::cerr << "未找到芯片组预设: " << config_.chipset << std::endl;
        return false;
    }
    const ChipsetPreset& preset = it->second;

    config_.input_mode = preset.input_mode.empty() ? defaults_.input_mode : preset.input_mode;
    config_.event_debounce_ms = defaults_.event_debounce_ms;

    config_.inputs.clear();
    for (size_t i = 0; i < preset.input_lines.size(); ++i) {
        InputPinConfig pin;
        pin.line = preset.input_lines[i];
        pin.name = (i < preset.input_names.size() && !preset.input_names[i].empty())
                       ? preset.input_names[i]
                       : "I" + std::to_string(i + 1);
        pin.role = "trigger";  // 预设展开默认全部为检测触发（旧行为 = any）
        pin.trigger_on_rising = false;
        pin.trigger_on_falling = true;
        pin.event_delay_ms = 0;
        config_.inputs.push_back(pin);
    }

    config_.outputs.clear();
    for (size_t i = 0; i < preset.output_lines.size(); ++i) {
        OutputPinConfig pin;
        pin.line = preset.output_lines[i];
        pin.name = (i < preset.output_names.size() && !preset.output_names[i].empty())
                       ? preset.output_names[i]
                       : "O" + std::to_string(i + 1);
        pin.active_high = defaults_.outputs_active_high;
        pin.default_on = defaults_.outputs_default_on;
        pin.command_delay_ms = defaults_.outputs_command_delay_ms;
        pin.hold_ms = defaults_.outputs_hold_ms;
        pin.shift_count = 0;
        pin.shift_source_line = -1;
        config_.outputs.push_back(pin);
    }

    // 语义信号：signal_order[k] → outputs 数组第 k 个输出口（O{k+1}）。
    config_.signals.clear();
    for (size_t k = 0; k < defaults_.signal_order.size(); ++k) {
        if (k >= config_.outputs.size()) {
            break;
        }
        SignalConfig sc;
        sc.name = defaults_.signal_order[k];
        sc.output = config_.outputs[k].name;
        sc.dynamic_delay_enabled = true;
        config_.signals.push_back(sc);
    }

    // busy 拒收口：busy_response 指定信号名对应的输出口 line。
    config_.trigger.busy_response.output_lines.clear();
    for (const auto& s : config_.signals) {
        if (s.name != defaults_.busy_response) {
            continue;
        }
        for (const auto& out : config_.outputs) {
            if (out.name == s.output) {
                config_.trigger.busy_response.output_lines.push_back(out.line);
                break;
            }
        }
        break;
    }

    std::cout << "[CFG] chipset=" << config_.chipset
              << ", input_mode=" << config_.input_mode
              << ", input_lines=[";
    for (size_t i = 0; i < config_.inputs.size(); ++i) {
        if (i) std::cout << ",";
        std::cout << config_.inputs[i].line;
    }
    std::cout << "], output_lines=[";
    for (size_t i = 0; i < config_.outputs.size(); ++i) {
        if (i) std::cout << ",";
        std::cout << config_.outputs[i].line;
    }
    std::cout << "]" << std::endl;

    return true;
}

bool ConfigManager::validate() const {
    // 输入口角色一致性（R2/R3）：
    // - role="done" 至多 1 路：>1 视为歧义，拒绝启动；
    // - 无 role="trigger" 时告警（仅 UI 手动触发可用），不阻断。
    {
        const InputPinConfig* done_pin = nullptr;
        bool has_trigger_role = false;
        for (const auto& in : config_.inputs) {
            if (in.role == "done") {
                if (done_pin != nullptr) {
                    std::cerr << "inputs[].role=\"done\" 超过 1 路（完成信号必须唯一）: "
                              << "name=" << done_pin->name << "(line=" << done_pin->line << ") 与 "
                              << "name=" << in.name << "(line=" << in.line << ") 冲突" << std::endl;
                    return false;
                }
                done_pin = &in;
            } else if (in.role == "trigger") {
                has_trigger_role = true;
            }
        }
        if (!has_trigger_role && !config_.inputs.empty()) {
            std::cerr << "[CFG] 警告: 没有任何输入口为 role=\"trigger\"（检测触发），"
                      << "主控只能通过 UI 手动触发工作流" << std::endl;
        }
        if (done_pin != nullptr) {
            std::cout << "[CFG] 完成信号口: name=" << done_pin->name
                      << ", line=" << done_pin->line << std::endl;
        }
    }

    for (const int line : config_.trigger.busy_response.output_lines) {
        bool found = false;
        for (const auto& out : config_.outputs) {
            if (out.line == line) {
                found = true;
                break;
            }
        }
        if (!found) {
            std::cerr << "trigger.busy_response.output_lines 包含未配置的输出口 line="
                      << line << std::endl;
            return false;
        }
    }

    for (const auto& out : config_.outputs) {
        if (out.shift_count <= 0) {
            continue;
        }
        if (out.shift_source_line < 0) {
            std::cerr << "outputs." << out.name << " 启用移位(shift_count>0)但未配置 shift_source_line"
                      << std::endl;
            return false;
        }
        bool found_input = false;
        for (const auto& in : config_.inputs) {
            if (in.line == out.shift_source_line) {
                found_input = true;
                break;
            }
        }
        if (!found_input) {
            std::cerr << "outputs." << out.name << " 的 shift_source_line=" << out.shift_source_line
                      << " 不属于 inputs" << std::endl;
            return false;
        }
    }

    for (const auto& s : config_.signals) {
        bool found = false;
        for (const auto& out : config_.outputs) {
            if (out.name == s.output) {
                found = true;
                break;
            }
        }
        if (!found) {
            std::cerr << "signals." << s.name << " 引用的输出口未配置: " << s.output << std::endl;
            return false;
        }
    }

    return true;
}

AppConfig ConfigManager::loadSnapshot(const std::string& path) const {
    AppConfig snapshot = config_;
    ConfigManager temp;
    temp.inheritPresets(*this);
    if (!temp.loadFromFile(path)) {
        return config_;
    }
    snapshot = temp.config();
    return snapshot;
}

} // namespace GPIOService
