cmake_minimum_required(VERSION 3.16)
project(GPIOService VERSION 1.0.0 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

find_package(PkgConfig REQUIRED)
pkg_check_modules(ZMQ REQUIRED libzmq)
pkg_check_modules(GPIOD REQUIRED libgpiod)
find_package(SQLite3 QUIET)
if(NOT SQLite3_FOUND)
    pkg_check_modules(SQLITE3 QUIET sqlite3)
endif()
if(NOT SQLite3_FOUND AND NOT SQLITE3_FOUND)
    find_library(SQLITE3_LIBRARY NAMES sqlite3 sqlite REQUIRED)
    find_path(SQLITE3_INCLUDE_DIR sqlite3.h REQUIRED)
endif()

find_package(nlohmann_json QUIET)
if(NOT nlohmann_json_FOUND)
    include(FetchContent)
    FetchContent_Declare(
        json
        URL https://github.com/nlohmann/json/releases/download/v3.11.2/json.tar.xz
        DOWNLOAD_EXTRACT_TIMESTAMP TRUE
    )
    FetchContent_MakeAvailable(json)
endif()

set(SOURCES
    src/main.cpp
    src/Config.cpp
    src/DbConfigSync.cpp
    src/GpioService.cpp
    src/LibgpiodBackend.cpp
    src/Logger.cpp
)

set(HEADERS
    include/Config.h
    include/DbConfigSync.h
    include/IoConfigProjection.h
    include/GpioService.h
    include/IGpioBackend.h
    include/LibgpiodBackend.h
    include/Logger.h
)

add_executable(${PROJECT_NAME} ${SOURCES} ${HEADERS})

target_include_directories(${PROJECT_NAME} PRIVATE
    ${CMAKE_CURRENT_SOURCE_DIR}/include
    ${ZMQ_INCLUDE_DIRS}
    ${GPIOD_INCLUDE_DIRS}
)

target_link_libraries(${PROJECT_NAME} PRIVATE
    ${ZMQ_LIBRARIES}
    ${GPIOD_LIBRARIES}
    nlohmann_json::nlohmann_json
    pthread
)

if(SQLite3_FOUND)
    target_link_libraries(${PROJECT_NAME} PRIVATE SQLite::SQLite3)
elseif(SQLITE3_FOUND)
    target_include_directories(${PROJECT_NAME} PRIVATE ${SQLITE3_INCLUDE_DIRS})
    target_link_libraries(${PROJECT_NAME} PRIVATE ${SQLITE3_LIBRARIES})
else()
    target_include_directories(${PROJECT_NAME} PRIVATE ${SQLITE3_INCLUDE_DIR})
    target_link_libraries(${PROJECT_NAME} PRIVATE ${SQLITE3_LIBRARY})
endif()

target_compile_options(${PROJECT_NAME} PRIVATE
    -Wall
    -Wextra
    -O2
)

configure_file(
    ${CMAKE_CURRENT_SOURCE_DIR}/config/gpio_service.json
    ${CMAKE_CURRENT_BINARY_DIR}/config.json
    COPYONLY
)

install(TARGETS ${PROJECT_NAME}
    RUNTIME DESTINATION bin
)

install(FILES config/gpio_service.json
    DESTINATION etc/gpio_service
)

install(FILES gpio-service.service
    DESTINATION lib/systemd/system
    OPTIONAL
)
