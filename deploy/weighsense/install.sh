#!/usr/bin/env bash
# 称重传感器精度验证（WeighSense）插件安装脚本
# 用法：sudo bash install.sh
#
# 安装位置：/home/qt/win/weighing-verification
# 主程序会自动扫描 /home/qt/win/*/start.sh + readme.txt 并显示为“其他程序”卡片。
set -euo pipefail

SOURCE_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
TARGET_USER="${TARGET_USER:-qt}"
WIN_ROOT="${WIN_ROOT:-/home/qt/win}"
PLUGIN_DIR_NAME="${PLUGIN_DIR_NAME:-weighing-verification}"
APP_NAME="showData"
APP_SUBDIR="WeighSense"

fail() {
    printf 'WeighSense install: %s\n' "$*" >&2
    exit 1
}

[[ "$(uname -s)" == Linux ]] || fail 'Run this installer on the Linux device.'
[[ "$EUID" -eq 0 ]] || fail 'Run with sudo bash install.sh.'
[[ "$(uname -m)" == x86_64 ]] || fail "This package is linux-x64, current arch: $(uname -m)"
id "$TARGET_USER" >/dev/null 2>&1 || fail "User does not exist: $TARGET_USER"
TARGET_GROUP="$(id -gn "$TARGET_USER")"

# 安装清单：脚本、卡片元数据、自包含发布文件。
# appsettings.json/standards.json 允许缺失：脚本会从旧布局迁移，或写入内置默认配置。
for required in install.sh start.sh readme.txt; do
    [[ -f "$SOURCE_DIR/$required" ]] || fail "Missing package file: $required"
done
for required in \
    "$APP_NAME" \
    "$APP_NAME.dll" \
    "$APP_NAME.deps.json" \
    "$APP_NAME.runtimeconfig.json" \
    libhostfxr.so \
    libhostpolicy.so \
    libcoreclr.so; do
    [[ -f "$SOURCE_DIR/$APP_SUBDIR/$required" ]] || fail "Missing publish file: $APP_SUBDIR/$required"
done

TARGET_DIR="$(realpath -m -- "$WIN_ROOT/$PLUGIN_DIR_NAME")"

collect_running_pids() {
    local app_bin="$TARGET_DIR/$APP_SUBDIR/$APP_NAME"
    local canonical pid exe cmdline
    canonical="$(readlink -f "$app_bin" 2>/dev/null || echo "$app_bin")"

    for pid_dir in /proc/[0-9]*; do
        [[ -d "$pid_dir" ]] || continue
        pid="${pid_dir#/proc/}"
        [[ "$pid" =~ ^[0-9]+$ ]] || continue
        [[ "$pid" == "$$" ]] && continue

        if [[ -r "$pid_dir/exe" ]]; then
            exe="$(readlink -f "$pid_dir/exe" 2>/dev/null)" || exe=""
            [[ -n "$exe" && "$exe" == "$canonical" ]] && { echo "$pid"; continue; }
        fi
        if [[ -r "$pid_dir/cmdline" ]]; then
            cmdline="$(tr '\0' ' ' <"$pid_dir/cmdline" 2>/dev/null || true)"
            [[ "$cmdline" == *"$app_bin"* ]] && echo "$pid"
        fi
    done
}

