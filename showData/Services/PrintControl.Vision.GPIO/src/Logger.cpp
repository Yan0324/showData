#include "Logger.h"

#include <cctype>
#include <cstring>
#include <filesystem>
#include <iostream>
#include <sstream>

namespace fs = std::filesystem;

namespace GPIOService {

namespace {

constexpr const char* kFilePrefix = "app-gpio-";
constexpr const char* kFileSuffix = ".log";

int ymdFromTm(const std::tm& t) {
    return (t.tm_year + 1900) * 10000 + (t.tm_mon + 1) * 100 + t.tm_mday;
}

} // namespace

Logger& Logger::instance() {
    static Logger instance_;
    return instance_;
}

void Logger::initialize(const std::string& log_dir, LogLevel min_level, int retention_days) {
    std::lock_guard<std::mutex> lock(init_mutex_);

    log_dir_ = log_dir;
    min_level_ = min_level;
    retention_days_ = retention_days;  // ≤0 表示关闭日志清理，由主控联动统一管理

    try {
        if (!fs::exists(log_dir_)) {
            fs::create_directories(log_dir_);
        }
    } catch (const std::exception& e) {
        std::cerr << "[Logger] Cannot create log directory: " << e.what() << std::endl;
        log_dir_ = ".";
    }

    {
        std::lock_guard<std::mutex> file_lock(file_mutex_);
        ensureLogFileOpened();
        pruneOldLogFiles();
    }

    initialized_ = true;
    last_rollover_ = std::chrono::system_clock::now();

    info("Logger", "Logging initialized, directory: " + log_dir_ + ", file: " + log_file_path_);
}

void Logger::setMinLevel(LogLevel level) {
    min_level_ = level;
}

LogLevel Logger::getMinLevel() const {
    return min_level_;
}

void Logger::setPattern(const std::string& pattern) {
    pattern_ = pattern;
}

void Logger::log(LogLevel level, const std::string& component, const std::string& message) {
    if (level < min_level_) {
        return;
    }

    std::lock_guard<std::mutex> lock(file_mutex_);

    auto now = std::chrono::system_clock::now();
    auto now_time_t = std::chrono::system_clock::to_time_t(now);
    auto last_time_t = std::chrono::system_clock::to_time_t(last_rollover_);

    std::tm now_tm{};
    std::tm last_tm{};
#ifdef _WIN32
    localtime_s(&now_tm, &now_time_t);
    localtime_s(&last_tm, &last_time_t);
#else
    localtime_r(&now_time_t, &now_tm);
    localtime_r(&last_time_t, &last_tm);
#endif

    if (now_tm.tm_yday != last_tm.tm_yday || now_tm.tm_year != last_tm.tm_year) {
        ensureLogFileOpened();
        pruneOldLogFiles();
        last_rollover_ = now;
    }

    std::string formatted = formatMessage(level, component, message);

    if (log_file_.is_open()) {
        log_file_ << formatted << std::endl;
        log_file_.flush();
    }

    std::cout << formatted << std::endl;
}

void Logger::log(LogLevel level, const std::string& component, const std::string& message,
                 const std::exception& e) {
    std::ostringstream oss;
    oss << message << "\nException: " << e.what();
    log(level, component, oss.str());
}

void Logger::trace(const std::string& component, const std::string& message) {
    log(LogLevel::Trace, component, message);
}

void Logger::debug(const std::string& component, const std::string& message) {
    log(LogLevel::Debug, component, message);
}

void Logger::info(const std::string& component, const std::string& message) {
    log(LogLevel::Info, component, message);
}

void Logger::warning(const std::string& component, const std::string& message) {
    log(LogLevel::Warning, component, message);
}

void Logger::error(const std::string& component, const std::string& message) {
    log(LogLevel::Error, component, message);
}

void Logger::fatal(const std::string& component, const std::string& message) {
    log(LogLevel::Fatal, component, message);
}

void Logger::shutdown() {
    std::lock_guard<std::mutex> lock(file_mutex_);
    if (log_file_.is_open()) {
        log_file_ << formatTimestamp() << " [INF] [Logger] Logging shutdown" << std::endl;
        log_file_.flush();
        log_file_.close();
    }
    initialized_ = false;
}

int Logger::todayMinusDaysYmd(int days_back) {
    auto now = std::chrono::system_clock::now();
    auto tt = std::chrono::system_clock::to_time_t(now);
    std::tm tm_local{};
#ifdef _WIN32
    localtime_s(&tm_local, &tt);
#else
    localtime_r(&tt, &tm_local);
#endif
    tm_local.tm_mday -= days_back;
    std::mktime(&tm_local);
    return ymdFromTm(tm_local);
}

bool Logger::parseLogFileYmd(const std::string& filename, int& ymd) {
    const std::string pre(kFilePrefix);
    if (filename.size() < pre.size() + 8 + std::strlen(kFileSuffix)) {
        return false;
    }
    if (filename.rfind(pre, 0) != 0) {
        return false;
    }
    if (filename.compare(filename.size() - std::strlen(kFileSuffix), std::strlen(kFileSuffix), kFileSuffix) != 0) {
        return false;
    }
    std::string mid = filename.substr(pre.size(), 8);
    for (char c : mid) {
        if (!std::isdigit(static_cast<unsigned char>(c))) {
            return false;
        }
    }
    ymd = std::stoi(mid);
    return true;
}

void Logger::pruneOldLogFiles() {
    if (retention_days_ <= 0) return;  // 0=由主控联动清理，本服务不再清理
    if (log_dir_.empty()) {
        return;
    }
    const int min_kept_ymd = todayMinusDaysYmd(retention_days_ - 1);
    try {
        for (const auto& entry : fs::directory_iterator(log_dir_)) {
            if (!entry.is_regular_file()) {
                continue;
            }
            int ymd = 0;
            if (!parseLogFileYmd(entry.path().filename().string(), ymd)) {
                continue;
            }
            if (ymd < min_kept_ymd) {
                std::error_code ec;
                fs::remove(entry.path(), ec);
            }
        }
    } catch (const std::exception& e) {
        std::cerr << "[Logger] Prune failed: " << e.what() << std::endl;
    }
}

void Logger::ensureLogFileOpened() {
    if (log_file_.is_open()) {
        log_file_.close();
    }

    auto now = std::chrono::system_clock::now();
    auto now_time_t = std::chrono::system_clock::to_time_t(now);
    std::tm tm_now{};
#ifdef _WIN32
    localtime_s(&tm_now, &now_time_t);
#else
    localtime_r(&now_time_t, &tm_now);
#endif

    std::ostringstream oss;
    oss << log_dir_ << "/" << kFilePrefix << std::put_time(&tm_now, "%Y%m%d") << kFileSuffix;
    log_file_path_ = oss.str();

    log_file_.open(log_file_path_, std::ios::app | std::ios::binary);
    if (!log_file_.is_open()) {
        std::cerr << "[Logger] Cannot open log file: " << log_file_path_ << std::endl;
    }
}

std::string Logger::formatTimestamp() {
    auto now = std::chrono::system_clock::now();
    auto now_time_t = std::chrono::system_clock::to_time_t(now);
    auto ms =
        std::chrono::duration_cast<std::chrono::milliseconds>(now.time_since_epoch()).count() % 1000;

    std::tm tm_now{};
#ifdef _WIN32
    localtime_s(&tm_now, &now_time_t);
#else
    localtime_r(&now_time_t, &tm_now);
#endif

    std::ostringstream oss;
    oss << std::put_time(&tm_now, "%Y-%m-%d %H:%M:%S") << "." << std::setfill('0') << std::setw(3) << ms;
    return oss.str();
}

std::string Logger::levelToString(LogLevel level) {
    switch (level) {
        case LogLevel::Trace:
            return "TRC";
        case LogLevel::Debug:
            return "DBG";
        case LogLevel::Info:
            return "INF";
        case LogLevel::Warning:
            return "WRN";
        case LogLevel::Error:
            return "ERR";
        case LogLevel::Fatal:
            return "FTL";
        default:
            return "UNK";
    }
}

std::string Logger::formatMessage(LogLevel level, const std::string& component,
                                  const std::string& message) {
    std::string result = pattern_;
    std::string timestamp = formatTimestamp();
    std::string level_str = levelToString(level);

    size_t pos;
    while ((pos = result.find("{timestamp}")) != std::string::npos) {
        result.replace(pos, 11, timestamp);
    }
    while ((pos = result.find("{level}")) != std::string::npos) {
        result.replace(pos, 7, level_str);
    }
    while ((pos = result.find("{component}")) != std::string::npos) {
        result.replace(pos, 11, component);
    }
    while ((pos = result.find("{message}")) != std::string::npos) {
        result.replace(pos, 9, message);
    }

    return result;
}

} // namespace GPIOService

