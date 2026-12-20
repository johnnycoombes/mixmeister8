cmake_minimum_required(VERSION 3.20)
project(mmstudio_next_engine LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
set(CMAKE_EXPORT_COMPILE_COMMANDS ON)
if(NOT CMAKE_BUILD_TYPE)
  set(CMAKE_BUILD_TYPE Release)
endif()

add_library(mmn STATIC
  src/audio/audio.cpp
  src/dsp/dsp.cpp
  src/analysis/rhythm.cpp
  src/analysis/key.cpp
  src/mix/stretch.cpp
  src/mix/mix.cpp
  src/formats/mxm.cpp
  src/formats/mmp.cpp)
target_include_directories(mmn PUBLIC include PRIVATE third_party/minimp3)
if(WIN32)
  target_link_libraries(mmn PRIVATE mfplat mfreadwrite mfuuid ole32)
endif()
if(MSVC)
  target_compile_options(mmn PRIVATE /W4 /utf-8 /EHsc /D_CRT_SECURE_NO_WARNINGS /DNOMINMAX /DWIN32_LEAN_AND_MEAN)
  set_source_files_properties(src/audio/audio.cpp PROPERTIES COMPILE_OPTIONS "/wd4244;/wd4267")
else()
  target_compile_options(mmn PRIVATE -Wall -Wextra -Wpedantic -Wconversion -Wno-sign-conversion)
  # minimp3 is third-party: no conversion warnings on its header
  set_source_files_properties(src/audio/audio.cpp PROPERTIES COMPILE_OPTIONS "-Wno-conversion;-Wno-pedantic")
endif()

add_executable(mmn_cli apps/mmn.cpp)
set_target_properties(mmn_cli PROPERTIES OUTPUT_NAME mmn)
target_link_libraries(mmn_cli PRIVATE mmn)

enable_testing()
add_executable(mmn_tests
  tests/test_main.cpp
  tests/test_dsp_audio.cpp
  tests/test_rhythm.cpp
  tests/test_key.cpp
  tests/test_stretch.cpp
  tests/test_mix.cpp
  tests/test_mmp.cpp)
target_include_directories(mmn_tests PRIVATE third_party/doctest)
target_link_libraries(mmn_tests PRIVATE mmn)
add_test(NAME mmn_tests COMMAND mmn_tests)

# C API shared library for the Windows x64 WPF app (mmn_c.dll) and Linux test suite (libmmn_c.so)
add_library(mmn_c SHARED
  capi/mmn_c.cpp
  capi/mmn_fx.cpp
  capi/mmn_loud.cpp
  capi/mmn_stretch_rt.cpp
  capi/mmn_wasapi.cpp)
target_include_directories(mmn_c PUBLIC capi/include)
target_compile_definitions(mmn_c PUBLIC MMN_C_SHARED PRIVATE MMN_C_EXPORTS)
target_link_libraries(mmn_c PRIVATE mmn)
if(WIN32)
  set_target_properties(mmn_c PROPERTIES PREFIX "" OUTPUT_NAME "mmn_c")
  target_link_libraries(mmn_c PRIVATE mfplat mfreadwrite mfuuid ole32 avrt mmdevapi propsys)
  if(MSVC)
    target_compile_options(mmn_c PRIVATE /W4 /utf-8 /EHsc /D_CRT_SECURE_NO_WARNINGS /DNOMINMAX /DWIN32_LEAN_AND_MEAN)
  elseif(MINGW)
    target_link_options(mmn_c PRIVATE -static-libgcc -static-libstdc++ -Wl,-Bstatic -lwinpthread -Wl,-Bdynamic)
  endif()
endif()

add_executable(mmn_capi_check tools/capi_check.cpp)
target_link_libraries(mmn_capi_check PRIVATE mmn_c mmn)
