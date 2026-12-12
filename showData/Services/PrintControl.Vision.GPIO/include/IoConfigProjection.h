#pragma once

#include <nlohmann/json.hpp>
#include <set>
#include <stdexcept>
#include <string>

namespace GPIOService {
// 安装入口用此只读能力声明识别未包含七路配置兼容处理的旧程序。
inline nlohmann::json gpioConfigCapabilities() {
    return {{"shared_io_config_version", 1}, {"output_names", {"O5", "O6", "O7", "O8"}}};
}

// 产品保留七路输出；本机 GPIO 只允许申请 O5..O8，不能把额外逻辑 ID 当成硬件 line。
inline void projectGpioConfig(nlohmann::json& config) {
    using nlohmann::json;
    if (!config.contains("outputs") || !config["outputs"].is_array()) return;
    const std::set<std::string> supported{"O5", "O6", "O7", "O8"};
    std::set<int> removed;
    json outputs = json::array();
    for (const auto& output : config["outputs"]) {
        if (!supported.count(output.value("name", ""))) removed.insert(output.value("line", -1));
    }
    if (removed.empty()) return;
    if (config.contains("signals") && config["signals"].is_object()) {
        for (auto it = config["signals"].begin(); it != config["signals"].end(); ++it) {
            const std::string output = it.value().is_string() ? it.value().get<std::string>() : it.value().value("output", "");
            if (!output.empty() && !supported.count(output))
                throw std::runtime_error("GPIO does not support signals." + it.key() + " output " + output);
        }
    }
    if (config.contains("trigger") && config["trigger"].contains("busy_response")) {
        const auto& busy = config["trigger"]["busy_response"];
        if (busy.contains("output_lines")) for (const auto& line : busy["output_lines"])
            if (removed.count(line.get<int>())) throw std::runtime_error("GPIO busy output references an Ethernet-only port");
    }
    for (const auto& name : {"O5", "O6", "O7", "O8"})
        for (const auto& output : config["outputs"])
            if (output.value("name", "") == name) outputs.push_back(output);
    config["outputs"] = std::move(outputs);
}
} // namespace GPIOService
