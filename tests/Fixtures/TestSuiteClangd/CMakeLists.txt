cmake_minimum_required(VERSION 3.16)
project(TestSuiteClangd LANGUAGES CXX)

# Parser input for the clangd importer tests, see README.md. Built and indexed only inside the
# Docker image (docker/Dockerfile); nothing here is part of CSharpCodeAnalyst.sln.

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_EXPORT_COMPILE_COMMANDS ON)
set(CMAKE_AUTOMOC ON)

find_package(Qt6 REQUIRED COMPONENTS Core)

add_library(demo STATIC
    include/demo/geometry.h
    include/demo/sensor.h
    include/demo/display.h
    include/demo/controller.h
    src/geometry.cpp
    src/sensor.cpp
    src/display.cpp
    src/controller.cpp)

target_include_directories(demo PUBLIC include)
target_link_libraries(demo PUBLIC Qt6::Core)
