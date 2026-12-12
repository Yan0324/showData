#ifndef PRINT_CONTROL_GPIO_BACKEND_H
#define PRINT_CONTROL_GPIO_BACKEND_H

#include <optional>

namespace GPIOService {

/// 输入边沿事件（新芯片组中断式输入）。
struct InputEvent {
    int line = -1;        // gpiochip 内部 line offset
    int edge = 0;         // 1=上升沿, 0=下降沿（v1: GPIOD_LINE_EVENT_RISING/FALLING_EDGE）
    long long ts_ms = 0;  // 内核事件时间戳（毫秒）
};

class IGpioBackend {
public:
    virtual ~IGpioBackend() = default;

    // `line` 使用 gpiochip 内部的 line offset，不是旧式 sysfs 的全局 GPIO 编号。
    virtual bool initialize() = 0;
    virtual std::optional<int> readInput(int line) const = 0;
    virtual bool writeOutput(int line, bool on_logic_level) = 0;

    // ===== 事件模式接口（新芯片组中断式输入；默认不支持，LibgpiodBackend 覆盖）=====
    /// 当前后端是否支持中断式边沿事件（mock 模式不支持）。
    virtual bool supportsEvents() const { return false; }
    /// 申请指定 line 的边沿事件监听（rising/falling 至少一个为 true）。
    virtual bool requestInputEvents(int line, bool rising, bool falling) {
        (void)line;
        (void)rising;
        (void)falling;
        return false;
    }
    /// 阻塞等待任意已申请 line 的边沿事件；超时返回 false。
    virtual bool waitForInputEvent(InputEvent& ev, int timeout_ms) {
        (void)ev;
        (void)timeout_ms;
        return false;
    }
};

} // namespace GPIOService

#endif
