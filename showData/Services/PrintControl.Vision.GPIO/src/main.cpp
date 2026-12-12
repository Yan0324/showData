#include "GpioService.h"
#include "DbConfigSync.h"
#include "IoConfigProjection.h"
#include "Logger.h"

#include <algorithm>
#include <filesystem>
#include <iostream>
#include <string>

namespace {
void printUsage(const char* prog) {
    std::cout << "Usage: " << prog << " [options]\n"
              << "Options:\n"
              << "  -c, --config <path>  Config file path\n"
              << "  --capabilities       Show supported shared IO configuration\n"
              << "  -h, --help           Show help\n";
}

GPIOService::LogLevel parseLogLevel(const std::string& level_raw) {
    std::string level = level_raw;
    std::transform(level.begin(), level.end(), level.begin(), [](unsigned char c) {
        return static_cast<char>(std::tolower(c));
    });
    if (level == "trace") return GPIOService::LogLevel::Trace;
    if (level == "debug") return GPIOService::LogLevel::Debug;
    if (level == "info" || level == "information") return GPIOService::LogLevel::Info;
    if (level == "warn" || level == "warning") return GPIOService::LogLevel::Warning;
    if (level == "error") return GPIOService::LogLevel::Error;
    if (level == "fatal") return GPIOService::LogLevel::Fatal;
    return GPIOService::LogLevel::Debug;
}

void logLoadedConfigSummary(const GPIOService::AppConfig& cfg, const std::string& source_path) {
    std::cout << "[CFG] loaded_from=" << source_path
              << ", gpio_chip=" << cfg.gpio_chip
              << ", chipset=" << cfg.chipset
              << ", input_mode=" << cfg.input_mode
              << ", inputs=" << cfg.inputs.size()
              << ", outputs=" << cfg.outputs.size()
              << ", output_cmd_endpoint=" << cfg.zmq.output_command_bind_endpoint
              << ", trigger_req_endpoint=" << cfg.zmq.trigger_request_endpoint
              << ", debounce_ms=" << cfg.polling.debounce_ms
              << std::endl;

    for (const auto& pin : cfg.inputs) {
        std::cout << "[CFG][IN] line=" << pin.line
                  << ", name=" << pin.name
                  << ", rising=" << (pin.trigger_on_rising ? "true" : "false")
                  << ", falling=" << (pin.trigger_on_falling ? "true" : "false")
                  << ", event_delay_ms=" << pin.event_delay_ms
                  << std::endl;
    }
    for (const auto& pin : cfg.outputs) {
        std::cout << "[CFG][OUT] line=" << pin.line
                  << ", name=" << pin.name
                  << ", active_high=" << (pin.active_high ? "true" : "false")
                  << ", default_on=" << (pin.default_on ? "true" : "false")
                  << ", command_delay_ms=" << pin.command_delay_ms
                  << ", hold_ms=" << pin.hold_ms
                  << std::endl;
    }
}
}

int main(int argc, char* argv[]) {
    std::string exe_path = argv[0];
    std::string exe_dir = exe_path.substr(0, exe_path.find_last_of("/\\"));
    if (exe_dir.empty()) exe_dir = ".";

    std::string config_path = exe_dir + "/config.json";
    if (!std::filesystem::exists(config_path)) {
        config_path = "config/gpio_service.json";
    }

    for (int i = 1; i < argc; ++i) {
        const std::string arg = argv[i];
        if (arg == "--capabilities") {
            std::cout << GPIOService::gpioConfigCapabilities().dump() << std::endl;
            return 0;
        }
        if (arg == "-h" || arg == "--help") {
            printUsage(argv[0]);
            return 0;
        }
        if ((arg == "-c" || arg == "--config") && i + 1 < argc) {
            config_path = argv[++i];
            continue;
        }
        std::cerr << "Unknown option: " << arg << std::endl;
        printUsage(argv[0]);
        return 1;
    }

    const std::string runtime_config_json = exe_dir + "/config.json";
    // 预载芯片组预设（defaults/chipset_presets 段）：
    // DB 同步的运行时配置（runtime_config_json）不含 presets 段，
    // 必须先从此处加载，chipset 字段才能展开/应用 input_mode。
    GPIOService::ConfigManager::instance().loadPresetsFromFile("config/gpio_service.json");
    if (GPIOService::ConfigManager::instance().loadFromFile(config_path)) {
        const auto& bootstrap_cfg = GPIOService::ConfigManager::instance().config();
        std::string db_msg;
        std::string merged_from_db;
        const bool db_written = GPIOService::syncGpioConfigFromDatabaseToFile(
            bootstrap_cfg.database_path, config_path, runtime_config_json, db_msg, &merged_from_db);
        if (db_written) {
            config_path = runtime_config_json;
            std::cout << "[DB] gpio config synced: " << db_msg
                      << ", db_path=" << bootstrap_cfg.database_path
                      << ", runtime_config=" << runtime_config_json
                      << std::endl;
            if (!merged_from_db.empty()) {
                std::cout << "[DB] merged config JSON:\n" << merged_from_db << std::endl;
            }
        } else {
            std::cout << "[DB] gpio config sync skipped/failed: " << db_msg
                      << ", db_path=" << bootstrap_cfg.database_path
                      << ", runtime_config=" << runtime_config_json
                      << std::endl;
        }
    } else {
        std::cerr << "[DB] bootstrap config load failed, skip db sync." << std::endl;
    }

    // Read config once for logger bootstrap (service will still load config as before).
    std::string log_dir = "/home/qt/logs/gpio";
    GPIOService::LogLevel log_level = GPIOService::LogLevel::Debug;
    int retention_days = 0;
    if (GPIOService::ConfigManager::instance().loadFromFile(config_path)) {
        const auto& cfg = GPIOService::ConfigManager::instance().config();
        log_dir = cfg.logging.dir;
        log_level = parseLogLevel(cfg.logging.level);
        // 直接取配置值（0 = 关闭日志清理，由主控联动统一管理）
        retention_days = cfg.logging.retention_days;
        logLoadedConfigSummary(cfg, config_path);
    } else {
        std::cerr << "Logger bootstrap config load failed, fallback to defaults." << std::endl;
    }

    // Initialize file logging so init/start errors are captured.
    GPIOService::Logger::instance().initialize(log_dir, log_level, retention_days);

    GPIOService::GpioServiceManager service;
    if (!service.initialize(config_path, runtime_config_json)) {
        std::cerr << "Failed to initialize GPIO service" << std::endl;
        return 1;
    }
    if (!service.start()) {
        std::cerr << "Failed to start GPIO service" << std::endl;
        return 1;
    }

    service.waitForShutdown();
    service.stop();
    GPIOService::Logger::instance().shutdown();
    return 0;
}
