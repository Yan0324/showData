#ifndef GPIO_SERVICE_LOGGER_H
#define GPIO_SERVICE_LOGGER_H

#include <chrono>
#include <ctime>
#include <exception>
#include <fstream>
#include <iomanip>
#include <mutex>
#include <string>

namespace GPIOService {

enum class LogLevel {
    Trace = 0,
    Debug = 1,
    Info = 2,
    Warning = 3,
    Error = 4,
    Fatal = 5
};

class Logger {
public:
    static Logger& instance();

    /// Creates log directory if needed, opens today's log file (creates if absent),
    /// prunes app-gpio-*.log older than retention window.
    void initialize(const std::string& log_dir, LogLevel min_level = LogLevel::Debug,
                    int retention_days = 0);

    void setMinLevel(LogLevel level);
    LogLevel getMinLevel() const;

    void setPattern(const std::string& pattern);

    void log(LogLevel level, const std::string& component, const std::string& message);
    void log(LogLevel level, const std::string& component, const std::string& message,
             const std::exception& e);

    void trace(const std::string& component, const std::string& message);
    void debug(const std::string& component, const std::string& message);
    void info(const std::string& component, const std::string& message);
    void warning(const std::string& component, const std::string& message);
    void error(const std::string& component, const std::string& message);
    void fatal(const std::string& component, const std::string& message);

    void shutdown();

    Logger(const Logger&) = delete;
    Logger& operator=(const Logger&) = delete;

private:
    Logger() = default;
    ~Logger() = default;

    void ensureLogFileOpened();
    void pruneOldLogFiles();
    static int todayMinusDaysYmd(int days_back);
    static bool parseLogFileYmd(const std::string& filename, int& ymd);
    std::string formatTimestamp();
    std::string levelToString(LogLevel level);
    std::string formatMessage(LogLevel level, const std::string& component, const std::string& message);

private:
    std::string log_dir_ = "/home/qt/logs/gpio";
    std::string log_file_path_;
    std::ofstream log_file_;
    std::mutex file_mutex_;
    std::mutex init_mutex_;
    LogLevel min_level_ = LogLevel::Debug;
    std::string pattern_ = "[{timestamp} {level}] [{component}] {message}";
    bool initialized_ = false;
    std::chrono::system_clock::time_point last_rollover_;
    int retention_days_ = 7;
};

#define LOG_TRACE(component, msg) GPIOService::Logger::instance().trace(component, msg)
#define LOG_DEBUG(component, msg) GPIOService::Logger::instance().debug(component, msg)
#define LOG_INFO(component, msg) GPIOService::Logger::instance().info(component, msg)
#define LOG_WARNING(component, msg) GPIOService::Logger::instance().warning(component, msg)
#define LOG_ERROR(component, msg) GPIOService::Logger::instance().error(component, msg)
#define LOG_FATAL(component, msg) GPIOService::Logger::instance().fatal(component, msg)

} // namespace GPIOService

#endif // GPIO_SERVICE_LOGGER_H

