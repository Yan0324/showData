#ifndef PRINT_CONTROL_GPIO_SERVICE_H
#define PRINT_CONTROL_GPIO_SERVICE_H

#include "Config.h"
#include "IGpioBackend.h"

#include <atomic>
#include <condition_variable>
#include <deque>
#include <functional>
#include <memory>
#include <mutex>
#include <optional>
#include <thread>
#include <unordered_map>
#include <vector>

#include <zmq.hpp>

namespace GPIOService {

class GpioServiceManager {
public:
    GpioServiceManager();
    ~GpioServiceManager();

    bool initialize(const std::string& config_path, const std::string& runtime_config_json_path);
    bool start();
    void waitForShutdown();
    void stop();

private:
    struct PinRuntimeState {
        int last_value = 0;
        bool initialized = false;
        // 边沿触发：记录下降/上升沿的发生时间，-1 表示无待处理边沿
        long long edge_time_ms = -1;
        // 边沿方向对应的目标确认电平（0=LOW/下降沿，1=HIGH/上升沿）
        int edge_active_value = 0;
        bool triggered_in_current_active = false;
        bool ng_pulsed_in_current_active = false;
        // 非阻塞两次采样确认：confirm_pending=已过防抖等待第二次采样；confirm_first_value=第一次采样值；
        // confirm_retries=确认失败重试次数（防抖动/瞬时翻转导致信号被误丢）。
        bool confirm_pending = false;
        int confirm_first_value = 0;
        int confirm_retries = 0;
    };

    // 移位后输出：pulse 请求入队等待计数源输入口节拍推进的待执行项。
    struct ShiftRequest {
        bool on = true;
        int deduct_ms = 0; // 弹出后计算延时 = max(0, command_delay_ms - deduct_ms)
        int remaining = 1; // 还需等待的计数源触发次数，归零后执行。
                           // 所有请求均从 shift_count-1 起算（自身产品触发已计入）；
                           // 每次计数源触发对队列中所有请求各递减一次，互不排队阻塞。
    };

    // 触发发送：检测线程确认成功后单槽投递给独立发送线程（REQ/REP 不阻塞检测线程）。
    // 槽位被占用时新信号按"忙碌剔除"语义本地输出剔除脉冲：不排队、不静默丢失。
    struct PendingTrigger {
        int line = -1;
        int value = 0;
        long long ts_ms = 0;
    };

    long long nowMs() const;
    void pollingLoop();
    void eventLoop();
    void commandLoop();
    void handleInputLevel(const InputPinConfig& pin, int value, long long now_ms);
    bool shouldTreatAsActive(const InputPinConfig& pin, int value) const;
    const InputPinConfig* findInputPin(int line) const;
    std::string sendTriggerRequestAndWaitReply(const InputPinConfig& pin,
                                               int value,
                                               long long ts_ms,
                                               const std::string& topic);
    void rebuildTriggerReqSocket(const std::string& reason);
    /// 触发发送线程：独立处理 REQ/REP 与忙碌剔除，检测/轮询线程不被 100ms 级等待阻塞。
    void triggerSenderLoop();
    /// 发送单个触发任务（REQ/REP + busy/error 剔除 + 限次重试）。
    void sendTriggerJob(const PendingTrigger& job);
    /// 单槽投递触发任务；返回 false 表示发送线程忙（调用方按"忙碌剔除"处理）。
    bool enqueueTrigger(const PendingTrigger& job);
    void handleBusyTriggerResponse(const std::string& reply_json,
                                   const InputPinConfig& pin,
                                   long long ts_ms);
    void executeBusyResponseOutputs();
    void pulseOutputLine(const OutputPinConfig& pin_cfg, bool on = true, int override_delay_ms = -1);
    bool enqueueShiftRequest(const OutputPinConfig& pin_cfg, bool on, int deduct_ms);
    void advanceShiftQueuesForLine(int input_line);
    void clearShiftQueues();
    const OutputPinConfig* findOutputPinConfig(int line) const;
    const OutputPinConfig* findOutputPinConfigByName(const std::string& name) const;
    const OutputPinConfig* resolveSignalOutput(const std::string& signal) const;
    std::string handleOutputCommand(const std::string& request);

