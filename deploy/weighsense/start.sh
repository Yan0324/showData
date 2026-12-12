#!/usr/bin/env bash
# WeighSense 启动壳（由主程序的“其他程序”卡片调用，也可手工执行）
#
# 行为：
#   1. 切到本程序自己的工作区（默认 4；主程序 1，自动供料 3）；
#   2. 主程序继续留在工作区 1，不停；
#   3. 程序退出后，EXIT trap 把前台切回主程序工作区；
#   4. 重复启动时只切工作区，不会起第二个实例。
set -euo pipefail

PLUGIN_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
LOG_FILE="${PLUGIN_DIR}/start.log"
APP_DIR="$PLUGIN_DIR/WeighSense"
APP="$APP_DIR/showData"
APP_ID="showData"
CONFIG_DIR="$APP_DIR"
DATA_DIR="$APP_DIR/data"

MAIN_WS="${MAIN_WS:-1}"
WEIGHSENSE_WS="${WEIGHSENSE_WS:-4}"
POLL_INTERVAL=0.05
WINDOW_WAIT_TICKS=100

mkdir -p "$CONFIG_DIR" "$DATA_DIR"
mkdir -p "$(dirname -- "${LOG_FILE}")"
touch "${LOG_FILE}"

log() {
    printf '%s [weighsense] %s\n' "$(date '+%Y-%m-%d %H:%M:%S')" "$*" >>"${LOG_FILE}" 2>&1
}

log_session_header() {
    {
        echo "========== weighsense $(date '+%Y-%m-%d %H:%M:%S') =========="
        echo "script_pid=$$ ppid=$PPID user=$(whoami 2>/dev/null || echo unknown)"
        echo "app=$APP"
        echo "display=${DISPLAY:-<empty>} wayland=${WAYLAND_DISPLAY:-<empty>} xdg_runtime=${XDG_RUNTIME_DIR:-<empty>}"
        echo "swaysock=${SWAYSOCK:-<empty>} swaymsg=$(command -v swaymsg 2>/dev/null || echo not-found)"
        echo "main_ws=${MAIN_WS} weighsense_ws=${WEIGHSENSE_WS}"
        echo "script_args=$*"
    } >>"${LOG_FILE}" 2>&1
}

has_sway() { command -v swaymsg >/dev/null 2>&1; }

sway_cmd() {
    if command -v sway-kiosk-msg >/dev/null 2>&1; then
        echo sway-kiosk-msg
    elif command -v swaymsg >/dev/null 2>&1; then
        echo swaymsg
    fi
}

focus_workspace() {
    local ws="$1"
    local cmd
    cmd="$(sway_cmd)" || true
    if [[ -z "${cmd:-}" ]]; then
        log "sway: swaymsg not found, skip workspace ${ws}"
        return 1
    fi
    log "sway: ${cmd} workspace number ${ws}"
    "$cmd" workspace number "${ws}" >>"${LOG_FILE}" 2>&1 || true
    return 0
}

focus_main_workspace() { focus_workspace "${MAIN_WS}"; }
focus_weighsense_workspace() { focus_workspace "${WEIGHSENSE_WS}"; }

fullscreen_window() {
    has_sway || return 0
    swaymsg '[class="'"${APP_ID}"'"]' fullscreen enable >/dev/null 2>&1 || true
    swaymsg '[app_id="'"${APP_ID}"'"]' fullscreen enable >/dev/null 2>&1 || true
    return 0
}

wait_window() {
    has_sway || return 0
    local i tree
    for ((i = 0; i < WINDOW_WAIT_TICKS; i++)); do
        tree="$(swaymsg -t get_tree 2>/dev/null || true)"
        if [[ "$tree" == *"\"${APP_ID}\""* || "$tree" == *"称重传感器精度验证系统"* ]]; then
            return 0
        fi
        sleep "${POLL_INTERVAL}"
    done
    return 1
}

# 只认本程序可执行文件本身，避免 pgrep -f 误伤包装脚本。
is_app_running() {
    local pid_dir pid exe argv0
    local app_bin_name
    app_bin_name="$(basename -- "$APP")"

    for pid_dir in /proc/[0-9]*; do
        [[ -d "$pid_dir" ]] || continue
        pid="${pid_dir#/proc/}"
        [[ "$pid" =~ ^[0-9]+$ ]] || continue
        [[ "$pid" == "$$" || "$pid" == "$PPID" ]] && continue

        if [[ -r "$pid_dir/exe" ]]; then
            exe="$(readlink -f "$pid_dir/exe" 2>/dev/null)" || exe=""
            [[ -n "$exe" && "$exe" == "$APP" ]] && { echo "$pid"; return 0; }
        fi
        if [[ -r "$pid_dir/cmdline" ]]; then
            argv0="$(tr '\0' '\n' <"$pid_dir/cmdline" 2>/dev/null | head -n 1)"
            [[ "$argv0" == "$APP" || "${argv0##*/}" == "$app_bin_name" ]] && { echo "$pid"; return 0; }
        fi
    done

    return 1
}

if [[ ! -f "$APP" ]]; then
    printf 'WeighSense executable not found: %s\n' "$APP" >&2
    log "error: executable not found: ${APP}"
    exit 1
fi
[[ -x "$APP" ]] || chmod u+x -- "$APP" 2>/dev/null || true

log_session_header "$@"

if existing_pid="$(is_app_running)"; then
    log "already running (pid=${existing_pid}), focus workspace ${WEIGHSENSE_WS} and exit"
    printf 'WeighSense is already running (pid %s); switching to its workspace.\n' "${existing_pid}"
    focus_weighsense_workspace || true
    exit 0
fi

trap 'focus_main_workspace || log "sway: return to main workspace failed"' EXIT
focus_weighsense_workspace || true

cd -- "$APP_DIR"

RESTART_EXIT_CODE=77
while :; do
    env -u LD_LIBRARY_PATH -u LD_PRELOAD \
        WEIGHSENSE_CONFIG_DIR="$CONFIG_DIR" \
        WEIGHSENSE_DATA_DIR="$DATA_DIR" \
        "$APP" "$@" >>"${LOG_FILE}" 2>&1 &
    pid=$!
    log "phase: started pid=${pid}"

    if wait_window; then
        log "phase: window mapped"
        fullscreen_window
    else
        log "phase: window not detected within $((WINDOW_WAIT_TICKS * 50))ms"
    fi

    rc=0
    wait "$pid" || rc=$?
    log "phase: exited pid=${pid} code=${rc}"

    if [[ "$rc" -eq "$RESTART_EXIT_CODE" ]]; then
        log "phase: restart requested (code=${rc}), relaunching in workspace ${WEIGHSENSE_WS}"
        sleep 1
        focus_weighsense_workspace || true
        continue
    fi

    exit "$rc"
done
