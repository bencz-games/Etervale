cmake_minimum_required(VERSION 3.20)
project(EtervaleAndroidRuntime LANGUAGES C CXX)

if(NOT ANDROID OR NOT ANDROID_ABI STREQUAL "arm64-v8a")
    message(FATAL_ERROR "Configure with the Android NDK toolchain and ANDROID_ABI=arm64-v8a")
endif()

get_filename_component(runtime "${CMAKE_CURRENT_LIST_DIR}/../../monogame/runtime/src" ABSOLUTE)
set(ETERVALE_SDL_STATIC "" CACHE FILEPATH "SDL2 static library built for Android arm64")
set(ETERVALE_FAUDIO_STATIC "" CACHE FILEPATH "FAudio static library built for Android arm64")
set(ETERVALE_SDL_SOURCE "${runtime}/external/sdl2/sdl" CACHE PATH "SDL2 source directory")
set(ETERVALE_FAUDIO_SOURCE "${runtime}/external/faudio" CACHE PATH "FAudio source directory")
option(ETERVALE_VK_VALIDATION "Enable Android Vulkan validation diagnostics" OFF)
foreach(library ETERVALE_SDL_STATIC ETERVALE_FAUDIO_STATIC)
    if(NOT EXISTS "${${library}}")
        message(FATAL_ERROR "Set ${library} to a static library built for the same NDK and ABI")
    endif()
endforeach()

file(GLOB_RECURSE native_sources CONFIGURE_DEPENDS
    "${runtime}/common/*.cpp" "${runtime}/sdl/*.cpp"
    "${runtime}/vulkan/*.cpp" "${runtime}/faudio/*.cpp")
add_library(mgruntime SHARED ${native_sources})
target_compile_features(mgruntime PRIVATE cxx_std_17)
target_compile_definitions(mgruntime PRIVATE DLL_EXPORT MG_SDL2 MG_VULKAN MG_FAUDIO VK_USE_PLATFORM_ANDROID_KHR)
if(ETERVALE_VK_VALIDATION)
    target_compile_definitions(mgruntime PRIVATE ETERVALE_VK_VALIDATION)
endif()
target_include_directories(mgruntime PRIVATE
    "${runtime}/include" "${runtime}/external/stb" "${runtime}/external/volk"
    "${runtime}/external/vulkan-headers/include" "${ETERVALE_SDL_SOURCE}/include"
    "${ETERVALE_FAUDIO_SOURCE}/include")
target_include_directories(mgruntime SYSTEM PRIVATE "${runtime}/external/vma/include")
target_compile_options(mgruntime PRIVATE -Werror=switch)
target_link_libraries(mgruntime PRIVATE "${ETERVALE_FAUDIO_STATIC}" "${ETERVALE_SDL_STATIC}"
    android log dl m z OpenSLES EGL GLESv1_CM GLESv2)
target_link_options(mgruntime PRIVATE -Wl,-z,max-page-size=16384 -Wl,-z,common-page-size=16384)
