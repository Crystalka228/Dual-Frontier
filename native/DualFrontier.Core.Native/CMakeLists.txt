cmake_minimum_required(VERSION 3.20)
project(DualFrontier.Core.Native LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 23)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

if(MSVC)
  # C++23 (K-L1) is /std:c++23preview until the toolset has a stable switch. The
  # CMake that ships with Visual Studio maps CXX_STANDARD 23 to /std:c++latest,
  # so the flag is set here.
  set(CMAKE_CXX23_STANDARD_COMPILE_OPTION "-std:c++23preview")
  set(CMAKE_CXX23_EXTENSION_COMPILE_OPTION "-std:c++23preview")
endif()

# compute_pipeline and compute_dispatch call Vulkan. The CMake module honours the
# VULKAN_SDK environment variable, which the Windows SDK installer sets.
find_package(Vulkan REQUIRED)

if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE Release CACHE STRING "Build type" FORCE)
endif()

if(CMAKE_CXX_COMPILER_ID MATCHES "GNU|Clang|AppleClang")
    add_compile_options(-Wall -Wextra -Wpedantic -fvisibility=hidden)
    add_compile_options($<$<CONFIG:Release>:-O3>)
elseif(MSVC)
    add_compile_options(/W4 /permissive-)
    add_compile_options($<$<CONFIG:Release>:/O2>)
endif()

set(DF_NATIVE_SOURCES
    src/world.cpp
    src/component_store.cpp
    src/capi.cpp
    src/bootstrap_graph.cpp
    src/thread_pool.cpp
    src/string_pool.cpp
    src/keyed_map.cpp
    src/composite.cpp
    src/set_primitive.cpp
    src/tile_field.cpp
    src/system_graph.cpp
    src/wake_registry.cpp
    src/scheduling_policies.cpp
    src/shm_region.cpp
    src/managed_callback.cpp
    src/state_change_filter.cpp
    src/scheduler_trace.cpp
    src/scheduler_intrinsics.cpp
    src/event_type_registry.cpp
    src/bus_common.cpp
    src/bus_fast.cpp
    src/bus_normal.cpp
    src/bus_background.cpp
    src/background_queue.cpp
    src/mod_unload.cpp
    src/compute_pipeline.cpp
    src/compute_dispatch.cpp
    src/pipeline_slot.cpp
    src/phase_compute.cpp
)

set(DF_NATIVE_HEADERS
    include/df_capi.h
    include/sparse_set.h
    include/component_store.h
    include/world.h
    include/entity_id.h
    include/bootstrap_graph.h
    include/thread_pool.h
    include/string_pool.h
    include/keyed_map.h
    include/composite.h
    include/set_primitive.h
    include/tile_field.h
    include/singleton_guard.h
    include/system_graph.h
    include/wake_registry.h
    include/scheduling_policies.h
    include/shm_region.h
    include/phase_barrier.h
    include/managed_callback.h
    include/state_change_filter.h
    include/scheduler_trace.h
    include/scheduler_intrinsics.h
    include/event_type_registry.h
    include/bus_native.h
    include/background_queue.h
    include/mod_unload.h
    include/compute_pipeline.h
    include/compute_dispatch.h
    include/pipeline_slot.h
    include/phase_compute.h
)

# The native half of the development bridge (df_devbridge.h). Off: the library has
# neither the source nor the export. Turn it on in a build directory of its own
# (DEVELOPMENT_HYGIENE section 3, build commands); the option is cached per tree.
option(DF_DEVBRIDGE "Build the native provider of the development bridge" OFF)
if(DF_DEVBRIDGE)
    list(APPEND DF_NATIVE_SOURCES src/devbridge.cpp)
    list(APPEND DF_NATIVE_HEADERS include/df_devbridge.h)
endif()

add_library(DualFrontier.Core.Native SHARED ${DF_NATIVE_SOURCES} ${DF_NATIVE_HEADERS})

target_include_directories(DualFrontier.Core.Native PUBLIC
    $<BUILD_INTERFACE:${CMAKE_CURRENT_SOURCE_DIR}/include>
)

target_compile_definitions(DualFrontier.Core.Native PRIVATE DF_NATIVE_BUILDING_DLL)

target_link_libraries(DualFrontier.Core.Native PRIVATE Vulkan::Vulkan)

set_target_properties(DualFrontier.Core.Native PROPERTIES
    OUTPUT_NAME "DualFrontier.Core.Native"
    PREFIX ""
    POSITION_INDEPENDENT_CODE ON
)

option(DF_NATIVE_BUILD_SELFTEST "Build the native self-test executable" ON)
if(DF_NATIVE_BUILD_SELFTEST)
    # The selftest reaches C++ internals that the library does not export, so the
    # sources are compiled into the executable.
    add_executable(df_native_selftest test/selftest.cpp ${DF_NATIVE_SOURCES})
    target_include_directories(df_native_selftest PRIVATE include)
    # Without this DF_API is dllimport on Windows and the executable would look
    # for the library.
    target_compile_definitions(df_native_selftest PRIVATE DF_NATIVE_BUILDING_DLL)
    target_link_libraries(df_native_selftest PRIVATE Vulkan::Vulkan)
    if(DF_DEVBRIDGE)
        target_compile_definitions(df_native_selftest PRIVATE DF_DEVBRIDGE)
    endif()
endif()
