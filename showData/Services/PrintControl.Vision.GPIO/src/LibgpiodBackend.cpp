#include "LibgpiodBackend.h"

#include <gpiod.h>

#include <chrono>
#include <filesystem>
#include <iostream>
#include <thread>

namespace {
constexpr const char* kConsumerName = "printcontrol-vision-gpio";
}

namespace GPIOService {

LibgpiodBackend::LibgpiodBackend(const AppConfig& config) : config_(config) {}

LibgpiodBackend::~LibgpiodBackend() {
    cleanup();
}

bool LibgpiodBackend::initialize() {
    cleanup();
    return config_.runtime.mock_mode ? initializeMockMode() : initializeChipLines();
}

std::optional<int> LibgpiodBackend::readInput(int line) const {
    if (config_.runtime.mock_mode) {
        const auto it = mock_values_.find(line);
        if (it == mock_values_.end()) return std::nullopt;
        return it->second;
    }

    auto input_it = input_lines_.find(line);
    if (input_it != input_lines_.end()) {
        const int value = gpiod_line_get_value(input_it->second);
        return value < 0 ? std::nullopt : std::optional<int>(value);
    }

    // 事件模式：line 以边沿事件方式申请（未放入 input_lines_），仍可读取当前电平。
    auto event_it = event_lines_.find(line);
    if (event_it != event_lines_.end()) {
        const int value = gpiod_line_get_value(event_it->second.line);
        return value < 0 ? std::nullopt : std::optional<int>(value);
    }

    auto output_it = output_lines_.find(line);
    if (output_it != output_lines_.end()) {
        const int value = gpiod_line_get_value(output_it->second);
        return value < 0 ? std::nullopt : std::optional<int>(value);
    }

    return std::nullopt;
}

bool LibgpiodBackend::writeOutput(int line, bool on_logic_level) {
    const auto* pin = findOutputPin(line);
    if (pin == nullptr) return false;

    // 外部命令传入的是逻辑开关，backend 在这里转换成实际电气极性。
    const int physical_value = toPhysicalValue(*pin, on_logic_level);
    mock_values_[line] = physical_value;

    if (config_.runtime.mock_mode) return true;

    const auto it = output_lines_.find(line);
    if (it == output_lines_.end()) return false;
    return gpiod_line_set_value(it->second, physical_value) == 0;
}

void LibgpiodBackend::cleanup() {
    for (auto& [_, line] : input_lines_) {
        if (line != nullptr) gpiod_line_release(line);
    }
    input_lines_.clear();

    for (auto& [_, line] : output_lines_) {
        if (line != nullptr) gpiod_line_release(line);
    }
    output_lines_.clear();

    for (auto& [_, el] : event_lines_) {
        if (el.line != nullptr) gpiod_line_release(el.line);
    }
    event_lines_.clear();
    events_enabled_ = false;

    if (chip_ != nullptr) {
        gpiod_chip_close(chip_);
        chip_ = nullptr;
    }

    mock_values_.clear();
}

bool LibgpiodBackend::initializeMockMode() {
    for (const auto& pin : config_.inputs) {
        mock_values_[pin.line] = 0;
    }

    for (const auto& pin : config_.outputs) {
        // Mock 模式保存的是物理电平，这样读回行为能和真实硬件保持一致。
        mock_values_[pin.line] = toPhysicalValue(pin, pin.default_on);
    }

    return true;
}

bool LibgpiodBackend::initializeChipLines() {
    // `gpio_chip` 对应 /dev/gpiochipN，配置里的 `line` 是该 chip 内部的 offset。
    // PCH GPIO（INT344B）存在偶发启动时序问题：设备节点可能延迟出现。
    // 打开 chip 前等待设备就绪（最多 30 秒），避免服务启动失败/重启风暴。
    const std::string chip_path = "/dev/gpiochip" + std::to_string(config_.gpio_chip);
    for (int i = 0; i < 30; ++i) {
        if (std::filesystem::exists(chip_path)) {
            break;
        }
        std::this_thread::sleep_for(std::chrono::seconds(1));
    }

    chip_ = gpiod_chip_open_by_number(config_.gpio_chip);
    if (chip_ == nullptr) {
        std::cerr << "打开 /dev/gpiochip" << config_.gpio_chip << " 失败" << std::endl;
        return false;
    }

    for (const auto& pin : config_.inputs) {
        // 事件模式（新芯片组）：以边沿事件方式申请，both 边沿订阅以感知电平恢复。
        if (config_.input_mode == "edge_event") {
            if (!requestInputEvents(pin.line, true, true)) {
                std::cerr << "申请输入事件失败（该 line 可能不支持中断）: line=" << pin.line
                          << ", gpiochip=" << config_.gpio_chip << std::endl;
                cleanup();
                return false;
            }
            continue;
        }

        gpiod_line* line = gpiod_chip_get_line(chip_, pin.line);
        if (line == nullptr) {
            std::cerr << "获取输入引脚失败: line=" << pin.line
                      << ", gpiochip=" << config_.gpio_chip << std::endl;
            cleanup();
            return false;
        }
        if (gpiod_line_request_input(line, kConsumerName) != 0) {
            std::cerr << "申请输入引脚失败: line=" << pin.line
                      << ", gpiochip=" << config_.gpio_chip << std::endl;
            cleanup();
            return false;
        }
        input_lines_[pin.line] = line;
        mock_values_[pin.line] = 0;
    }

    for (const auto& pin : config_.outputs) {
        gpiod_line* line = gpiod_chip_get_line(chip_, pin.line);
        if (line == nullptr) {
            std::cerr << "获取输出引脚失败: line=" << pin.line
                      << ", gpiochip=" << config_.gpio_chip << std::endl;
            cleanup();
            return false;
        }

        const int default_physical = toPhysicalValue(pin, pin.default_on);
        // 申请输出线时直接带上初始电平，避免服务启动时对外部电路造成瞬时抖动。
        if (gpiod_line_request_output(line, kConsumerName, default_physical) != 0) {
            std::cerr << "申请输出引脚失败: line=" << pin.line
                      << ", gpiochip=" << config_.gpio_chip << std::endl;
            cleanup();
            return false;
        }

        output_lines_[pin.line] = line;
        mock_values_[pin.line] = default_physical;
    }

    return true;
}

bool LibgpiodBackend::supportsEvents() const {
    return !config_.runtime.mock_mode;
}

bool LibgpiodBackend::requestInputEvents(int line, bool rising, bool falling) {
    if (config_.runtime.mock_mode || chip_ == nullptr) {
        return false;
    }
    const auto it = event_lines_.find(line);
    if (it != event_lines_.end()) {
        return true;  // 已申请
    }

    gpiod_line* l = gpiod_chip_get_line(chip_, line);
    if (l == nullptr) {
        return false;
    }

    int rc = -1;
    if (rising && falling) {
        rc = gpiod_line_request_both_edges_events(l, kConsumerName);
    } else if (rising) {
        rc = gpiod_line_request_rising_edge_events(l, kConsumerName);
    } else if (falling) {
        rc = gpiod_line_request_falling_edge_events(l, kConsumerName);
    }
    if (rc != 0) {
        return false;
    }

    event_lines_[line] = EventLine{l};
    events_enabled_ = true;
    return true;
}

bool LibgpiodBackend::waitForInputEvent(InputEvent& ev, int timeout_ms) {
    if (!events_enabled_ || event_lines_.empty()) {
        return false;
    }
    // libgpiod v2 的 event_wait 超时参数为相对 timespec（v1 为纳秒 long）。
    struct timespec timeout_ts;
    timeout_ts.tv_sec = timeout_ms / 1000;
    timeout_ts.tv_nsec = (timeout_ms % 1000) * 1000000L;

    // 单 line：直接等待。
    if (event_lines_.size() == 1) {
        auto& [line, el] = *event_lines_.begin();
        if (gpiod_line_event_wait(el.line, &timeout_ts) != 1) {
            return false;
        }
        gpiod_line_event ge;
        if (gpiod_line_event_read(el.line, &ge) != 0) {
            return false;
        }
        ev.line = line;
        ev.edge = (ge.event_type == GPIOD_LINE_EVENT_RISING_EDGE) ? 1 : 0;
        ev.ts_ms = ge.ts.tv_sec * 1000LL + ge.ts.tv_nsec / 1000000LL;
        return true;
    }

    // 多 line：bulk 等待（任一 line 有事件即返回第一个）。
    gpiod_line_bulk bulk;
    gpiod_line_bulk_init(&bulk);
    for (const auto& [_, el] : event_lines_) {
        gpiod_line_bulk_add(&bulk, el.line);
    }
    gpiod_line_bulk ready;
    gpiod_line_bulk_init(&ready);
    const int ret = gpiod_line_event_wait_bulk(&bulk, &timeout_ts, &ready);
    if (ret != 1) {
        return false;
    }
    const int num = gpiod_line_bulk_num_lines(&ready);
    for (int i = 0; i < num; ++i) {
        gpiod_line* l = gpiod_line_bulk_get_line(&ready, i);
        if (l == nullptr) {
            continue;
        }
        gpiod_line_event ge;
        if (gpiod_line_event_read(l, &ge) != 0) {
            continue;
        }
        int line = -1;
        for (const auto& [ln, el] : event_lines_) {
            if (el.line == l) {
                line = ln;
                break;
            }
        }
        if (line < 0) {
            continue;
        }
        ev.line = line;
        ev.edge = (ge.event_type == GPIOD_LINE_EVENT_RISING_EDGE) ? 1 : 0;
        ev.ts_ms = ge.ts.tv_sec * 1000LL + ge.ts.tv_nsec / 1000000LL;
        return true;
    }
    return false;
}

int LibgpiodBackend::toPhysicalValue(const OutputPinConfig& pin, bool on_logic_level) const {
    // 工业板卡上常见 ActiveLow 输出，因此逻辑“开”可能对应物理低电平。
    return pin.active_high ? (on_logic_level ? 1 : 0) : (on_logic_level ? 0 : 1);
}

const OutputPinConfig* LibgpiodBackend::findOutputPin(int line) const {
    for (const auto& pin : config_.outputs) {
        if (pin.line == line) return &pin;
    }
    return nullptr;
}

} // namespace GPIOService