stop_running_instance() {
    local -a pids
    mapfile -t pids < <(collect_running_pids)
    if ((${#pids[@]} == 0)); then
        printf 'No running WeighSense instance.\n'
        return 0
    fi

    printf 'Stopping running WeighSense instance (pid: %s)\n' "${pids[*]}"
    kill "${pids[@]}" 2>/dev/null || true

    local i
    for ((i = 0; i < 40; i++)); do
        mapfile -t pids < <(collect_running_pids)
        ((${#pids[@]} == 0)) && { printf 'Instance stopped.\n'; return 0; }
        sleep 0.05
    done

    mapfile -t pids < <(collect_running_pids)
    if ((${#pids[@]} > 0)); then
        printf 'Instance ignored SIGTERM; sending SIGKILL (pid: %s)\n' "${pids[*]}"
        kill -9 "${pids[@]}" 2>/dev/null || true
        sleep 0.5
    fi
    printf 'Instance stopped.\n'
}

stop_running_start_sh() {
    local script="$TARGET_DIR/start.sh"
    local pid cmdline
    for pid_dir in /proc/[0-9]*; do
        [[ -r "$pid_dir/cmdline" ]] || continue
        pid="${pid_dir#/proc/}"
        [[ "$pid" =~ ^[0-9]+$ ]] || continue
        cmdline="$(tr '\0' ' ' <"$pid_dir/cmdline" 2>/dev/null || true)"
        [[ "$cmdline" == *"$script"* ]] || continue
        printf 'Stopping launcher process (pid: %s)\n' "$pid"
        kill "$pid" 2>/dev/null || true
    done
    return 0
}

write_default_config() {
    local name="$1"
    local dest="$2"
    case "$name" in
        appsettings.json)
            cat >"$dest" <<'JSON'
{
  "sensor": {
    "mode": "ModbusRtu",
    "sensorName": "称重传感器",
    "capacityMg": 2000000,
    "resolutionMg": 1000,
    "portName": "/dev/ttyUSB0",
    "baudRate": 9600,
    "dataBits": 8,
    "parity": "None",
    "stopBits": "One",
    "slaveId": 1,
    "readTimeoutMs": 500,
    "startAddress": 80,
    "registerCount": 2,
    "dataType": "Int32",
    "wordOrder": "HighLow",
    "scale": 1000.0,
    "pollIntervalMs": 20
  },
  "trigger": {
    "mode": "Gpio",
    "bindEndpoint": "tcp://*:5570",
    "pinName": "I1"
  },
  "storage": {
    "databasePath": "",
    "retentionDays": 1095
  }
}
JSON
            ;;
        standards.json)
            cat >"$dest" <<'JSON'
{
  "schemaVersion": 1,
  "criteria": {
    "sigmaLimitG": 0.02,
    "rangeLimitG": 0.05,
    "minSamples": 30,
    "emptyDetectMs": 3000,
    "stableBandMg": 20,
    "stableWindowMs": 200,
    "holdAfterStableMs": 200,
    "slopeLimitMgS": 50,
    "maxMeasureMs": 5000,
    "startWeightMg": 500
  },
  "standards": [
    { "id": "P1", "name": "产品 A", "nominalG": 5, "toleranceG": 0.1, "repeatCount": 1, "enabled": true },
    { "id": "P2", "name": "产品 B", "nominalG": 10, "toleranceG": 0.2, "repeatCount": 1, "enabled": true },
    { "id": "P3", "name": "产品 C", "nominalG": 100, "toleranceG": 0.5, "repeatCount": 1, "enabled": true }
  ]
}
JSON
            ;;
        *)
            fail "Unknown config file: $name"
            ;;
    esac
}

stop_running_start_sh
stop_running_instance

APP_ROOT="$TARGET_DIR/$APP_SUBDIR"
CONFIG_FILES=(appsettings.json standards.json)
CONFIG_BACKUP=""

if [[ "$SOURCE_DIR" != "$TARGET_DIR" ]]; then
    CONFIG_BACKUP="$(mktemp -d /tmp/weighsense-config.XXXXXX)"
    for cfg in "${CONFIG_FILES[@]}"; do
        backup_source=""
        for candidate in \
            "$APP_ROOT/$cfg" \
            "$APP_ROOT/Modules/WeighSense/$cfg" \
            "$TARGET_DIR/config/$cfg" \
            "$TARGET_DIR/defaults/$cfg"; do
            if [[ -f "$candidate" ]]; then
                backup_source="$candidate"
                break
            fi
        done
        if [[ -n "$backup_source" ]]; then
            cp -a -- "$backup_source" "$CONFIG_BACKUP/$cfg"
            printf 'Preserving existing config: %s\n' "$backup_source"
        fi
    done
fi

if [[ "$SOURCE_DIR" != "$TARGET_DIR" ]]; then
    case "$TARGET_DIR/" in
        "$SOURCE_DIR/"*) fail 'Destination must not be inside the source directory.' ;;
    esac
    case "$SOURCE_DIR/" in
        "$TARGET_DIR/"*) fail 'Destination must not be a parent of the source directory.' ;;
    esac

    printf 'Copying WeighSense to %s\n' "$TARGET_DIR"
    mkdir -p -- "$TARGET_DIR"
    cp -a -- "$SOURCE_DIR/." "$TARGET_DIR/"
else
    printf 'Already deployed at %s; updating permissions.\n' "$TARGET_DIR"
fi

if [[ -d "$CONFIG_BACKUP" ]]; then
    for cfg in "${CONFIG_FILES[@]}"; do
        if [[ -f "$CONFIG_BACKUP/$cfg" ]]; then
            cp -a -- "$CONFIG_BACKUP/$cfg" "$APP_ROOT/$cfg"
        fi
    done
    rm -rf -- "$CONFIG_BACKUP"
    printf 'Existing config restored.\n'
fi

# 兼容旧的 Modules/WeighSense、顶层 config/、defaults/ 布局；都没有则写内置默认值。
for cfg in "${CONFIG_FILES[@]}"; do
    [[ -f "$APP_ROOT/$cfg" ]] && continue
    for old in \
        "$APP_ROOT/Modules/WeighSense/$cfg" \
        "$TARGET_DIR/config/$cfg" \
        "$TARGET_DIR/defaults/$cfg"; do
        if [[ -f "$old" ]]; then
            cp -- "$old" "$APP_ROOT/$cfg"
            printf 'Migrated config: %s -> %s\n' "$old" "$APP_ROOT/$cfg"
            break
        fi
    done
    if [[ ! -f "$APP_ROOT/$cfg" ]]; then
        write_default_config "$cfg" "$APP_ROOT/$cfg"
        printf 'Created default config: %s\n' "$APP_ROOT/$cfg"
    fi
done

mkdir -p -- "$APP_ROOT/data"

# Windows 上编辑过的脚本可能带 CRLF，统一修正。
for script in start.sh install.sh; do
    sed -i 's/\r$//' "$TARGET_DIR/$script"
    chmod 755 -- "$TARGET_DIR/$script"
done
chmod 755 -- "$TARGET_DIR/$APP_SUBDIR/$APP_NAME"
chown -R -- "$TARGET_USER:$TARGET_GROUP" "$TARGET_DIR"
chmod -R u+rwX -- "$TARGET_DIR"

# 中文字体检查（不自动安装，避免离线设备误操作）
if command -v fc-list >/dev/null 2>&1; then
    zh_fonts="$(fc-list :lang=zh 2>/dev/null | wc -l)"
    if [[ "${zh_fonts}" -eq 0 ]]; then
        printf 'Warning: no Chinese font detected. Install fonts-noto-cjk if the UI shows boxes.\n' >&2
    fi
else
    printf 'Warning: fontconfig not found; Chinese UI may show boxes.\n' >&2
fi

printf 'WeighSense installed: %s\n' "$TARGET_DIR"
printf 'Open the main application UI: 其他程序 -> 称重传感器精度验证\n'
printf 'Config: %s/appsettings.json\n' "$APP_ROOT"
printf 'Check PLC IP/trigger settings before production use.\n'
