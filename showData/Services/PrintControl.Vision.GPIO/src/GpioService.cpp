#include "GpioService.h"
#include "DbConfigSync.h"
#include "LibgpiodBackend.h"
#include "Logger.h"

#include <algorithm>
#include <chrono>
#include <cctype>
#include <filesystem>
#include <iostream>
#include <nlohmann/json.hpp>
#include <set>
#include <thread>

namespace GPIOService {

namespace {
constexpr const char* kLogComponent = "GpioService";

// 确认窗口（两次采样不一致）的最大重试次数：重新防抖后再确认，防抖动/瞬时翻转导致信号被误丢。
constexpr int kMaxConfirmRetries = 3;
// 触发 REQ 失败（超时/错误）时，信号仍 Active 情况下的最大发送重试次数与间隔。
constexpr int kMaxSendRetries = 8;
constexpr int kSendRetryIntervalMs = 50;
// done（完成信号）通道发送重试上限：完成信号为短脉冲，重试窗口内未送达即交由主控看门狗兜底。
constexpr int kMaxDoneSendRetries = 3;

std::string truncateForLog(const std::string& s, size_t max_len = 512) {
    if (s.size() <= max_len) return s;
    return s.substr(0, max_len) + "...(truncated)";
}

std::string trimWhitespace(const std::string& s) {
    size_t a = 0;
    while (a < s.size() && std::isspace(static_cast<unsigned char>(s[a]))) ++a;
    if (a == s.size()) return "";
    size_t b = s.size() - 1;
    while (b > a && std::isspace(static_cast<unsigned char>(s[b]))) --b;
    return s.substr(a, b - a + 1);
}

std::string toUpperAscii(std::string s) {
    for (auto& c : s) {
        c = static_cast<char>(std::toupper(static_cast<unsigned char>(c)));
    }
    return s;
}

bool iequalsAscii(const std::string& a, const std::string& b) {
    if (a.size() != b.size()) return false;
    for (size_t i = 0; i < a.size(); ++i) {
        const unsigned char ca = static_cast<unsigned char>(a[i]);
        const unsigned char cb = static_cast<unsigned char>(b[i]);
        if (std::tolower(ca) != std::tolower(cb)) return false;
    }
    return true;
}

/// 硬件判别机器类型（芯片组）：
/// - 旧机器：仅 gpio_it87（SuperIO，64 lines），无 INT344B（PCH GPIO）；
/// - 新机器：存在 INT344B（152 lines）。
/// 判别依据：/sys/bus/platform/devices/INT344B:00（pinctrl 驱动 probe 成功后才出现）。
/// 返回 "new" / "legacy" / ""（无法判别）。硬件优先：检测到 INT344B 即判新机器；
/// DB 为 legacy 且无 INT344B → 旧机器；DB 为 new 但 INT344B 延迟枚举（启动时序）→ 等待后确认。
std::string detectChipsetFromHardware(const std::string& db_chipset) {
    const auto has_int344b = [] {
        return std::filesystem::exists("/sys/bus/platform/devices/INT344B:00");
    };
    if (has_int344b()) {
        return "new";
    }
    if (db_chipset == "legacy") {
        return "legacy";  // 旧机器：无 INT344B，DB 亦为 legacy，直接认定
    }
    // DB 为 new 但未检测到 INT344B：可能是新机器启动时序（INT344B 延迟枚举），
    // 等待最多 10 秒确认，避免误判为旧机器。
    for (int i = 0; i < 10; ++i) {
        std::this_thread::sleep_for(std::chrono::seconds(1));
        if (has_int344b()) {
            return "new";
        }
    }
    return "";  // 无法判别，交由调用方回退 DB 并告警
}
} // namespace

GpioServiceManager::GpioServiceManager() = default;
GpioServiceManager::~GpioServiceManager() {
    stop();
}

bool GpioServiceManager::initialize(const std::string& config_path, const std::string& runtime_config_json_path) {
    std::lock_guard<std::mutex> lock(lifecycle_mutex_);
    config_path_ = config_path;
    runtime_config_json_path_ = runtime_config_json_path.empty() ? config_path : runtime_config_json_path;

    LOG_INFO(kLogComponent, "Initialize with config: " + config_path_);
    // 确保芯片组预设已加载（DB 同步的运行时配置不含 presets 段；
    // 单例在进程生命周期内保留，重启路径此处兜底）。
    ConfigManager::instance().loadPresetsFromFile("config/gpio_service.json");
    if (!ConfigManager::instance().loadFromFile(config_path_)) {
        LOG_ERROR(kLogComponent, "Config load failed: " + config_path_);
        return false;
    }
    config_ = ConfigManager::instance().config();

    if (trimWhitespace(config_.database_path).empty()) {
        LOG_INFO(kLogComponent, "[DB] database_path empty, skip DB sync and use local config");
    } else {
        if (!syncDatabaseIntoRuntimeConfigOrLog()) return false;
        reloadConfig();
    }

    // ===== 硬件判别（唯一来源）：自动确定芯片组与 line 映射 =====
    // 旧机器无 INT344B（仅 it87 64 lines）；新机器有 INT344B（152 lines）。
    // 判别失败（两者都未检测到）→ 拒绝启动，避免以错误映射运行导致信号遗漏/误控。
    const std::string hw_chipset = detectChipsetFromHardware(config_.chipset);
    if (hw_chipset.empty()) {
        LOG_ERROR(kLogComponent, "硬件判别失败：未检测到 INT344B / it87 GPIO 控制器，"
                                 "无法确定芯片组，拒绝启动。");
        return false;
    }
    if (!ConfigManager::instance().applyHardwareChipset(hw_chipset)) {
        LOG_ERROR(kLogComponent, "按硬件判别应用芯片组失败: " + hw_chipset);
        return false;
    }
    config_ = ConfigManager::instance().config();
    LOG_INFO(kLogComponent, "Hardware chipset=" + config_.chipset +
                                ", input_mode=" + config_.input_mode +
                                ", input_lines=" + std::to_string(config_.inputs.size()) +
                                ", output_lines=" + std::to_string(config_.outputs.size()));

    backend_ = std::make_unique<LibgpiodBackend>(config_);
    LOG_INFO(kLogComponent, "Config loaded. chipset=" + config_.chipset +
                                ", input_mode=" + config_.input_mode +
                                ", gpio_chip=" + std::to_string(config_.gpio_chip) +
                                ", inputs=" + std::to_string(config_.inputs.size()) +
                                ", outputs=" + std::to_string(config_.outputs.size()) +
                                ", mock_mode=" + std::string(config_.runtime.mock_mode ? "true" : "false"));
    return backend_->initialize();
}

bool GpioServiceManager::start() {
    std::lock_guard<std::mutex> lock(lifecycle_mutex_);
    if (running_.load()) return true;

    try {
        context_ = std::make_unique<zmq::context_t>(1);

        // Requirement: 输入触发必须走 REQ/REP，上游需要提供 gpio/input/trigger 的 REP。
        if (config_.inputs.empty()) {
            std::cerr << "GPIO service: inputs is empty, nothing to trigger." << std::endl;
            LOG_ERROR(kLogComponent, "Start failed: inputs is empty");
            return false;
        }

        // 事件模式（新芯片组）：后端必须支持中断式边沿事件（mock 模式不支持）。
        if (config_.input_mode == "edge_event" && backend_ && !backend_->supportsEvents()) {
            std::cerr << "GPIO service: input_mode=edge_event but backend does not support "
                      << "edge events (mock_mode?)." << std::endl;
            LOG_ERROR(kLogComponent, "Start failed: edge_event requires event-capable backend");
            return false;
        }

        if (config_.zmq.trigger_request_endpoint.empty()) {
            std::cerr << "GPIO service: trigger_request_endpoint is empty, "
                      << "but requirement says trigger must go through REQ/REP." << std::endl;
            LOG_ERROR(kLogComponent, "Start failed: trigger_request_endpoint is empty (REQ/REP required)");
            return false;
        }

        if (!config_.zmq.trigger_request_endpoint.empty()) {
            const int ack_ms = std::max(10, config_.zmq.trigger_ack_timeout_ms);
            trigger_req_socket_ = std::make_unique<zmq::socket_t>(*context_, zmq::socket_type::req);
            trigger_req_socket_->set(zmq::sockopt::rcvtimeo, ack_ms);
            trigger_req_socket_->set(zmq::sockopt::sndtimeo, ack_ms);
            trigger_req_socket_->connect(config_.zmq.trigger_request_endpoint);
        }

        // 完成信号独立通道（role="done" 输入专用）：与 trigger 单槽隔离，
        // 不参与 trigger 忙碌剔除/本地剔除语义。done 通道未配置仅告警，不阻断启动
        // （主控看门狗超时会回退固定延时兜底，不会卡死）。
        if (hasDoneRoleInput()) {
            if (config_.zmq.done_request_endpoint.empty()) {
                LOG_WARNING(kLogComponent,
                            "存在 role=done 输入口但 zmq.done_request_endpoint 为空，done 通道未启用"
                            "（由主控看门狗超时兜底）");
            } else {
                const int done_ack_ms = std::max(10, config_.zmq.trigger_ack_timeout_ms);
                done_req_socket_ = std::make_unique<zmq::socket_t>(*context_, zmq::socket_type::req);
                done_req_socket_->set(zmq::sockopt::rcvtimeo, done_ack_ms);
                done_req_socket_->set(zmq::sockopt::sndtimeo, done_ack_ms);
                done_req_socket_->connect(config_.zmq.done_request_endpoint);
                LOG_INFO(kLogComponent, "Done channel enabled. endpoint=" +
                                           config_.zmq.done_request_endpoint);
            }
        }

        output_rep_socket_ = std::make_unique<zmq::socket_t>(*context_, zmq::socket_type::rep);
        output_rep_socket_->set(zmq::sockopt::rcvtimeo, 200);
        output_rep_socket_->bind(config_.zmq.output_command_bind_endpoint);

        if (!trimWhitespace(config_.zmq.control_subscriber_endpoint).empty()) {
            control_sub_socket_ = std::make_unique<zmq::socket_t>(*context_, zmq::socket_type::sub);
            control_sub_socket_->set(zmq::sockopt::rcvtimeo, 200);
            control_sub_socket_->connect(config_.zmq.control_subscriber_endpoint);
            const std::string prefix = config_.zmq.topic_server_control;
            if (!prefix.empty()) {
                control_sub_socket_->set(zmq::sockopt::subscribe, prefix);
            }
            LOG_INFO(kLogComponent,
                     "Subscribed service control: endpoint=" + config_.zmq.control_subscriber_endpoint +
                         " prefix=" + (prefix.empty() ? std::string("(all)") : prefix));
        }

        if (!config_.zmq.input_event_publish_bind_endpoint.empty()) {
            input_event_pub_socket_ = std::make_unique<zmq::socket_t>(*context_, zmq::socket_type::pub);
            input_event_pub_socket_->bind(config_.zmq.input_event_publish_bind_endpoint);
        }

        if (!config_.zmq.port_state_publish_bind_endpoint.empty()) {
            port_state_pub_socket_ = std::make_unique<zmq::socket_t>(*context_, zmq::socket_type::pub);
            port_state_pub_socket_->bind(config_.zmq.port_state_publish_bind_endpoint);
        }

        if (!trimWhitespace(config_.zmq.control_rep_bind_endpoint).empty()) {
            control_rep_socket_ = std::make_unique<zmq::socket_t>(*context_, zmq::socket_type::rep);
            control_rep_socket_->set(zmq::sockopt::rcvtimeo, 200);
            control_rep_socket_->bind(config_.zmq.control_rep_bind_endpoint);
        }
    } catch (const std::exception& ex) {
        std::cerr << "启动 ZMQ 套接字失败: " << ex.what() << std::endl;
        LOG_ERROR(kLogComponent, std::string("Start failed: zmq init exception: ") + ex.what());
        return false;
    }

    running_.store(true);

    // 重启时清空引脚运行时状态，确保 handleInputLevel 能重新进入初始化分支。
    // 不清空会导致旧状态残留（triggered_in_current_active=true），重启后永久阻止触发。
    pin_states_.clear();
    // 移位队列为内存态，重启后无积压请求。
    clearShiftQueues();
    // 重启时复位 trigger/done 发送槽：上一生命周期若在发送中断退出可能残留槽占用，
    // 不复位会导致重启后新事件投递被永久拒绝。
    {
        std::lock_guard<std::mutex> lk(trigger_slot_mutex_);
        trigger_slot_available_ = true;
        pending_trigger_.reset();
    }
    {
        std::lock_guard<std::mutex> lk(done_slot_mutex_);
        done_slot_available_ = true;
        pending_done_.reset();
    }

    std::cout << "GPIO 服务已启动，芯片组=" << config_.chipset
              << "，输入方式=" << config_.input_mode
              << "，输出控制端点=" << config_.zmq.output_command_bind_endpoint;
    if (trigger_req_socket_) {
        std::cout << "，输入触发REQ端点=" << config_.zmq.trigger_request_endpoint;
    } else {
        std::cout << "，输入触发REQ端点未启用";
    }
    if (input_event_pub_socket_) {
        std::cout << "，输入触发PUB端点=" << config_.zmq.input_event_publish_bind_endpoint;
    }
    if (port_state_pub_socket_) {
        std::cout << "，端口状态PUB端点=" << config_.zmq.port_state_publish_bind_endpoint;
    }
    std::cout << std::endl;

    LOG_INFO(kLogComponent,
             "Service started. chipset=" + config_.chipset +
                 ", input_mode=" + config_.input_mode +
                 ", event_debounce_ms=" + std::to_string(config_.event_debounce_ms) +
                 ", output_rep=" + config_.zmq.output_command_bind_endpoint +
                 ", trigger_req=" + (trigger_req_socket_ ? config_.zmq.trigger_request_endpoint : std::string("<disabled>")) +
                 ", control_sub=" + (control_sub_socket_ ? config_.zmq.control_subscriber_endpoint : std::string("<disabled>")) +
                 ", input_event_pub=" + (input_event_pub_socket_ ? config_.zmq.input_event_publish_bind_endpoint : std::string("<disabled>")) +
                 ", port_state_pub=" + (port_state_pub_socket_ ? config_.zmq.port_state_publish_bind_endpoint : std::string("<disabled>")) +
                 ", trigger_ack_timeout_ms=" + std::to_string(config_.zmq.trigger_ack_timeout_ms) +
                 ", busy_output_lines=" + std::to_string(config_.trigger.busy_response.output_lines.size()) +
                 ", debounce_ms=" + std::to_string(config_.polling.debounce_ms) +
                 ", polling_interval_ms=" + std::to_string(config_.polling.polling_interval_ms));

    // 初始化端口状态缓存；第一次触发轮询时会把状态 PUB 出去。
    initPortStateCache();
    port_state_dirty_.store(true);

    if (control_rep_socket_) {
        control_rep_thread_ = std::thread(&GpioServiceManager::controlRepLoop, this);
    }

    // 触发发送线程：REQ/REP 在独立线程执行，检测/轮询线程不被 100ms 级等待阻塞。
    if (!trigger_sender_thread_.joinable()) {
        trigger_sender_thread_ = std::thread(&GpioServiceManager::triggerSenderLoop, this);
        LOG_INFO(kLogComponent, "Trigger sender thread started.");
    }

    // 完成信号发送线程：独立于 trigger 单槽（REQ/REP 不阻塞检测线程，不排队）。
    if (done_req_socket_ && !done_sender_thread_.joinable()) {
        done_sender_thread_ = std::thread(&GpioServiceManager::doneSenderLoop, this);
        LOG_INFO(kLogComponent, "Done sender thread started.");
    }

    return true;
}

void GpioServiceManager::waitForShutdown() {
    while (!shutdown_requested_.load()) {
        while (running_.load()) {
            // 输入监测方式：edge_event（新芯片组，中断式）或 polling（旧芯片组，轮询）。
            if (config_.input_mode == "edge_event") {
                std::thread event_thread([this] { eventLoop(); });
                std::thread command_thread([this] { commandLoop(); });

                event_thread.join();
                command_thread.join();
            } else {
                std::thread polling_thread([this] { pollingLoop(); });
                std::thread command_thread([this] { commandLoop(); });

                polling_thread.join();
                command_thread.join();
            }
        }
        if (shutdown_requested_.load()) break;
        if (!running_.load()) {
            int spins = 0;
            while (!running_.load() && !shutdown_requested_.load() && spins < 600) {
                std::this_thread::sleep_for(std::chrono::milliseconds(10));
                ++spins;
            }
        }
    }
}

void GpioServiceManager::stop() {
    std::lock_guard<std::mutex> lock(lifecycle_mutex_);
    shutdown_requested_.store(true);
    if (running_.exchange(false)) LOG_INFO(kLogComponent, "Stopping service");

    // 停止触发发送线程：唤醒后其退出；若正在 REQ recv（最长 ack 超时）则等待其返回。
    // 必须在关闭 trigger_req_socket_ 之前 join，避免发送线程访问已销毁的 socket。
    if (trigger_sender_thread_.joinable()) {
        trigger_slot_cv_.notify_all();
        trigger_sender_thread_.join();
    }

    // 停止完成信号发送线程（同 trigger：先 join 再关 socket）。
    if (done_sender_thread_.joinable()) {
        done_slot_cv_.notify_all();
        done_sender_thread_.join();
    }

    // Wait async pulse workers to finish before releasing resources.
    std::vector<std::thread> pulse_threads_to_join;
    {
        std::lock_guard<std::mutex> lk(pulse_threads_mutex_);
        pulse_threads_to_join.reserve(pulse_threads_.size());
        for (auto& entry : pulse_threads_) {
            pulse_threads_to_join.push_back(std::move(entry.first));
        }
        pulse_threads_.clear();
    }
    for (auto& t : pulse_threads_to_join) {
        if (t.joinable()) {
            t.join();
        }
    }

    if (output_rep_socket_) {
        output_rep_socket_->close();
        output_rep_socket_.reset();
    }
    if (control_sub_socket_) {
        control_sub_socket_->close();
        control_sub_socket_.reset();
    }
    if (control_rep_socket_) {
        control_rep_socket_->close();
        control_rep_socket_.reset();
    }
    if (input_event_pub_socket_) {
        input_event_pub_socket_->close();
        input_event_pub_socket_.reset();
    }
    if (port_state_pub_socket_) {
        port_state_pub_socket_->close();
        port_state_pub_socket_.reset();
    }
    if (trigger_req_socket_) {
        trigger_req_socket_->close();
        trigger_req_socket_.reset();
    }
    if (done_req_socket_) {
        done_req_socket_->close();
        done_req_socket_.reset();
    }
    context_.reset();
    if (control_rep_thread_.joinable()) {
        control_rep_thread_.join();
    }
    LOG_INFO(kLogComponent, "Service stopped");
}

void GpioServiceManager::initPortStateCache() {
    std::unordered_map<int, int> next;
    next.reserve(config_.inputs.size() + config_.outputs.size());

    // 输入：轮询读取当前物理电平
    for (const auto& pin : config_.inputs) {
        auto v = backend_->readInput(pin.line);
        if (v.has_value()) {
            next[pin.line] = v.value();
        } else {
            // 读取失败则不写入缓存；发布时会缺省该 line。
            LOG_WARNING(kLogComponent, "Init cache: read input failed. line=" + std::to_string(pin.line) +
                                          ", name=" + pin.name);
        }
    }

    // 输出：初始化后通常已有默认电平；也尝试读取一次
    for (const auto& pin : config_.outputs) {
        auto v = backend_->readInput(pin.line);
        if (v.has_value()) {
            next[pin.line] = v.value();
        } else {
            // 输出若读取失败，仍保持缺省即可
            LOG_WARNING(kLogComponent, "Init cache: read output-as-input failed. line=" + std::to_string(pin.line) +
                                          ", name=" + pin.name);
        }
    }

    {
        std::lock_guard<std::mutex> lk(port_state_mutex_);
        port_physical_state_.clear();
        port_physical_state_.insert(next.begin(), next.end());
    }
}

bool GpioServiceManager::updatePortPhysicalState(int line, int physical_value) {
    std::lock_guard<std::mutex> lk(port_state_mutex_);
    const auto it = port_physical_state_.find(line);
    if (it != port_physical_state_.end() && it->second == physical_value) {
        return false;
    }
    port_physical_state_[line] = physical_value;
    port_state_dirty_.store(true);
    return true;
}

std::string GpioServiceManager::buildPortStatePayload(long long now_ms) const {
    std::unordered_map<int, int> snapshot;
    {
        std::lock_guard<std::mutex> lk(port_state_mutex_);
        snapshot = port_physical_state_;
    }

    nlohmann::json state;
    state["topic"] = "gpio/ports/state";
    state["timestamp"] = now_ms;

    state["inputs"] = nlohmann::json::array();
    for (const auto& pin : config_.inputs) {
        nlohmann::json item;
        item["line"] = pin.line;
        item["name"] = pin.name;
        const auto it = snapshot.find(pin.line);
        if (it != snapshot.end()) {
            item["value"] = it->second; // physical 0/1
            item["available"] = true;
        } else {
            item["value"] = nullptr;
            item["available"] = false;
        }
        state["inputs"].push_back(item);
    }

    state["outputs"] = nlohmann::json::array();
    for (const auto& pin : config_.outputs) {
        nlohmann::json item;
        item["line"] = pin.line;
        item["name"] = pin.name;
        item["active_high"] = pin.active_high;

        const auto it = snapshot.find(pin.line);
        if (it != snapshot.end()) {
            const int physical = it->second;
            item["value_physical"] = physical;
            // logic_on: 对外逻辑“开”的含义（由 active_high 决定）
            item["value_logic"] = pin.active_high ? (physical == 1) : (physical == 0);
            item["available"] = true;
        } else {
            item["value_physical"] = nullptr;
            item["value_logic"] = nullptr;
            item["available"] = false;
        }
        state["outputs"].push_back(item);
    }

    return state.dump();
}

std::string GpioServiceManager::buildLivePortStatePayload(long long now_ms) {
    std::unordered_map<int, int> next_snapshot;
    next_snapshot.reserve(config_.inputs.size() + config_.outputs.size());

    nlohmann::json state;
    state["topic"] = "gpio/ports/state";
    state["timestamp"] = now_ms;
    state["inputs"] = nlohmann::json::array();
    state["outputs"] = nlohmann::json::array();

    for (const auto& pin : config_.inputs) {
        nlohmann::json item;
        item["line"] = pin.line;
        item["name"] = pin.name;

        const auto value = backend_->readInput(pin.line);
        if (value.has_value()) {
            item["value"] = value.value();
            item["available"] = true;
            next_snapshot[pin.line] = value.value();
        } else {
            item["value"] = nullptr;
            item["available"] = false;
            LOG_WARNING(kLogComponent, "read_all_ports_state input read failed. line=" +
                                          std::to_string(pin.line) + ", name=" + pin.name);
        }

        state["inputs"].push_back(item);
    }

    for (const auto& pin : config_.outputs) {
        nlohmann::json item;
        item["line"] = pin.line;
        item["name"] = pin.name;
        item["active_high"] = pin.active_high;

        const auto value = backend_->readInput(pin.line);
        if (value.has_value()) {
            const int physical = value.value();
            item["value_physical"] = physical;
            item["value_logic"] = pin.active_high ? (physical == 1) : (physical == 0);
            item["available"] = true;
            next_snapshot[pin.line] = physical;
        } else {
            item["value_physical"] = nullptr;
            item["value_logic"] = nullptr;
            item["available"] = false;
            LOG_WARNING(kLogComponent, "read_all_ports_state output read failed. line=" +
                                          std::to_string(pin.line) + ", name=" + pin.name);
        }

        state["outputs"].push_back(item);
    }

    {
        std::lock_guard<std::mutex> lk(port_state_mutex_);
        port_physical_state_ = std::move(next_snapshot);
    }
    port_state_dirty_.store(true);

    return state.dump();
}

void GpioServiceManager::publishPortStateIfDirty(long long now_ms) {
    if (!port_state_pub_socket_) return;
    if (!port_state_dirty_.load()) return;

    const std::string payload = buildPortStatePayload(now_ms);
    port_state_pub_socket_->send(zmq::buffer(payload), zmq::send_flags::none);

    port_state_dirty_.store(false);

    // Port state changes can be frequent; keep this at Trace level.
    LOG_TRACE(kLogComponent, "Published gpio/ports/state. bytes=" + std::to_string(payload.size()) +
                                 ", timestamp=" + std::to_string(now_ms));
}

long long GpioServiceManager::nowMs() const {
    return std::chrono::duration_cast<std::chrono::milliseconds>(
               std::chrono::system_clock::now().time_since_epoch())
        .count();
}

void GpioServiceManager::pollingLoop() {
    long long last_periodic_publish_ms = 0;
    while (running_.load()) {
        const int sleep_ms = std::max(1, config_.polling.polling_interval_ms);
        const int publish_interval_ms = config_.polling.state_publish_interval_ms;
        const auto ts = nowMs();
        for (const auto& pin : config_.inputs) {
            const auto value = backend_->readInput(pin.line);
            if (!value.has_value()) {
                LOG_WARNING(kLogComponent, "Polling read failed. line=" + std::to_string(pin.line) +
                                              ", name=" + pin.name);
                continue;
            }
            // 只要输入物理电平发生变化，就认为端口状态发生变化并等待发布。
            updatePortPhysicalState(pin.line, value.value());
            handleInputLevel(pin, value.value(), ts);
        }

        publishPortStateIfDirty(ts);

        if (publish_interval_ms > 0) {
            if (last_periodic_publish_ms == 0 ||
                (ts - last_periodic_publish_ms) >= publish_interval_ms) {
                if (port_state_pub_socket_) {
                    const std::string payload = buildPortStatePayload(ts);
                    port_state_pub_socket_->send(zmq::buffer(payload), zmq::send_flags::none);
                    last_periodic_publish_ms = ts;
                    LOG_TRACE(kLogComponent, "Periodic publish gpio/ports/state. interval_ms=" +
                                                 std::to_string(publish_interval_ms) +
                                                 ", bytes=" + std::to_string(payload.size()) +
                                                 ", timestamp=" + std::to_string(ts));
                }
            }
        }

        std::this_thread::sleep_for(std::chrono::milliseconds(sleep_ms));
    }
}

void GpioServiceManager::eventLoop() {
    // 事件模式（新芯片组）：libgpiod v1 边沿事件驱动，内核中断触发，零轮询开销。
    // 事件到达 → 更新端口状态缓存 → 复用 handleInputLevel 的确认/触发链路。

    // 启动初始化（与轮询模式对齐，防止信号遗漏）：
    // 事件模式只响应边沿，若信号在服务启动前已处于 Active（保持电平）则无新边沿，
    // 会导致"启动即存在"的触发信号被遗漏。这里启动时读取当前电平建立状态机，
    // 并在 debounce 窗口结束后再次检查——仍 Active 的信号按轮询模式同样逻辑触发一次。
    for (const auto& pin : config_.inputs) {
        const auto v0 = backend_ ? backend_->readInput(pin.line) : std::nullopt;
        if (v0.has_value()) {
            handleInputLevel(pin, v0.value(), nowMs());
        }
    }
    const int init_debounce_ms = std::max(1, config_.event_debounce_ms);
    std::this_thread::sleep_for(std::chrono::milliseconds(init_debounce_ms + 10));
    for (const auto& pin : config_.inputs) {
        const auto v1 = backend_ ? backend_->readInput(pin.line) : std::nullopt;
        if (v1.has_value()) {
            handleInputLevel(pin, v1.value(), nowMs());
        }
    }

    long long last_periodic_publish_ms = 0;
    long long last_sample_ms = 0;
    while (running_.load()) {
        InputEvent ev;
        // 短等待：给周期电平重读让位（双通道：事件快速响应 + 周期读推进防抖/确认）。
        if (backend_ && backend_->waitForInputEvent(ev, 5)) {
            const InputPinConfig* pin = findInputPin(ev.line);
            if (pin) {
                const int value = (ev.edge == 1) ? 1 : 0;
                const long long ts = (ev.ts_ms > 0) ? ev.ts_ms : nowMs();
                LOG_DEBUG(kLogComponent, "Input edge event. line=" + std::to_string(ev.line) +
                                             ", name=" + pin->name +
                                             ", edge=" + std::string(ev.edge == 1 ? "rising" : "falling"));
                updatePortPhysicalState(ev.line, value);
                handleInputLevel(*pin, value, ts);
            } else {
                LOG_WARNING(kLogComponent, "Input event on unconfigured line=" + std::to_string(ev.line));
            }
        }

        // 周期电平重读（轮询间隔）：推进防抖/确认状态机，兼容"保持型"信号；
        // 事件与周期读双通道，任一通道不丢边沿；检测线程本身不阻塞。
        const long long sample_now = nowMs();
        if (sample_now - last_sample_ms >= std::max(1, config_.polling.polling_interval_ms)) {
            last_sample_ms = sample_now;
            for (const auto& pin : config_.inputs) {
                const auto v = backend_->readInput(pin.line);
                if (v.has_value()) {
                    handleInputLevel(pin, v.value(), sample_now);
                }
            }
        }

        const long long ts = nowMs();
        publishPortStateIfDirty(ts);

        const int publish_interval_ms = config_.polling.state_publish_interval_ms;
        if (publish_interval_ms > 0) {
            if (last_periodic_publish_ms == 0 ||
                (ts - last_periodic_publish_ms) >= publish_interval_ms) {
                if (port_state_pub_socket_) {
                    const std::string payload = buildPortStatePayload(ts);
                    port_state_pub_socket_->send(zmq::buffer(payload), zmq::send_flags::none);
                    last_periodic_publish_ms = ts;
                    LOG_TRACE(kLogComponent, "Periodic publish gpio/ports/state. interval_ms=" +
                                                 std::to_string(publish_interval_ms) +
                                                 ", bytes=" + std::to_string(payload.size()) +
                                                 ", timestamp=" + std::to_string(ts));
                }
            }
        }
    }
}

const InputPinConfig* GpioServiceManager::findInputPin(int line) const {
    for (const auto& p : config_.inputs) {
        if (p.line == line) {
            return &p;
        }
    }
    return nullptr;
}

void GpioServiceManager::handleInputLevel(const InputPinConfig& pin, int value, long long now_ms) {
    auto& state = pin_states_[pin.line];
    const bool active = shouldTreatAsActive(pin, value);
    // 事件模式（新芯片组）：消抖用事件时间戳窗口 event_debounce_ms；
    // 轮询模式（旧芯片组）：沿用 polling.debounce_ms。
    const int debounce_ms = (config_.input_mode == "edge_event")
                                ? config_.event_debounce_ms
                                : config_.polling.debounce_ms;

    // ====== 阶段1：首次初始化 ======
    if (!state.initialized) {
        state.initialized = true;
        state.last_value = value;
        // 启动时若引脚已处于 Active 状态，记录边沿时间，debounce 期满后可正常触发。
        if (active) {
            state.edge_time_ms = now_ms;
            state.edge_active_value = value;
        }
        LOG_DEBUG(kLogComponent, "Input state init. line=" + std::to_string(pin.line) +
                                     ", name=" + pin.name + ", value=" + std::to_string(value) +
                                     ", already_active=" + std::string(active ? "true" : "false"));
        return;
    }

    // ====== 阶段2：信号恢复非 Active，重置状态，等待新边沿 ======
    if (!active) {
        state.edge_time_ms = -1;
        state.triggered_in_current_active = false;
        state.ng_pulsed_in_current_active = false;
        state.confirm_pending = false;
        state.confirm_retries = 0;
        state.last_value = value;
        return;
    }

    // ====== 阶段3：信号 Active ======
    // 均已触发，当前 Active 周期内不再响应
    if (state.triggered_in_current_active) {
        state.last_value = value;
        return;
    }

    // 检测边沿：last_value 非 Active → current 为 Active
    const bool last_was_active = shouldTreatAsActive(pin, state.last_value);
    if (!last_was_active && active) {
        // 下降/上升沿发生
        state.edge_time_ms = now_ms;
        state.edge_active_value = value;
        state.confirm_pending = false;
        state.confirm_retries = 0;
        LOG_DEBUG(kLogComponent, "Edge detected. line=" + std::to_string(pin.line) +
                                     ", name=" + pin.name + ", value=" + std::to_string(value) +
                                     ", edge_type=" + std::string(value == 0 ? "falling" : "rising"));
    }

    // 静默等待：边沿已记录但 debounce 未到期，不检查电平
    if (state.edge_time_ms < 0) {
        state.last_value = value;
        return;
    }

    const auto elapsed_ms = now_ms - state.edge_time_ms;
    if (elapsed_ms < debounce_ms) {
        state.last_value = value;
        return;
    }

    // ====== 阶段4：确认窗口（非阻塞两次采样；检测线程不阻塞，保证不遗漏后续信号）======
    // 防抖通过后的第一次采样记录为 confirm_first_value，下一次采样再次读取：
    // 两次一致且等于边沿目标电平才确认触发；不一致则有限重试（重新防抖）后丢弃。
    if (!state.confirm_pending) {
        state.confirm_pending = true;
        state.confirm_first_value = value;
        LOG_DEBUG(kLogComponent, "Input edge debounced, confirm sample#1. line=" + std::to_string(pin.line) +
                                     ", name=" + pin.name + ", value=" + std::to_string(value) +
                                     ", elapsed_ms=" + std::to_string(elapsed_ms));
        state.last_value = value;
        return;
    }

    // 第二次采样：确认
    state.confirm_pending = false;
    if (value == state.confirm_first_value && value == state.edge_active_value) {
        // ====== 阶段5：确认成功 → 触发 ======
        LOG_INFO(kLogComponent, "Edge confirmed, triggering. line=" + std::to_string(pin.line) +
                                    ", name=" + pin.name + ", value=" + std::to_string(value));
        state.edge_time_ms = -1;
        state.confirm_retries = 0;
        // 本次信号已响应：按角色分流投递（trigger→发送线程，done→done 通道，none→不上报）。
        state.triggered_in_current_active = true;

        // 移位后输出：role=done 不参与移位推进（完成信号在下游，非"产品经过检测点"节拍源）；
        // trigger/none 仍以确认的产品节拍推进启用移位的输出口队列（节拍与物理产品流同步）。
        if (!isDoneRole(pin)) {
            advanceShiftQueuesForLine(pin.line);
        }

        const int delay_ms = std::max(0, pin.event_delay_ms);
        if (delay_ms > 0) {
            LOG_DEBUG(kLogComponent, "Input trigger delay before emit. delay_ms=" + std::to_string(delay_ms) +
                                         ", line=" + std::to_string(pin.line) + ", name=" + pin.name);
            std::this_thread::sleep_for(std::chrono::milliseconds(delay_ms));
        }
        const long long emit_ts_ms = nowMs();

        dispatchConfirmedInput(pin, value, emit_ts_ms);

        state.last_value = value;
        return;
    }

    // 确认失败（两次采样不一致）：有限重试（重新防抖），避免抖动/瞬时翻转导致信号被丢弃；
    // 重试耗尽仍不一致则丢弃（脉宽 >= 防抖+采样间隔的信号不会走到这里）。
    if (state.confirm_retries < kMaxConfirmRetries) {
        ++state.confirm_retries;
        state.edge_time_ms = now_ms;
        state.last_value = value;
        LOG_WARNING(kLogComponent, "Edge confirm retry. line=" + std::to_string(pin.line) +
                                       ", name=" + pin.name +
                                       ", expected=" + std::to_string(state.edge_active_value) +
                                       ", got=" + std::to_string(value) +
                                       ", retry=" + std::to_string(state.confirm_retries));
        return;
    }
    state.edge_time_ms = -1;
    state.confirm_retries = 0;
    state.last_value = value;
    LOG_WARNING(kLogComponent, "Edge confirm failed (retries exhausted), signal dropped. line=" +
                                   std::to_string(pin.line) + ", name=" + pin.name +
                                   ", expected=" + std::to_string(state.edge_active_value) +
                                   ", got=" + std::to_string(value));
}

bool GpioServiceManager::shouldTreatAsActive(const InputPinConfig& pin, int value) const {
    if (value == 1 && pin.trigger_on_rising) return true;
    if (value == 0 && pin.trigger_on_falling) return true;
    return false;
}

std::string GpioServiceManager::sendTriggerRequestAndWaitReply(
    const InputPinConfig& pin,
    int value,
    long long ts_ms,
    const std::string& topic) {
    if (!trigger_req_socket_) {
        return R"({"status":"error","message":"trigger_request_endpoint not configured"})";
    }

    const std::string request_id =
        "gpio-" + std::to_string(ts_ms) + "-" + std::to_string(pin.line);
    nlohmann::json req = {
        {"topic", topic},
        {"request_id", request_id},
        {"pin_line", pin.line},
        {"pin_name", pin.name},
        {"value", value},
        {"timestamp", ts_ms}
    };

    try {
        const std::string req_str = req.dump();
        LOG_DEBUG(kLogComponent, "Sending trigger REQ. endpoint=" + config_.zmq.trigger_request_endpoint +
                                     ", payload=" + truncateForLog(req_str));
        trigger_req_socket_->send(zmq::buffer(req_str), zmq::send_flags::none);
        zmq::message_t reply;
        if (trigger_req_socket_->recv(reply, zmq::recv_flags::none)) {
            const std::string reply_str(static_cast<char*>(reply.data()), reply.size());
            LOG_DEBUG(kLogComponent, "Received trigger REP. bytes=" + std::to_string(reply_str.size()));
            return reply_str;
        }
        // ZMQ REQ socket 超时后状态损坏（send→recv 状态机断裂），必须重建才能恢复。
        LOG_WARNING(kLogComponent, "Trigger REQ timeout. line=" + std::to_string(pin.line) +
                                       ", name=" + pin.name);
        rebuildTriggerReqSocket("timeout");
        return R"({"status":"error","message":"触发请求超时"})";
    } catch (const std::exception& ex) {
        LOG_ERROR(kLogComponent, std::string("Trigger REQ exception: ") + ex.what());
        rebuildTriggerReqSocket(std::string("exception: ") + ex.what());
        nlohmann::json resp = {
            {"status", "error"},
            {"message", std::string("触发请求异常: ") + ex.what()}
        };
        return resp.dump();
    }
}

void GpioServiceManager::rebuildTriggerReqSocket(const std::string& reason) {
    try {
        if (!context_) {
            LOG_ERROR(kLogComponent, "Rebuild trigger REQ socket failed: context is null, reason=" + reason);
            return;
        }
        if (trigger_req_socket_) {
            trigger_req_socket_->close();
            trigger_req_socket_.reset();
        }
        const int ack_ms = std::max(10, config_.zmq.trigger_ack_timeout_ms);
        trigger_req_socket_ = std::make_unique<zmq::socket_t>(*context_, zmq::socket_type::req);
        trigger_req_socket_->set(zmq::sockopt::rcvtimeo, ack_ms);
        trigger_req_socket_->set(zmq::sockopt::sndtimeo, ack_ms);
        trigger_req_socket_->connect(config_.zmq.trigger_request_endpoint);
        LOG_WARNING(kLogComponent, "Trigger REQ socket rebuilt, reason=" + reason
                                       + ", endpoint=" + config_.zmq.trigger_request_endpoint);
    } catch (const std::exception& ex) {
        LOG_ERROR(kLogComponent, std::string("Rebuild trigger REQ socket exception: ") + ex.what()
                                     + ", reason=" + reason);
    }
}

const OutputPinConfig* GpioServiceManager::findOutputPinConfig(int line) const {
    for (const auto& p : config_.outputs) {
        if (p.line == line) {
            return &p;
        }
    }
    return nullptr;
}

const OutputPinConfig* GpioServiceManager::findOutputPinConfigByName(const std::string& name) const {
    for (const auto& p : config_.outputs) {
        if (p.name == name) {
            return &p;
        }
    }
    return nullptr;
}

const OutputPinConfig* GpioServiceManager::resolveSignalOutput(const std::string& signal) const {
    for (const auto& s : config_.signals) {
        if (s.name == signal) {
            return findOutputPinConfigByName(s.output);
        }
    }
    return nullptr;
}

void GpioServiceManager::reapFinishedPulseThreads() {
    // 回收已完成的脉冲线程：join 后从容器移除，避免 joinable 句柄无限累积。
    for (auto it = pulse_threads_.begin(); it != pulse_threads_.end();) {
        if (it->second->load()) {
            if (it->first.joinable()) {
                it->first.join();
            }
            it = pulse_threads_.erase(it);
        } else {
            ++it;
        }
    }
}

void GpioServiceManager::spawnPulseThread(std::function<void()> fn) {
    std::lock_guard<std::mutex> lk(pulse_threads_mutex_);
    reapFinishedPulseThreads();
    auto done = std::make_shared<std::atomic<bool>>(false);
    pulse_threads_.emplace_back(
        std::thread([fn = std::move(fn), done]() {
            // 所有退出路径（含提前 return / 异常）都置 done=true，便于回收。
            struct DoneGuard {
                std::shared_ptr<std::atomic<bool>> d;
                ~DoneGuard() { d->store(true); }
            } guard{done};
            fn();
        }),
        std::move(done));
}

void GpioServiceManager::pulseOutputLine(const OutputPinConfig& pin_cfg, bool on, int override_delay_ms) {
    const int line = pin_cfg.line;
    const int hold_ms = std::max(1, pin_cfg.hold_ms);
    const int physical_on = pin_cfg.active_high ? (on ? 1 : 0) : (on ? 0 : 1);
    const int physical_off = pin_cfg.active_high ? 0 : 1;
    const int delay_ms = (override_delay_ms >= 0)
                         ? std::max(0, override_delay_ms)
                         : std::max(0, pin_cfg.command_delay_ms);
    const std::string pin_name = pin_cfg.name;
    spawnPulseThread([this, line, on, hold_ms, physical_on, physical_off, delay_ms, pin_name] {
        if (delay_ms > 0) {
            std::this_thread::sleep_for(std::chrono::milliseconds(delay_ms));
        }
        bool ok_start = false;
        {
            std::lock_guard<std::mutex> write_lk(output_write_mutex_);
            ok_start = backend_->writeOutput(line, on);
        }
        if (!ok_start) {
            LOG_ERROR(kLogComponent, "Output pulse start failed. line=" + std::to_string(line) +
                                         ", name=" + pin_name);
            return;
        }
        updatePortPhysicalState(line, physical_on);
        std::this_thread::sleep_for(std::chrono::milliseconds(hold_ms));
        bool ok_end = false;
        {
            std::lock_guard<std::mutex> write_lk(output_write_mutex_);
            ok_end = backend_->writeOutput(line, false);
        }
        if (!ok_end) {
            LOG_ERROR(kLogComponent, "Output pulse end failed. line=" + std::to_string(line) +
                                         ", name=" + pin_name);
            return;
        }
        updatePortPhysicalState(line, physical_off);
        LOG_INFO(kLogComponent, "Output pulse done. line=" + std::to_string(line) +
                                    ", name=" + pin_name +
                                    ", delay_ms=" + std::to_string(delay_ms) +
                                    ", hold_ms=" + std::to_string(hold_ms));
    });
}

bool GpioServiceManager::enqueueShiftRequest(const OutputPinConfig& pin_cfg, bool on, int deduct_ms) {
    // 队列上限：防止 Main 异常狂发导致内存无限增长。
    constexpr size_t kMaxShiftQueueSize = 200;
    {
        std::lock_guard<std::mutex> lk(shift_queues_mutex_);
        auto& q = shift_queues_[pin_cfg.line];
        if (q.size() >= kMaxShiftQueueSize) {
            LOG_WARNING(kLogComponent, "Shift queue full. line=" + std::to_string(pin_cfg.line) +
                                           ", name=" + pin_cfg.name +
                                           ", size=" + std::to_string(q.size()));
            return false;
        }
        // 所有请求都相对自身产品工位对齐：入队发生在自身触发之后，该次触发已计入，
        // 故统一从 shift_count - 1 起算（最小 1）。推进时每个在队请求各自递减，
        // 互不排队阻塞，连续请求也能各自对准自身工位。
        const int initial_remaining = std::max(1, pin_cfg.shift_count - 1);
        q.push_back(ShiftRequest{on, deduct_ms, initial_remaining});
        LOG_INFO(kLogComponent, "Shift request enqueued. line=" + std::to_string(pin_cfg.line) +
                                    ", name=" + pin_cfg.name +
                                    ", shift_count=" + std::to_string(pin_cfg.shift_count) +
                                    ", remaining=" + std::to_string(initial_remaining) +
                                    ", queue_size=" + std::to_string(q.size()));
    }
    return true;
}

void GpioServiceManager::advanceShiftQueuesForLine(int input_line) {
    struct ToFire {
        int line;
        bool on;
        int deduct_ms;
    };
    std::vector<ToFire> to_fire;
    {
        std::lock_guard<std::mutex> lk(shift_queues_mutex_);
        for (const auto& pin : config_.outputs) {
            if (pin.shift_count <= 0 || pin.shift_source_line != input_line) {
                continue;
            }
            auto it = shift_queues_.find(pin.line);
            if (it == shift_queues_.end() || it->second.empty()) {
                continue;
            }
            // 每个在队请求都相对自身工位独立倒数：本次触发对所有请求各减 1，
            // 归零的请求就地弹出执行（队首不再独占计数），先入先出次序保持不变。
            auto& q = it->second;
            for (auto req_it = q.begin(); req_it != q.end();) {
                --req_it->remaining;
                if (req_it->remaining > 0) {
                    LOG_INFO(kLogComponent, "Shift queue counted. input_line=" +
                                                std::to_string(input_line) +
                                                ", output_line=" + std::to_string(pin.line) +
                                                ", name=" + pin.name +
                                                ", remaining=" + std::to_string(req_it->remaining));
                    ++req_it;
                    continue;
                }
                to_fire.push_back(ToFire{pin.line, req_it->on, req_it->deduct_ms});
                LOG_INFO(kLogComponent, "Shift request fired. input_line=" +
                                            std::to_string(input_line) +
                                            ", output_line=" + std::to_string(pin.line) +
                                            ", name=" + pin.name);
                req_it = q.erase(req_it);
            }
            if (q.empty()) {
                shift_queues_.erase(it);
            }
        }
    }
    // 出锁后执行，避免持锁期间启动异步脉冲线程。
    for (const auto& tf : to_fire) {
        const OutputPinConfig* pin_cfg = findOutputPinConfig(tf.line);
        if (!pin_cfg) {
            continue;
        }
        const int delay_ms = std::max(0, pin_cfg->command_delay_ms - tf.deduct_ms);
        pulseOutputLine(*pin_cfg, tf.on, delay_ms);
    }
}

void GpioServiceManager::clearShiftQueues() {
    std::lock_guard<std::mutex> lk(shift_queues_mutex_);
    if (!shift_queues_.empty()) {
        LOG_INFO(kLogComponent, "Shift queues cleared. entries=" +
                                    std::to_string(shift_queues_.size()));
    }
    shift_queues_.clear();
}

void GpioServiceManager::executeBusyResponseOutputs() {
    for (const int line : config_.trigger.busy_response.output_lines) {
        const OutputPinConfig* pin_cfg = findOutputPinConfig(line);
        if (!pin_cfg) {
            LOG_ERROR(kLogComponent, "Busy response output line not configured: " + std::to_string(line));
            continue;
        }
        // 该信号口配置了移位：与主控 NG 同规则入队，等计数源推进到指定工位再剔除，
        // 保证本地兜底与主控 NG 落在同一剔除工位；未配置移位则保持立即直发。
        if (pin_cfg->shift_count > 0) {
            if (enqueueShiftRequest(*pin_cfg, true, 0)) {
                LOG_INFO(kLogComponent, "Busy reject enqueued to shift queue. line=" +
                                            std::to_string(pin_cfg->line) + ", name=" + pin_cfg->name +
                                            ", shift_count=" + std::to_string(pin_cfg->shift_count));
                continue;
            }
            // 队列满：退回直发，保证剔除动作不丢失（工位可能不准）。
            LOG_WARNING(kLogComponent, "Shift queue full, busy reject falls back to direct pulse. line=" +
                                           std::to_string(pin_cfg->line) + ", name=" + pin_cfg->name);
        }
        LOG_INFO(kLogComponent, "Busy reject pulse output. line=" + std::to_string(line) +
                                     ", name=" + pin_cfg->name);
        pulseOutputLine(*pin_cfg, true);
    }
}

void GpioServiceManager::handleBusyTriggerResponse(const std::string& reply_json,
                                                   const InputPinConfig& pin,
                                                   long long ts_ms) {
    (void)pin;
    (void)ts_ms;
    try {
        const auto j = nlohmann::json::parse(reply_json);
        const std::string status = j.value("status", "");
        if (status != "busy") {
            return;
        }
        LOG_INFO(kLogComponent, "Main reported busy; executing configured busy outputs.");
        executeBusyResponseOutputs();
    } catch (const std::exception& ex) {
        LOG_WARNING(kLogComponent, std::string("Failed to parse trigger reply for busy handling: ") + ex.what());
    }
}

bool GpioServiceManager::enqueueTrigger(const PendingTrigger& job) {
    std::lock_guard<std::mutex> lk(trigger_slot_mutex_);
    if (!trigger_slot_available_) {
        // 发送线程忙：调用方按"忙碌剔除"语义本地输出剔除脉冲，不排队。
        return false;
    }
    trigger_slot_available_ = false;
    pending_trigger_ = job;
    trigger_slot_cv_.notify_one();
    return true;
}

void GpioServiceManager::triggerSenderLoop() {
    while (running_.load()) {
        PendingTrigger job;
        {
            std::unique_lock<std::mutex> lk(trigger_slot_mutex_);
            trigger_slot_cv_.wait(lk, [this] { return !trigger_slot_available_ || !running_.load(); });
            if (!running_.load()) {
                break;
            }
            job = *pending_trigger_;
        }
        // 槽位保持占用直至本次发送完成：期间新信号按"忙碌剔除"处理。
        sendTriggerJob(job);
        {
            std::lock_guard<std::mutex> lk(trigger_slot_mutex_);
            trigger_slot_available_ = true;
        }
    }
}

void GpioServiceManager::sendTriggerJob(const PendingTrigger& job) {
    const InputPinConfig* pin = findInputPin(job.line);
    if (!pin) {
        LOG_ERROR(kLogComponent, "Trigger job for unconfigured line=" + std::to_string(job.line));
        return;
    }

    // 发送 REQ/REP；失败（超时/错误）时若信号仍 Active 则限次重试（发送线程内进行，不阻塞检测线程）。
    int attempts = 0;
    while (running_.load()) {
        ++attempts;
        const std::string reply = sendTriggerRequestAndWaitReply(*pin, job.value, job.ts_ms, "gpio/input/trigger");
        std::cout << "检测到输入触发，引脚=" << pin->name
                  << "(" << pin->line << ")，上游响应=" << reply << std::endl;
        LOG_DEBUG(kLogComponent, "Trigger REQ/REP completed. line=" + std::to_string(pin->line) +
                                     ", name=" + pin->name + ", reply=" + truncateForLog(reply));

        std::string status;
        try {
            const auto rj = nlohmann::json::parse(reply);
            status = rj.value("status", "");
        } catch (...) {
            status = "";
        }

        if (status == "accepted" || status == "ignored") {
            return; // 已受理 / 未授权：本次触发已响应
        }
        if (status == "busy") {
            // Main 工作流忙碌：按"忙碌剔除"语义输出剔除脉冲
            LOG_INFO(kLogComponent, "Main reported busy; executing configured busy outputs. line=" +
                                        std::to_string(pin->line) + ", name=" + pin->name);
            executeBusyResponseOutputs();
            return;
        }

        // error / timeout / 其他：信号仍 Active 则限次重试，信号结束则放弃
        if (attempts >= kMaxSendRetries) {
            break;
        }
        const auto lv = backend_->readInput(pin->line);
        const bool still_active = lv.has_value() && shouldTreatAsActive(*pin, lv.value());
        if (!still_active) {
            break;
        }
        LOG_WARNING(kLogComponent, "Trigger REQ failed, retrying. line=" + std::to_string(pin->line) +
                                       ", name=" + pin->name + ", attempt=" + std::to_string(attempts) +
                                       ", reply=" + truncateForLog(reply));
        std::this_thread::sleep_for(std::chrono::milliseconds(kSendRetryIntervalMs));
    }

    // 重试耗尽或信号已结束仍未能送达：fail-safe 剔除一次（产品按不合格处理）。
    // 服务停止中（running_=false）不输出，避免停机瞬间误动作。
    if (running_.load()) {
        LOG_WARNING(kLogComponent, "Trigger REQ failed after retries, executing NG reject. line=" +
                                       std::to_string(pin->line) + ", name=" + pin->name);
        executeBusyResponseOutputs();
    }
}

// ============================ 完成信号（role="done"）独立通道 ============================

bool GpioServiceManager::isDoneRole(const InputPinConfig& pin) {
    return pin.role == "done";
}

bool GpioServiceManager::isTriggerRole(const InputPinConfig& pin) {
    return pin.role == "trigger";
}

bool GpioServiceManager::hasDoneRoleInput() const {
    for (const auto& p : config_.inputs) {
        if (p.role == "done") {
            return true;
        }
    }
    return false;
}

void GpioServiceManager::dispatchConfirmedInput(const InputPinConfig& pin,
                                                int value,
                                                long long emit_ts_ms) {
    // role=none：不上报任何事件（本地监测/移位节拍源），仅端口状态走 PUB 通道。
    if (pin.role == "none") {
        LOG_DEBUG(kLogComponent, "Input confirmed but role=none, no event emitted. line=" +
                                     std::to_string(pin.line) + ", name=" + pin.name);
        return;
    }

    const bool is_done = isDoneRole(pin);
    const std::string topic = is_done ? "gpio/input/done" : "gpio/input/trigger";

    // 可选：发布输入事件（PUB），topic 按角色区分，供监测工具排障。
    if (input_event_pub_socket_) {
        const std::string request_id =
            "gpio-" + std::to_string(emit_ts_ms) + "-" + std::to_string(pin.line);
        nlohmann::json evt = {
            {"topic", topic},
            {"request_id", request_id},
            {"pin_line", pin.line},
            {"pin_name", pin.name},
            {"value", value},
            {"timestamp", emit_ts_ms}
        };
        input_event_pub_socket_->send(zmq::buffer(evt.dump()), zmq::send_flags::none);
        LOG_DEBUG(kLogComponent, "Published " + topic + " (PUB). bytes=" +
                                     std::to_string(evt.dump().size()));
    }

    if (is_done) {
        // 完成信号：独立 done 通道。绝不参与 trigger 忙碌剔除，绝不本地输出剔除脉冲。
        if (!done_req_socket_) {
            LOG_WARNING(kLogComponent, "Done event detected but done REQ socket disabled. line=" +
                                           std::to_string(pin.line) + ", name=" + pin.name);
            return;
        }
        if (enqueueDone({pin.line, value, emit_ts_ms})) {
            LOG_DEBUG(kLogComponent, "Done dispatched to sender. line=" + std::to_string(pin.line) +
                                         ", name=" + pin.name);
        } else {
            // done 单槽忙（上一 done REQ 在飞）：产品节拍 ≫ ack RTT，物理上不应发生；
            // 丢弃记 warn，由主控看门狗超时兜底。绝不输出剔除脉冲。
            LOG_WARNING(kLogComponent, "Done sender busy, event dropped (Main watchdog fallback). line=" +
                                           std::to_string(pin.line) + ", name=" + pin.name);
        }
        return;
    }

    // role=trigger：向上游发送 REQ（独立发送线程执行，不阻塞检测线程）。
    if (trigger_req_socket_) {
        if (enqueueTrigger({pin.line, value, emit_ts_ms})) {
            LOG_DEBUG(kLogComponent, "Trigger dispatched to sender. line=" + std::to_string(pin.line) +
                                         ", name=" + pin.name);
        } else {
            // 发送线程忙（上一触发 REQ 处理中/重试中）：按"忙碌剔除"语义本地输出剔除脉冲，
            // 不排队、不静默丢失。
            LOG_INFO(kLogComponent, "Trigger sender busy, local busy reject. line=" +
                                        std::to_string(pin.line) + ", name=" + pin.name);
            executeBusyResponseOutputs();
        }
    } else {
        std::cout << "检测到输入触发，引脚=" << pin.name
                  << "(" << pin.line << ")（未启用上游 REQ）" << std::endl;
        LOG_WARNING(kLogComponent, "Trigger detected but REQ socket disabled. line=" +
                                       std::to_string(pin.line) + ", name=" + pin.name);
    }
}

bool GpioServiceManager::enqueueDone(const PendingTrigger& job) {
    std::lock_guard<std::mutex> lk(done_slot_mutex_);
    if (!done_slot_available_) {
        // done 发送线程忙：不排队（硬性约束），返回 false 由调用方丢弃并记 warn。
        return false;
    }
    done_slot_available_ = false;
    pending_done_ = job;
    done_slot_cv_.notify_one();
    return true;
}

void GpioServiceManager::doneSenderLoop() {
    while (running_.load()) {
        PendingTrigger job;
        {
            std::unique_lock<std::mutex> lk(done_slot_mutex_);
            done_slot_cv_.wait(lk, [this] { return !done_slot_available_ || !running_.load(); });
            if (!running_.load()) {
                break;
            }
            job = *pending_done_;
        }
        // 槽位保持占用直至本次发送完成（不排队）。
        sendDoneJob(job);
        {
            std::lock_guard<std::mutex> lk(done_slot_mutex_);
            done_slot_available_ = true;
        }
    }
}

void GpioServiceManager::sendDoneJob(const PendingTrigger& job) {
    const InputPinConfig* pin = findInputPin(job.line);
    if (!pin) {
        LOG_ERROR(kLogComponent, "Done job for unconfigured line=" + std::to_string(job.line));
        return;
    }

    int attempts = 0;
    while (running_.load()) {
        ++attempts;
        const std::string reply = sendDoneRequestAndWaitReply(*pin, job.value, job.ts_ms);
        LOG_DEBUG(kLogComponent, "Done REQ/REP completed. line=" + std::to_string(pin->line) +
                                     ", name=" + pin->name + ", reply=" + truncateForLog(reply));

        std::string status;
        try {
            const auto rj = nlohmann::json::parse(reply);
            status = rj.value("status", "");
        } catch (...) {
            status = "";
        }

        // ok / accepted / ignored 均视为已处理（完成信号没有"未授权拒绝"语义），无任何脉冲输出。
        if (status == "ok" || status == "accepted" || status == "ignored") {
            return;
        }

        // error / timeout / 其他：信号仍 Active 则限次重试，信号结束则放弃。
        if (attempts >= kMaxDoneSendRetries) {
            break;
        }
        const auto lv = backend_->readInput(pin->line);
        const bool still_active = lv.has_value() && shouldTreatAsActive(*pin, lv.value());
        if (!still_active) {
            break;
        }
        LOG_WARNING(kLogComponent, "Done REQ failed, retrying. line=" + std::to_string(pin->line) +
                                       ", name=" + pin->name + ", attempt=" + std::to_string(attempts) +
                                       ", reply=" + truncateForLog(reply));
        std::this_thread::sleep_for(std::chrono::milliseconds(kSendRetryIntervalMs));
    }

    // 重试耗尽仍未送达：静默丢弃并记 warn（绝不输出剔除脉冲），由主控看门狗超时兜底。
    if (running_.load()) {
        LOG_WARNING(kLogComponent, "Done REQ failed after retries, dropped (Main watchdog fallback). line=" +
                                       std::to_string(pin->line) + ", name=" + pin->name);
    }
}

std::string GpioServiceManager::sendDoneRequestAndWaitReply(const InputPinConfig& pin,
                                                            int value,
                                                            long long ts_ms) {
    if (!done_req_socket_) {
        return R"({"status":"error","message":"done_request_endpoint not configured"})";
    }

    const std::string request_id =
        "gpio-" + std::to_string(ts_ms) + "-" + std::to_string(pin.line);
    nlohmann::json req = {
        {"topic", "gpio/input/done"},
        {"request_id", request_id},
        {"pin_line", pin.line},
        {"pin_name", pin.name},
        {"value", value},
        {"timestamp", ts_ms}
    };

    try {
        const std::string req_str = req.dump();
        LOG_DEBUG(kLogComponent, "Sending done REQ. endpoint=" + config_.zmq.done_request_endpoint +
                                     ", payload=" + truncateForLog(req_str));
        done_req_socket_->send(zmq::buffer(req_str), zmq::send_flags::none);
        zmq::message_t reply;
        if (done_req_socket_->recv(reply, zmq::recv_flags::none)) {
            const std::string reply_str(static_cast<char*>(reply.data()), reply.size());
            LOG_DEBUG(kLogComponent, "Received done REP. bytes=" + std::to_string(reply_str.size()));
            return reply_str;
        }
        // ZMQ REQ socket 超时后状态损坏（send→recv 状态机断裂），必须重建才能恢复。
        LOG_WARNING(kLogComponent, "Done REQ timeout. line=" + std::to_string(pin.line) +
                                       ", name=" + pin.name);
        rebuildDoneReqSocket("timeout");
        return R"({"status":"error","message":"完成信号请求超时"})";
    } catch (const std::exception& ex) {
        LOG_ERROR(kLogComponent, std::string("Done REQ exception: ") + ex.what());
        rebuildDoneReqSocket(std::string("exception: ") + ex.what());
        nlohmann::json resp = {
            {"status", "error"},
            {"message", std::string("完成信号请求异常: ") + ex.what()}
        };
        return resp.dump();
    }
}

void GpioServiceManager::rebuildDoneReqSocket(const std::string& reason) {
    try {
        if (!context_) {
            LOG_ERROR(kLogComponent, "Rebuild done REQ socket failed: context is null, reason=" + reason);
            return;
        }
        if (done_req_socket_) {
            done_req_socket_->close();
            done_req_socket_.reset();
        }
        const int ack_ms = std::max(10, config_.zmq.trigger_ack_timeout_ms);
        done_req_socket_ = std::make_unique<zmq::socket_t>(*context_, zmq::socket_type::req);
        done_req_socket_->set(zmq::sockopt::rcvtimeo, ack_ms);
        done_req_socket_->set(zmq::sockopt::sndtimeo, ack_ms);
        done_req_socket_->connect(config_.zmq.done_request_endpoint);
        LOG_WARNING(kLogComponent, "Done REQ socket rebuilt, reason=" + reason
                                       + ", endpoint=" + config_.zmq.done_request_endpoint);
    } catch (const std::exception& ex) {
        LOG_ERROR(kLogComponent, std::string("Rebuild done REQ socket exception: ") + ex.what()
                                     + ", reason=" + reason);
    }
}

void GpioServiceManager::commandLoop() {
    while (running_.load()) {
        if (control_sub_socket_) {
            zmq::pollitem_t items[] = {
                {*output_rep_socket_, 0, ZMQ_POLLIN, 0},
                {*control_sub_socket_, 0, ZMQ_POLLIN, 0},
            };
            zmq::poll(items, 2, std::chrono::milliseconds(200));

            if (!running_.load()) break;

            if (items[0].revents & ZMQ_POLLIN) {
                zmq::message_t req;
                if (!output_rep_socket_->recv(req, zmq::recv_flags::none)) {
                    continue;
                }
                const std::string payload(static_cast<char*>(req.data()), req.size());
                std::cout << "[GPIO][REQ] raw payload=" << payload << std::endl;
                LOG_DEBUG(kLogComponent, "Output command received. bytes=" + std::to_string(payload.size()) +
                                             ", payload=" + truncateForLog(payload));
                const auto resp = handleOutputCommand(payload);
                output_rep_socket_->send(zmq::buffer(resp), zmq::send_flags::none);
                LOG_DEBUG(kLogComponent, "Output command replied. bytes=" + std::to_string(resp.size()) +
                                             ", resp=" + truncateForLog(resp));
            }

            if (items[1].revents & ZMQ_POLLIN) {
                zmq::message_t topic_msg;
                zmq::message_t payload_msg;
                if (control_sub_socket_->recv(topic_msg, zmq::recv_flags::none) &&
                    control_sub_socket_->recv(payload_msg, zmq::recv_flags::none)) {
                    std::string topic(static_cast<char*>(topic_msg.data()), topic_msg.size());
                    std::string payload(static_cast<char*>(payload_msg.data()), payload_msg.size());
                    handleMessage(topic, payload);
                }
            }
        } else {
            zmq::message_t req;
            if (!output_rep_socket_->recv(req, zmq::recv_flags::none)) {
                continue;
            }
            const std::string payload(static_cast<char*>(req.data()), req.size());
            std::cout << "[GPIO][REQ] raw payload=" << payload << std::endl;
            LOG_DEBUG(kLogComponent, "Output command received. bytes=" + std::to_string(payload.size()) +
                                         ", payload=" + truncateForLog(payload));
            const auto resp = handleOutputCommand(payload);
            output_rep_socket_->send(zmq::buffer(resp), zmq::send_flags::none);
            LOG_DEBUG(kLogComponent, "Output command replied. bytes=" + std::to_string(resp.size()) +
                                         ", resp=" + truncateForLog(resp));
        }
    }
}

std::string GpioServiceManager::handleOutputCommand(const std::string& request) {
    const auto t0 = std::chrono::steady_clock::now();
    long long parse_ms = 0;
    long long send_ms_total = 0;
    int sent_count = 0;

    auto ms_since = [](std::chrono::steady_clock::time_point tp) {
        return std::chrono::duration_cast<std::chrono::milliseconds>(
                   std::chrono::steady_clock::now() - tp)
            .count();
    };

    auto log_timing = [&](const std::string& resp) -> std::string {
        const long long total_ms = ms_since(t0);
        LOG_INFO(kLogComponent,
                 "GPIO output timing parse_ms=" + std::to_string(parse_ms) +
                     " reconnect_ms=0 send_ms_total=" + std::to_string(send_ms_total) +
                     " sent_count=" + std::to_string(sent_count) +
                     " total_ms=" + std::to_string(total_ms));
        return resp;
    };

    try {
        const auto t_parse = std::chrono::steady_clock::now();
        const auto j = nlohmann::json::parse(request);
        parse_ms = ms_since(t_parse);
        const std::string action = j.value("action", "");
        const int line = j.value("line", -1);
        std::cout << "[GPIO][REQ] parsed action=" << action << ", line=" << line << std::endl;
        LOG_DEBUG(kLogComponent, "Parsed output command. action=" + action + ", line=" + std::to_string(line));

        if (action == "set") {
            if (line < 0) {
                return log_timing(R"({"status":"error","message":"line is required"})");
            }
            const bool on = j.value("on", false);
            const OutputPinConfig* pin_cfg = nullptr;
            for (const auto& p : config_.outputs) {
                if (p.line == line) {
                    pin_cfg = &p;
                    break;
                }
            }
            if (!pin_cfg) {
                return log_timing(R"({"status":"error","message":"unknown output line"})");
            }

            const int physical = pin_cfg->active_high ? (on ? 1 : 0) : (on ? 0 : 1);
            const int delay_ms = std::max(0, pin_cfg->command_delay_ms);
            const std::string pin_name = pin_cfg->name;
            spawnPulseThread([this, line, on, physical, delay_ms, pin_name] {
                if (delay_ms > 0) {
                    std::this_thread::sleep_for(std::chrono::milliseconds(delay_ms));
                }
                bool ok = false;
                {
                    std::lock_guard<std::mutex> write_lk(output_write_mutex_);
                    ok = backend_->writeOutput(line, on);
                }
                if (ok) updatePortPhysicalState(line, physical);
                LOG_INFO(kLogComponent, "Output set(async). line=" + std::to_string(line) +
                                            ", name=" + pin_name +
                                            ", delay_ms=" + std::to_string(delay_ms) +
                                            ", on_logic=" + std::string(on ? "true" : "false") +
                                            ", physical=" + std::to_string(physical) +
                                            ", ok=" + std::string(ok ? "true" : "false"));
            });
            return log_timing(R"({"status":"ok","action":"set","mode":"async_delayed"})");
        }

        if (action == "pulse") {
            const bool on = j.value("on", true);
            const OutputPinConfig* pin_cfg = nullptr;
            const std::string signal = j.value("signal", "");
            if (!signal.empty()) {
                // 语义信号：由 signals 配置解析到具体输出口；未配置时使用内置默认映射，显式禁用（output 为空）视为未启用。
                pin_cfg = resolveSignalOutput(signal);
                if (!pin_cfg) {
                    nlohmann::json resp = {
                        {"status", "error"},
                        {"message", "signal not configured: " + signal}
                    };
                    LOG_WARNING(kLogComponent, "Signal not configured. signal=" + signal);
                    return log_timing(resp.dump());
                }
            } else {
                // 向后兼容：仍支持按 line 直接脉冲。
                if (line < 0) {
                    return log_timing(R"({"status":"error","message":"line is required"})");
                }
                pin_cfg = findOutputPinConfig(line);
                if (!pin_cfg) {
                    return log_timing(R"({"status":"error","message":"unknown output line"})");
                }
            }
            const int deduct_ms = j.value("deduct_delay_ms", 0);
            int override_delay_ms = -1;
            // 动态延时扣减：语义信号按 signals 配置的 dynamic_delay_enabled 决定是否启用（默认开启）；
            // 向后兼容的按 line 直发路径保持扣减生效。
            bool use_deduct = true;
            if (!signal.empty()) {
                const SignalConfig* sig_cfg = nullptr;
                for (const auto& s : config_.signals) {
                    if (s.name == signal) {
                        sig_cfg = &s;
                        break;
                    }
                }
                if (sig_cfg && !sig_cfg->dynamic_delay_enabled) {
                    use_deduct = false;
                }
            }
            if (use_deduct && deduct_ms > 0) {
                override_delay_ms = std::max(0, pin_cfg->command_delay_ms - deduct_ms);
                LOG_INFO(kLogComponent, "Pulse delay deduction: config="
                    + std::to_string(pin_cfg->command_delay_ms)
                    + "ms, deduct=" + std::to_string(deduct_ms)
                    + "ms, actual=" + std::to_string(override_delay_ms) + "ms");
            }
            // 移位后输出：输出口启用移位时，pulse 请求先入队，等待计数源输入口节拍推进后再执行。
            // 弹出时延时 = max(0, command_delay_ms - deduct_ms)，在 advanceShiftQueuesForLine 中计算。
            if (pin_cfg->shift_count > 0) {
                if (!enqueueShiftRequest(*pin_cfg, on, deduct_ms)) {
                    nlohmann::json resp = {
                        {"status", "error"},
                        {"message", "shift queue full: " + pin_cfg->name}
                    };
                    return log_timing(resp.dump());
                }
                nlohmann::json resp = {
                    {"status", "ok"},
                    {"action", "pulse"},
                    {"mode", "shift_enqueued"},
                    {"shift_count", pin_cfg->shift_count},
                    {"shift_source_line", pin_cfg->shift_source_line}
                };
                return log_timing(resp.dump());
            }
            pulseOutputLine(*pin_cfg, on, override_delay_ms);
            return log_timing(R"({"status":"ok","action":"pulse","mode":"async_delayed"})");
        }

        if (action == "set_level") {
            if (line < 0) {
                return log_timing(R"({"status":"error","message":"line is required"})");
            }
            // 以“物理电平”语义控制输出：high=1 / low=0
            // 兼容 active_high/active_low 映射由服务端根据配置完成。
            int physical_level = -1;
            if (j.contains("level") && j["level"].is_string()) {
                std::string level = j["level"].get<std::string>();
                std::transform(level.begin(), level.end(), level.begin(), [](unsigned char c) {
                    return static_cast<char>(std::tolower(c));
                });
                if (level == "high") physical_level = 1;
                if (level == "low") physical_level = 0;
            } else if (j.contains("value") && j["value"].is_number_integer()) {
                physical_level = j["value"].get<int>();
            }
            if (physical_level != 0 && physical_level != 1) {
                return log_timing(R"({"status":"error","message":"level must be 'high'/'low' or value 0/1"})");
            }

            const OutputPinConfig* pin_cfg = nullptr;
            for (const auto& p : config_.outputs) {
                if (p.line == line) {
                    pin_cfg = &p;
                    break;
                }
            }
            if (!pin_cfg) {
                return log_timing(R"({"status":"error","message":"unknown output line"})");
            }

            // backend_->writeOutput 需要“逻辑开(on_logic_level)”；这里把物理电平换算为逻辑开。
            const bool on_logic_level =
                pin_cfg->active_high ? (physical_level == 1) : (physical_level == 0);

            const int delay_ms = std::max(0, pin_cfg->command_delay_ms);
            const std::string pin_name = pin_cfg->name;
            spawnPulseThread([this, line, on_logic_level, physical_level, delay_ms, pin_name] {
                if (delay_ms > 0) {
                    std::this_thread::sleep_for(std::chrono::milliseconds(delay_ms));
                }
                bool ok = false;
                {
                    std::lock_guard<std::mutex> write_lk(output_write_mutex_);
                    ok = backend_->writeOutput(line, on_logic_level);
                }
                if (ok) updatePortPhysicalState(line, physical_level);
                LOG_INFO(kLogComponent, "Output set_level(async). line=" + std::to_string(line) +
                                            ", name=" + pin_name +
                                            ", delay_ms=" + std::to_string(delay_ms) +
                                            ", physical_level=" + std::to_string(physical_level) +
                                            ", ok=" + std::string(ok ? "true" : "false"));
            });
            return log_timing(R"({"status":"ok","action":"set_level","mode":"async_delayed"})");
        }

        if (action == "edge_pulse") {
            if (line < 0) {
                return log_timing(R"({"status":"error","message":"line is required"})");
            }
            // 以物理电平生成边沿脉冲：
            // - rising：low -> high (hold_ms) -> low
            // - falling：high -> low (hold_ms) -> high
            std::string edge = j.value("edge", "");
            std::transform(edge.begin(), edge.end(), edge.begin(), [](unsigned char c) {
                return static_cast<char>(std::tolower(c));
            });
            const bool revert_after = j.value("revert_after", true);

            const OutputPinConfig* pin_cfg = nullptr;
            for (const auto& p : config_.outputs) {
                if (p.line == line) {
                    pin_cfg = &p;
                    break;
                }
            }
            if (!pin_cfg) {
                return log_timing(R"({"status":"error","message":"unknown output line"})");
            }

            const int hold_ms = std::max(1, pin_cfg->hold_ms);
            int pre_physical = -1;
            int target_physical = -1;
            if (edge == "rising") {
                pre_physical = 0;
                target_physical = 1;
            } else if (edge == "falling") {
                pre_physical = 1;
                target_physical = 0;
            } else {
                return log_timing(R"({"status":"error","message":"edge must be 'rising' or 'falling'"})");
            }

            const int delay_ms = std::max(0, pin_cfg->command_delay_ms);
            const std::string pin_name = pin_cfg->name;
            const bool active_high = pin_cfg->active_high;
            spawnPulseThread([this, line, pre_physical, target_physical, hold_ms, revert_after, delay_ms, pin_name, active_high] {
                auto write_physical = [&](int physical_level) -> bool {
                    const bool on_logic_level = active_high ? (physical_level == 1) : (physical_level == 0);
                    bool ok = false;
                    {
                        std::lock_guard<std::mutex> lk(output_write_mutex_);
                        ok = backend_->writeOutput(line, on_logic_level);
                    }
                    if (ok) updatePortPhysicalState(line, physical_level);
                    return ok;
                };
                if (delay_ms > 0) {
                    std::this_thread::sleep_for(std::chrono::milliseconds(delay_ms));
                }
                if (!write_physical(pre_physical)) {
                    LOG_ERROR(kLogComponent, "Output edge_pulse pre failed(async). line=" + std::to_string(line) +
                                                ", name=" + pin_name +
                                                ", pre_physical=" + std::to_string(pre_physical));
                    return;
                }
                if (!write_physical(target_physical)) {
                    LOG_ERROR(kLogComponent, "Output edge_pulse edge failed(async). line=" + std::to_string(line) +
                                                ", name=" + pin_name +
                                                ", target_physical=" + std::to_string(target_physical));
                    return;
                }
                std::this_thread::sleep_for(std::chrono::milliseconds(hold_ms));
                if (revert_after) {
                    if (!write_physical(pre_physical)) {
                        LOG_ERROR(kLogComponent, "Output edge_pulse revert failed(async). line=" + std::to_string(line) +
                                                    ", name=" + pin_name +
                                                    ", pre_physical=" + std::to_string(pre_physical));
                        return;
                    }
                }
                LOG_INFO(kLogComponent, "Output edge_pulse done(async). line=" + std::to_string(line) +
                                            ", name=" + pin_name +
                                            ", delay_ms=" + std::to_string(delay_ms) +
                                            ", hold_ms=" + std::to_string(hold_ms) +
                                            ", revert_after=" + std::string(revert_after ? "true" : "false"));
            });
            return log_timing(R"({"status":"ok","action":"edge_pulse","mode":"async_delayed"})");
        }

        if (action == "read_input") {
            if (line < 0) {
                return log_timing(R"({"status":"error","message":"line is required"})");
            }
            const auto value = backend_->readInput(line);
            if (!value.has_value()) {
                LOG_WARNING(kLogComponent, "read_input failed. line=" + std::to_string(line));
                return log_timing(R"({"status":"error","message":"read input failed"})");
            }
            nlohmann::json resp = {
                {"status", "ok"},
                {"action", "read_input"},
                {"line", line},
                {"value", value.value()}
            };
            LOG_DEBUG(kLogComponent, "read_input ok. line=" + std::to_string(line) +
                                         ", value=" + std::to_string(value.value()));
            return log_timing(resp.dump());
        }

        if (action == "read_all_ports_state") {
            const auto payload = buildLivePortStatePayload(nowMs());
            auto resp = nlohmann::json::parse(payload);
            resp["status"] = "ok";
            resp["action"] = "read_all_ports_state";
            std::cout << "[GPIO][REQ] read_all_ports_state hit, bytes=" << payload.size() << std::endl;
            LOG_DEBUG(kLogComponent, "read_all_ports_state ok. bytes=" +
                                         std::to_string(payload.size()));
            return log_timing(resp.dump());
        }

        if (line < 0) {
            std::cout << "[GPIO][REQ] fallback line check hit, action=" << action << std::endl;
            LOG_WARNING(kLogComponent, "Output command fallback line check hit. action=" + action +
                                          ", payload=" + truncateForLog(request));
            return log_timing(R"({"status":"error","message":"line is required"})");
        }
        LOG_WARNING(kLogComponent, "Unknown output command action=" + action +
                                      ", line=" + std::to_string(line) +
                                      ", payload=" + truncateForLog(request));
        return log_timing(R"({"status":"error","message":"unknown action"})");
    } catch (const std::exception& ex) {
        LOG_ERROR(kLogComponent, std::string("handleOutputCommand invalid request: ") + ex.what() +
                                    ", payload=" + truncateForLog(request));
        nlohmann::json resp = {
            {"status", "error"},
            {"message", std::string("invalid request: ") + ex.what()}
        };
        return log_timing(resp.dump());
    }
}

void GpioServiceManager::handleMessage(const std::string& topic, const std::string& payload) {
    const std::string& prefix = config_.zmq.topic_server_control;
    if (!prefix.empty() && topic.size() >= prefix.size() && topic.compare(0, prefix.size(), prefix) == 0) {
        handleServerControlMessage(topic, payload);
        return;
    }
    LOG_DEBUG(kLogComponent, "Ignored subscribed topic: " + topic);
}

void GpioServiceManager::handleServerControlMessage(const std::string& topic, const std::string& payload) {
    nlohmann::json root;
    try {
        root = nlohmann::json::parse(payload);
    } catch (const std::exception& e) {
        LOG_WARNING(kLogComponent, std::string("Control JSON parse failed: ") + e.what() + ", topic=" + topic);
        return;
    }

    const std::string service_name = root.value("service_name", "");
    const std::string name_upper = toUpperAscii(trimWhitespace(service_name));
    const bool for_us = (name_upper == "ALL") || iequalsAscii(trimWhitespace(service_name), "gpio");
    if (!for_us) {
        LOG_DEBUG(kLogComponent, "Control ignored (non-gpio), service_name=" + service_name + ", topic=" + topic);
        return;
    }

    std::string control_type = root.value("control_type", "");
    if (control_type.empty()) {
        control_type = root.value("type", "");
    }
    const std::string req_id = root.value("request_id", "");

    if (iequalsAscii(control_type, "restart")) {
        LOG_INFO(kLogComponent, "[restart] request_id=" + req_id + ", topic=" + topic);
        scheduleServiceRestartFromControl(req_id);
        return;
    }
    if (iequalsAscii(control_type, "update")) {
        LOG_INFO(kLogComponent, "[update] request_id=" + req_id + ", topic=" + topic + ", config=" + config_path_);
        if (!syncDatabaseIntoRuntimeConfigOrLog()) {
            scheduleServiceRestartFromControl(req_id);
            return;
        }
        if (applyHotReload()) {
            LOG_INFO(kLogComponent, "[update] hot reload succeeded, request_id=" + req_id);
            return;
        }
        LOG_INFO(kLogComponent, "[update] pin topology changed, fallback to restart, request_id=" + req_id);
        scheduleServiceRestartFromControl(req_id);
        return;
    }

    LOG_WARNING(kLogComponent, "Unknown control_type=" + control_type + ", request_id=" + req_id + ", topic=" + topic);
}

bool GpioServiceManager::applyHotReload() {
    std::lock_guard<std::mutex> lock(lifecycle_mutex_);

    AppConfig newConfig;
    {
        ConfigManager temp;
        // 继承已加载的芯片组预设/默认值，使只含 {"chipset":...} 的运行时配置能正确展开。
        temp.inheritPresets(ConfigManager::instance());
        if (!temp.loadFromFile(config_path_)) {
            LOG_ERROR(kLogComponent, "[HotReload] failed to load new config from " + config_path_);
            return false;
        }
        newConfig = temp.config();
    }

    std::set<int> oldInputLines, oldOutputLines;
    for (auto& p : config_.inputs) oldInputLines.insert(p.line);
    for (auto& p : config_.outputs) oldOutputLines.insert(p.line);

    std::set<int> newInputLines, newOutputLines;
    for (auto& p : newConfig.inputs) newInputLines.insert(p.line);
    for (auto& p : newConfig.outputs) newOutputLines.insert(p.line);

    if (oldInputLines != newInputLines || oldOutputLines != newOutputLines) {
        return false;
    }

    config_ = std::move(newConfig);

    // 移位参数可能随热重载变化，旧积压请求按旧节拍无意义，统一清空。
    clearShiftQueues();

    for (auto it = pin_states_.begin(); it != pin_states_.end(); ) {
        if (newInputLines.count(it->first) == 0)
            it = pin_states_.erase(it);
        else
            ++it;
    }

    initPortStateCache();
    port_state_dirty_.store(true);

    // role 热更同步 done 通道：热更后出现 role=done 输入但通道未建时补建
    // （GPIO 引脚配置页改"完成信号"不触发重启场景）。
    if (context_ && hasDoneRoleInput() && !done_req_socket_ && !config_.zmq.done_request_endpoint.empty()) {
        const int done_ack_ms = std::max(10, config_.zmq.trigger_ack_timeout_ms);
        done_req_socket_ = std::make_unique<zmq::socket_t>(*context_, zmq::socket_type::req);
        done_req_socket_->set(zmq::sockopt::rcvtimeo, done_ack_ms);
        done_req_socket_->set(zmq::sockopt::sndtimeo, done_ack_ms);
        done_req_socket_->connect(config_.zmq.done_request_endpoint);
        LOG_INFO(kLogComponent, "[HotReload] Done channel (re)created. endpoint=" +
                                    config_.zmq.done_request_endpoint);
    }
    if (done_req_socket_ && !done_sender_thread_.joinable()) {
        done_sender_thread_ = std::thread(&GpioServiceManager::doneSenderLoop, this);
        LOG_INFO(kLogComponent, "[HotReload] Done sender thread started.");
    }

    LOG_INFO(kLogComponent, "[HotReload] config applied. inputs=" + std::to_string(config_.inputs.size()) +
                                ", outputs=" + std::to_string(config_.outputs.size()) +
                                ", debounce_ms=" + std::to_string(config_.polling.debounce_ms) +
                                ", polling_interval_ms=" + std::to_string(config_.polling.polling_interval_ms));
    return true;
}

void GpioServiceManager::controlRepLoop() {
    while (running_.load()) {
        try {
            if (!control_rep_socket_) {
                std::this_thread::sleep_for(std::chrono::milliseconds(100));
                continue;
            }

            zmq::message_t req;
            if (!control_rep_socket_->recv(req, zmq::recv_flags::dontwait)) {
                std::this_thread::sleep_for(std::chrono::milliseconds(100));
                continue;
            }

            std::string payload(static_cast<char*>(req.data()), req.size());
            LOG_DEBUG(kLogComponent, "Control REP received. bytes=" + std::to_string(payload.size()) +
                                         ", payload=" + truncateForLog(payload));

            nlohmann::json root;
            std::string req_id;
            std::string control_type;
            try {
                root = nlohmann::json::parse(payload);
                req_id = root.value("request_id", "");
                control_type = root.value("control_type", "");
            } catch (const std::exception& e) {
                nlohmann::json ack = {{"status", "error"}, {"message", std::string("parse error: ") + e.what()}};
                control_rep_socket_->send(zmq::buffer(ack.dump()), zmq::send_flags::none);
                continue;
            }

            nlohmann::json ack = {{"status", "ack"}, {"request_id", req_id}, {"control_type", control_type}};

            if (iequalsAscii(control_type, "restart")) {
                ack["action"] = "restart";
                ack["estimated_duration_ms"] = 600;
                control_rep_socket_->send(zmq::buffer(ack.dump()), zmq::send_flags::none);
                LOG_INFO(kLogComponent, "[ControlREP] restart ack sent, request_id=" + req_id);
                scheduleServiceRestartFromControl(req_id);
            } else if (iequalsAscii(control_type, "update")) {
                control_rep_socket_->send(zmq::buffer(ack.dump()), zmq::send_flags::none);
                LOG_INFO(kLogComponent, "[ControlREP] update ack sent, request_id=" + req_id);
                if (!syncDatabaseIntoRuntimeConfigOrLog()) {
                    scheduleServiceRestartFromControl(req_id);
                    continue;
                }
                if (applyHotReload()) {
                    LOG_INFO(kLogComponent, "[ControlREP] hot reload succeeded, request_id=" + req_id);
                } else {
                    LOG_INFO(kLogComponent, "[ControlREP] pin topology changed, fallback to restart, request_id=" + req_id);
                    scheduleServiceRestartFromControl(req_id);
                }
            } else {
                ack["status"] = "error";
                ack["message"] = "unknown control_type: " + control_type;
                control_rep_socket_->send(zmq::buffer(ack.dump()), zmq::send_flags::none);
            }
        } catch (const zmq::error_t& e) {
            if (running_.load()) {
                LOG_ERROR(kLogComponent, std::string("Control REP loop error: ") + e.what());
            }
        }
    }
}

void GpioServiceManager::scheduleServiceRestartFromControl(const std::string& request_id) {
    if (restart_in_progress_.exchange(true)) {
        LOG_WARNING(kLogComponent, "[restart] ignored because restart already in progress");
        return;
    }

    std::thread([this, request_id]() {
        try {
            std::this_thread::sleep_for(std::chrono::milliseconds(50));
            {
                std::lock_guard<std::mutex> lock(lifecycle_mutex_);
                if (running_.exchange(false)) {
                    LOG_INFO(kLogComponent, "[restart] stopping, request_id=" + request_id);
                }
                // 先停止触发发送线程（可能阻塞在 REQ recv），再关闭 socket，避免访问已销毁的 socket。
                if (trigger_sender_thread_.joinable()) {
                    trigger_slot_cv_.notify_all();
                    trigger_sender_thread_.join();
                }
                // 停止完成信号发送线程（同 trigger：先 join 再关 socket）。
                if (done_sender_thread_.joinable()) {
                    done_slot_cv_.notify_all();
                    done_sender_thread_.join();
                }
                if (output_rep_socket_) {
                    output_rep_socket_->close();
                    output_rep_socket_.reset();
                }
                if (control_sub_socket_) {
                    control_sub_socket_->close();
                    control_sub_socket_.reset();
                }
                if (control_rep_socket_) {
                    control_rep_socket_->close();
                    control_rep_socket_.reset();
                }
                if (input_event_pub_socket_) {
                    input_event_pub_socket_->close();
                    input_event_pub_socket_.reset();
                }
                if (port_state_pub_socket_) {
                    port_state_pub_socket_->close();
                    port_state_pub_socket_.reset();
                }
                if (trigger_req_socket_) {
                    trigger_req_socket_->close();
                    trigger_req_socket_.reset();
                }
                if (done_req_socket_) {
                    done_req_socket_->close();
                    done_req_socket_.reset();
                }
                context_.reset();
            }

            std::this_thread::sleep_for(std::chrono::milliseconds(500));

            if (!initialize(config_path_, runtime_config_json_path_)) {
                LOG_ERROR(kLogComponent, "[restart] initialize() failed, request_id=" + request_id);
                restart_in_progress_.store(false);
                return;
            }
            if (!start()) {
                LOG_ERROR(kLogComponent, "[restart] start() failed, request_id=" + request_id);
            } else {
                LOG_INFO(kLogComponent, "[restart] completed, request_id=" + request_id);
            }
        } catch (const std::exception& e) {
            LOG_ERROR(kLogComponent, std::string("[restart] exception: ") + e.what() +
                                        ", request_id=" + request_id);
        }
        restart_in_progress_.store(false);
    }).detach();
}

bool GpioServiceManager::syncDatabaseIntoRuntimeConfigOrLog() {
    if (trimWhitespace(config_.database_path).empty()) {
        LOG_INFO(kLogComponent, "[DB] database_path empty, skip DB sync");
        return true;
    }
    std::string msg;
    std::string merged;
    const bool ok =
        syncGpioConfigFromDatabaseToFile(config_.database_path, config_path_, runtime_config_json_path_, msg, &merged);
    if (!merged.empty()) {
        LOG_INFO(kLogComponent, std::string("[DB] merged config JSON:\n") + merged);
    }
    if (ok) {
        config_path_ = runtime_config_json_path_;
        if (!msg.empty()) LOG_INFO(kLogComponent, "[DB] " + msg);
    } else {
        if (!msg.empty()) LOG_WARNING(kLogComponent, "[DB] " + msg);
        if (msg.rfind("GPIO configuration incompatible:", 0) == 0) return false;
    }
    return true;
}

void GpioServiceManager::reloadConfig() {
    if (!ConfigManager::instance().loadFromFile(config_path_)) {
        LOG_WARNING(kLogComponent, "[update] reload config failed: " + config_path_);
        return;
    }
    config_ = ConfigManager::instance().config();
    LOG_INFO(kLogComponent, "[update] config reloaded: " + config_path_);
}

} // namespace GPIOService
