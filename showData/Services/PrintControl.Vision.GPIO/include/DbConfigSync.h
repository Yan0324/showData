#ifndef PRINT_CONTROL_GPIO_DB_CONFIG_SYNC_H
#define PRINT_CONTROL_GPIO_DB_CONFIG_SYNC_H

#include <string>

namespace GPIOService {

/// Sync enabled product gpio_config from main.db into runtime config file.
bool syncGpioConfigFromDatabaseToFile(const std::string& database_path,
                                      const std::string& base_config_path,
                                      const std::string& output_path,
                                      std::string& detail_message,
                                      std::string* merged_json_out = nullptr);

} // namespace GPIOService

#endif
