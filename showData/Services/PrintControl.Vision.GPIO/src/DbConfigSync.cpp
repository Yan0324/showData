#include "DbConfigSync.h"
#include "IoConfigProjection.h"

#include <cctype>
#include <cerrno>
#include <cstring>
#include <filesystem>
#include <fstream>

#include <nlohmann/json.hpp>
#include <sqlite3.h>

namespace fs = std::filesystem;
using json = nlohmann::json;

namespace GPIOService {

namespace {

std::string trimWhitespace(const std::string& s) {
    size_t a = 0;
    while (a < s.size() && std::isspace(static_cast<unsigned char>(s[a]))) ++a;
    if (a == s.size()) return "";
    size_t b = s.size() - 1;
    while (b > a && std::isspace(static_cast<unsigned char>(s[b]))) --b;
    return s.substr(a, b - a + 1);
}

bool writeAtomic(const fs::path& dest, const std::string& content, std::string& err_out) {
    err_out.clear();
    fs::path tmp = dest;
    tmp += ".tmp";
    {
        errno = 0;
        std::ofstream out(tmp, std::ios::out | std::ios::trunc | std::ios::binary);
        if (!out) {
            err_out = "open temp file failed: " + tmp.string();
            if (errno != 0) {
                err_out += " (";
                err_out += std::strerror(errno);
                err_out += ")";
            }
            return false;
        }
        out << content;
        out.flush();
        if (!out) {
            err_out = "write temp file failed: " + tmp.string();
            fs::remove(tmp);
            return false;
        }
    }

    std::error_code ec;
    fs::rename(tmp, dest, ec);
    if (ec) {
        err_out = "rename temp to target failed: " + ec.message() + "; tmp=" + tmp.string() +
                  ", dest=" + dest.string();
        fs::remove(tmp);
        return false;
    }
    return true;
}

} // namespace

bool syncGpioConfigFromDatabaseToFile(const std::string& database_path,
                                      const std::string& base_config_path,
                                      const std::string& output_path,
                                      std::string& detail_message,
                                      std::string* merged_json_out) {
    detail_message.clear();

    if (trimWhitespace(database_path).empty()) {
        detail_message = "skip sync: database_path empty";
        return false;
    }
    if (!fs::exists(database_path)) {
        detail_message = "skip sync: database file not found: " + database_path;
        return false;
    }

    sqlite3* db = nullptr;
    if (sqlite3_open_v2(database_path.c_str(), &db, SQLITE_OPEN_READONLY, nullptr) != SQLITE_OK || !db) {
        detail_message = std::string("sqlite open failed: ") + (db ? sqlite3_errmsg(db) : "null");
        if (db) sqlite3_close(db);
        return false;
    }

    const char* sql = R"(SELECT gpio_config FROM "product" WHERE enabled==1)";
    sqlite3_stmt* stmt = nullptr;
    if (sqlite3_prepare_v2(db, sql, -1, &stmt, nullptr) != SQLITE_OK) {
        detail_message = std::string("prepare failed: ") + sqlite3_errmsg(db);
        sqlite3_close(db);
        return false;
    }

    int step = sqlite3_step(stmt);
    if (step != SQLITE_ROW) {
        detail_message = "no row for enabled product (gpio_config)";
        sqlite3_finalize(stmt);
        sqlite3_close(db);
        return false;
    }

    const unsigned char* text = sqlite3_column_text(stmt, 0);
    if (!text) {
        detail_message = "gpio_config is NULL";
        sqlite3_finalize(stmt);
        sqlite3_close(db);
        return false;
    }

    std::string raw(reinterpret_cast<const char*>(text));
    sqlite3_finalize(stmt);
    sqlite3_close(db);

    raw = trimWhitespace(raw);
    if (raw.empty()) {
        detail_message = "gpio_config empty string";
        return false;
    }

    json dbj;
    try {
        dbj = json::parse(raw);
    } catch (const std::exception& e) {
        detail_message = std::string("gpio_config JSON parse failed: ") + e.what();
        return false;
    }

    if (!dbj.is_object()) {
        detail_message = "gpio_config must be a JSON object";
        return false;
    }
    if (dbj.empty()) {
        detail_message = "gpio_config is empty object {}";
        return false;
    }

    try {
        projectGpioConfig(dbj);
    } catch (const std::exception& ex) {
        detail_message = std::string("GPIO configuration incompatible: ") + ex.what();
        return false;
    }
    // GPIO uses product.gpio_config as single source of truth.
    // Always overwrite runtime config.json directly from DB payload.
    (void)base_config_path;
    std::string dumped = dbj.dump(4);
    if (merged_json_out) {
        *merged_json_out = dumped;
    }

    fs::path out(output_path);
    if (out.has_parent_path() && !out.parent_path().empty()) {
        std::error_code ec;
        fs::create_directories(out.parent_path(), ec);
        if (ec) {
            detail_message =
                "create_directories failed for " + out.parent_path().string() + ": " + ec.message();
            return false;
        }
    }

    std::string write_err;
    if (!writeAtomic(out, dumped, write_err)) {
        detail_message = "failed to write " + output_path + ": " + write_err;
        return false;
    }

    detail_message = "synced gpio_config from DB to " + output_path;
    return true;
}

} // namespace GPIOService
