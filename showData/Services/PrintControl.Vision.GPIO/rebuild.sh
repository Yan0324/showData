#!/bin/bash

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_DIR="$SCRIPT_DIR"
BUILD_DIR="$PROJECT_DIR/build"
SERVICE_FILE_SRC="$PROJECT_DIR/gpio-service.service"
SERVICE_NAME="gpio-service"

RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
BLUE='\033[0;34m'
NC='\033[0m'

ts() { date '+%H:%M:%S'; }

FIRST_ARG="${1:-}"
if [ "$FIRST_ARG" = "--clean" ]; then
    echo -e "${YELLOW}[$(ts)] 清理旧 build 目录...${NC}"
    rm -rf "$BUILD_DIR"
    shift
fi

echo -e "${BLUE}[$(ts)] ========================================${NC}"
echo -e "${BLUE}[$(ts)] Building GPIO Service${NC}"
echo -e "${BLUE}[$(ts)] ========================================${NC}"

if [ ! -d "$BUILD_DIR" ] || [ ! -f "$BUILD_DIR/Makefile" ]; then
    echo -e "${YELLOW}[$(ts)] 首次 cmake 配置 GPIO...${NC}"
    rm -rf "$BUILD_DIR"
    mkdir -p "$BUILD_DIR"
    cd "$BUILD_DIR"
    cmake -DCMAKE_BUILD_TYPE=Release "$PROJECT_DIR"
else
    cd "$BUILD_DIR"
    echo -e "${GREEN}[$(ts)] 使用已有 CMake 配置 GPIO${NC}"
fi

NUM_THREADS=$(nproc)
echo -e "${BLUE}[$(ts)] 编译 GPIO (${NUM_THREADS} 线程)...${NC}"
cmake --build . -j "$NUM_THREADS"

if [ ! -f "$BUILD_DIR/GPIOService" ]; then
    echo -e "${RED}[$(ts)] 错误: 编译失败，可执行文件不存在${NC}"
    exit 1
fi

if [ -d "$BUILD_DIR" ]; then
    chmod -R 777 "$BUILD_DIR"
    echo -e "${GREEN}[$(ts)] 已将 build 目录权限设置为 777${NC}"
fi

echo -e "${GREEN}[$(ts)] ========================================${NC}"
echo -e "${GREEN}[$(ts)] 编译成功!${NC}"
echo -e "${GREEN}[$(ts)] 可执行文件: $BUILD_DIR/GPIOService${NC}"
echo -e "${GREEN}[$(ts)] 配置文件: $BUILD_DIR/config.json${NC}"
echo -e "${GREEN}[$(ts)] ========================================${NC}"

echo ""
read -r -p "是否需要托管 GPIO 到 systemctl 并重启? [y/N]: " ANSWER
case "$ANSWER" in
    [yY]|[yY][eE][sS])
        if ! command -v systemctl >/dev/null 2>&1; then
            echo -e "${YELLOW}[$(ts)] 当前环境无 systemctl，跳过托管${NC}"
            exit 0
        fi

        if [ ! -f "$SERVICE_FILE_SRC" ]; then
            echo -e "${RED}[$(ts)] 未找到服务文件: $SERVICE_FILE_SRC${NC}"
            exit 1
        fi

        echo -e "${BLUE}[$(ts)] 安装并重启 $SERVICE_NAME ...${NC}"
        sudo cp "$SERVICE_FILE_SRC" "/etc/systemd/system/${SERVICE_NAME}.service"
        sudo systemctl daemon-reload
        sudo systemctl enable "$SERVICE_NAME"
        sudo systemctl restart "$SERVICE_NAME"
        sudo systemctl status "$SERVICE_NAME" --no-pager || true
        echo -e "${GREEN}[$(ts)] GPIO 已托管到 systemctl 并重启${NC}"
        ;;
    *)
        echo -e "${GREEN}[$(ts)] 已跳过 systemctl 托管/重启${NC}"
        ;;
esac
