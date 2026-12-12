#ifndef PRINT_CONTROL_LIBGPIOD_BACKEND_H
#define PRINT_CONTROL_LIBGPIOD_BACKEND_H

#include "Config.h"
#include "IGpioBackend.h"

#include <optional>
#include <string>
#include <unordered_map>

struct gpiod_chip;
struct gpiod_line;

namespace GPIOService {

class LibgpiodBackend : public IGpioBackend {
public:
    explicit LibgpiodBackend(const AppConfig& config);
    ~LibgpiodBackend() override;

    bool initialize() override;
    std::optional<int> readInput(int line) const override;
    bool writeOutput(int line, bool on_logic_level) override;

    // 事件模式（新芯片组中断式输入，libgpiod v1 边沿事件 API）
    bool supportsEvents() const override;
    bool requestInputEvents(int line, bool rising, bool falling) override;
    bool waitForInputEvent(InputEvent& ev, int timeout_ms) override;

private:
    void cleanup();
    bool initializeMockMode();
    bool initializeChipLines();
    int toPhysicalValue(const OutputPinConfig& pin, bool on_logic_level) const;
    const OutputPinConfig* findOutputPin(int line) const;

private:
    const AppConfig& config_;
    gpiod_chip* chip_ = nullptr;
    std::unordered_map<int, gpiod_line*> input_lines_;
    std::unordered_map<int, gpiod_line*> output_lines_;
    std::unordered_map<int, int> mock_values_;

    // 事件模式：已申请边沿事件的 line -> 句柄（事件申请后该 line 不再放入 input_lines_，
    // 但仍可 gpiod_line_get_value 读取当前电平，供双读确认与端口状态缓存使用）。
    struct EventLine {
        gpiod_line* line = nullptr;
    };
    std::unordered_map<int, EventLine> event_lines_;
    bool events_enabled_ = false;
};

} // namespace GPIOService

#endif
