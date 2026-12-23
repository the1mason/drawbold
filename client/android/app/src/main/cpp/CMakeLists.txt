# SPDX-License-Identifier: GPL-3.0-or-later

cmake_minimum_required(VERSION 3.22.1)
project(drawbold LANGUAGES CXX)

add_library(drawbold SHARED jni.cpp)
target_compile_features(drawbold PRIVATE cxx_std_20)
target_compile_options(drawbold PRIVATE -Wall -Wextra -Werror)