    // ===== 完成信号（role="done"）独立通道 =====
    /// 是否存在 role="done" 的输入口（决定是否创建 done 通道）。
    bool hasDoneRoleInput() const;
    /// done 专用发送线程：REQ/REP 独立于 trigger 单槽；ok/ignored 视为成功；
    /// error/timeout 限次重试后静默丢弃（绝不输出剔除脉冲），由主控看门狗兜底。
    void doneSenderLoop();
    /// 单槽投递 done 事件；返回 false 表示 done 发送线程忙（按产品节拍物理上不应发生，
    /// 丢弃并记 warn，主控看门狗兜底）。
    bool enqueueDone(const PendingTrigger& job);
    /// 发送单个 done 任务（topic=gpio/input/done）。
    void sendDoneJob(const PendingTrigger& job);
    /// done 通道单次 REQ/REP（独立 socket，超时/异常后重建）。
    std::string sendDoneRequestAndWaitReply(const InputPinConfig& pin, int value, long long ts_ms);
    void rebuildDoneReqSocket(const std::string& reason);
    /// 输入确认触发后按角色分流（trigger：原样；done：done 通道；none：不上报）。
    void dispatchConfirmedInput(const InputPinConfig& pin, int value, long long emit_ts_ms);
    /// 角色工具。
    static bool isDoneRole(const InputPinConfig& pin);
    static bool isTriggerRole(const InputPinConfig& pin);

    void handleMessage(const std::string& topic, const std::string& payload);
    void handleServerControlMessage(const std::string& topic, const std::string& payload);
    void scheduleServiceRestartFromControl(const std::string& request_id);
    void reloadConfig();
    // false 表示产品配置引用本机不存在的端口，禁止沿用旧产品配置运行。
    bool syncDatabaseIntoRuntimeConfigOrLog();
    bool applyHotReload();
    void controlRepLoop();

    void initPortStateCache();
    void publishPortStateIfDirty(long long now_ms);
    std::string buildPortStatePayload(long long now_ms) const;
    std::string buildLivePortStatePayload(long long now_ms);
    bool updatePortPhysicalState(int line, int physical_value);

private:
    std::mutex lifecycle_mutex_;
    std::string config_path_;
    std::string runtime_config_json_path_;
    std::atomic<bool> shutdown_requested_{false};
    std::atomic<bool> restart_in_progress_{false};

    AppConfig config_{};
    std::unique_ptr<IGpioBackend> backend_;
    std::atomic<bool> running_{false};
    std::unique_ptr<zmq::context_t> context_;
    std::unique_ptr<zmq::socket_t> trigger_req_socket_;
    std::unique_ptr<zmq::socket_t> input_event_pub_socket_;
    std::unique_ptr<zmq::socket_t> port_state_pub_socket_;
    std::unique_ptr<zmq::socket_t> output_rep_socket_;
    std::unique_ptr<zmq::socket_t> control_sub_socket_;
    std::unique_ptr<zmq::socket_t> control_rep_socket_;
    std::thread control_rep_thread_;
    std::unordered_map<int, PinRuntimeState> pin_states_;

    // Cache for publishing full port states (input + output).
    // Updated by pollingLoop (inputs) and commandLoop (outputs). Publishes only from pollingLoop.
    mutable std::mutex port_state_mutex_;
    std::unordered_map<int, int> port_physical_state_; // line -> physical 0/1
    std::atomic<bool> port_state_dirty_{false};

    // Async pulse worker threads (spawned by `pulse` command).
    // thread + done-flag：运行结束置 done=true，下一次 spawn 前统一 join 回收，避免句柄无限累积。
    mutable std::mutex pulse_threads_mutex_;
    std::vector<std::pair<std::thread, std::shared_ptr<std::atomic<bool>>>> pulse_threads_;
    void reapFinishedPulseThreads();
    void spawnPulseThread(std::function<void()> fn);

    // Serialize backend output writes across command thread / async pulse threads.
    mutable std::mutex output_write_mutex_;

    // 移位后输出队列：output line -> 待执行 FIFO。
    // 入队（commandLoop）与推进（pollingLoop 输入节拍）跨线程访问，需互斥。
    mutable std::mutex shift_queues_mutex_;
    std::unordered_map<int, std::deque<ShiftRequest>> shift_queues_;

    // 触发发送线程与单槽：检测线程确认成功后投递，REQ/REP 在发送线程执行。
    // 槽位被占用时新信号按"忙碌剔除"语义本地剔除（不排队、不丢失）。
    std::thread trigger_sender_thread_;
    std::mutex trigger_slot_mutex_;
    std::condition_variable trigger_slot_cv_;
    bool trigger_slot_available_ = true; // true=可投递；false=发送线程忙
    std::optional<PendingTrigger> pending_trigger_;

    // 完成信号（role="done"）独立通道：独立 REQ socket + 独立单槽发送线程。
    // 与 trigger 完全隔离：不参与 trigger 忙碌剔除；槽忙仅可能是上一 done REQ 在飞
    // （产品节拍 ≫ ack RTT，物理上不会溢出），丢弃记 warn，由主控看门狗兜底。
    std::unique_ptr<zmq::socket_t> done_req_socket_;
    std::thread done_sender_thread_;
    std::mutex done_slot_mutex_;
    std::condition_variable done_slot_cv_;
    bool done_slot_available_ = true;
    std::optional<PendingTrigger> pending_done_;
};

} // namespace GPIOService

#endif
