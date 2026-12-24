#!/usr/bin/env python3
"""Exercise the production WSI acquisition and retry functions with scripted native calls."""
import argparse
from pathlib import Path
import subprocess
import tempfile


ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "monogame/runtime/src/vulkan/MGG_Vulkan.cpp"


def function(source, signature):
    start = source.index(signature + "\n{")
    opening = source.index("{", start)
    depth = 1
    end = opening + 1
    while depth:
        depth += (source[end] == "{") - (source[end] == "}")
        end += 1
    return source[start:end] + "\n"


STUB = r'''
#include <cassert>
#include <chrono>
#include <cstdint>
#include <deque>
#include <mutex>
#include <stdexcept>
#include <thread>
#include <vector>
#include <cstdio>
#define __ANDROID__ 1
using VkResult = int;
using mgint = int;
constexpr int VK_SUCCESS=0, VK_NOT_READY=1, VK_TIMEOUT=2, VK_SUBOPTIMAL_KHR=3,
    VK_ERROR_OUT_OF_DATE_KHR=-1, VK_ERROR_SURFACE_LOST_KHR=-2, VK_ERROR_UNKNOWN=-3,
    VK_NULL_HANDLE=0, SDL_QUIT=1, ANDROID_LOG_INFO=1, ANDROID_LOG_WARN=2;
struct Lock {
    int held=0;
    void lock() { ++held; }
    void unlock() { assert(held > 0); --held; }
};
struct Texture { bool isSwapchain=true; };
struct MGVK_Frame {
    bool is_rendering=false, acquireWaited=false;
    uint32_t image_index=UINT32_MAX;
    int completedFence=1, imageAcquiredSemaphore=2;
};
struct MGG_GraphicsDevice {
    bool androidFrameReady=false, androidRecreatePending=false;
    struct { Texture* targets[1]={nullptr}; } targets;
    Lock transferMutex, queueMutex;
    int device=1, swapchain=1, window=1, swapchainWidth=800, swapchainHeight=600,
        colorFormat=1, depthFormat=1, multiSampleCount=1, syncInterval=1;
    uint32_t frameIndex=0, swapchainCount=2;
    std::vector<MGVK_Frame> frames=std::vector<MGVK_Frame>(2);
};
static MGG_GraphicsDevice* active;
static std::deque<VkResult> results;
static int acquired, resets, prepared, recreated, bound, pumps, quitAfter;
static bool noSurface, changed;
static uint64_t acquireTimeout;
static void MGVK_RequireCompletion(VkResult result, const char*) {
    if (result != VK_SUCCESS) throw std::runtime_error("unexpected Vulkan result");
}
static void MGVK_WaitForCompletedFence(int,int) {}
static void MGVK_CollectFrameCapture(MGG_GraphicsDevice*,uint32_t) {}
static VkResult vkResetFences(int,int,int*) { ++resets; return VK_SUCCESS; }
static VkResult vkAcquireNextImageKHR(int,int,uint64_t timeout,int,int,uint32_t* index) {
    ++acquired; acquireTimeout=timeout;
    assert(!results.empty()); auto result=results.front(); results.pop_front();
    *index=1; // deliberately write even on failure: the production frame must not publish it.
    return result;
}
static void MGVK_RecreateSwapChain(MGG_GraphicsDevice* d,int,int,int,int,int,int,int) {
    ++recreated;
    changed=false;
    d->swapchain=noSurface ? 0 : 1;
    d->androidRecreatePending=noSurface;
    for (auto& f:d->frames) f.image_index=UINT32_MAX;
}
static bool MGVK_AndroidNativeWindowChanged(MGG_GraphicsDevice*,int) { return changed; }
static bool SDL_HasEvent(int) { return quitAfter >= 0 && pumps >= quitAfter; }
static void SDL_PumpEvents() {
    assert(active->transferMutex.held == 0 && active->queueMutex.held == 0);
    ++pumps;
}
static void __android_log_print(int,const char*,const char*) {}
static void MGVK_PrepareAcquiredFrame(MGG_GraphicsDevice* d) {
    assert(d->frames[d->frameIndex].image_index < d->swapchainCount); ++prepared;
}
static void MGG_GraphicsDevice_SetRenderTargets(MGG_GraphicsDevice*,void*,void*,int) { ++bound; }
static void setup(MGG_GraphicsDevice& d, std::initializer_list<VkResult> script) {
    active=&d; results=script; acquired=resets=prepared=recreated=bound=pumps=0;
    quitAfter=-1; noSurface=changed=false; acquireTimeout=0;
}
'''

CASES = r'''
int main() {
    {
        MGG_GraphicsDevice d; setup(d,{VK_SUCCESS});
        assert(MGVK_PrepareFrame(&d) && MGG_GraphicsDevice_BeginFrame(&d)==0);
        assert(acquired==1 && resets==1 && prepared==1 && recreated==0 && acquireTimeout==100000000ULL);
    }
    {
        MGG_GraphicsDevice d; setup(d,{VK_SUBOPTIMAL_KHR});
        assert(MGVK_PrepareFrame(&d) && d.frames[0].image_index==1 && resets==1);
    }
    for (auto failure : {VK_TIMEOUT,VK_NOT_READY,VK_ERROR_OUT_OF_DATE_KHR,VK_ERROR_SURFACE_LOST_KHR}) {
        MGG_GraphicsDevice d; setup(d,{failure});
        assert(MGVK_TryAcquireSwap(&d,d.frames[0])==failure);
        assert(d.frames[0].image_index==UINT32_MAX && resets==0 && prepared==0);
    }
    {
        MGG_GraphicsDevice d; setup(d,{VK_TIMEOUT,VK_SUCCESS});
        assert(MGVK_PrepareFrame(&d));
        assert(acquired==2 && resets==1 && recreated==0 && pumps==1);
    }
    for (auto failure : {VK_ERROR_OUT_OF_DATE_KHR,VK_ERROR_SURFACE_LOST_KHR}) {
        MGG_GraphicsDevice d; setup(d,{failure,VK_SUCCESS});
        assert(MGVK_PrepareFrame(&d));
        assert(recreated==1 && bound==1 && acquired==2 && resets==1 && prepared==1);
    }
    {
        MGG_GraphicsDevice d; setup(d,{VK_TIMEOUT,VK_SUCCESS}); changed=true;
        assert(MGVK_PrepareFrame(&d) && recreated==1);
    }
    {
        MGG_GraphicsDevice d; setup(d,{VK_SUCCESS}); changed=true;
        assert(MGVK_PrepareFrame(&d) && recreated==1 && acquired==1);
    }
    {
        MGG_GraphicsDevice d; setup(d,{VK_SUCCESS}); d.androidRecreatePending=true;
        assert(MGVK_PrepareFrame(&d) && recreated==1 && acquired==1);
    }
    {
        MGG_GraphicsDevice d; setup(d,{}); d.swapchain=0; noSurface=true; quitAfter=2;
        assert(!MGVK_PrepareFrame(&d) && MGG_GraphicsDevice_BeginFrame(&d)==-1);
        assert(recreated==2 && acquired==0 && resets==0 && prepared==0);
    }
    {
        MGG_GraphicsDevice d; setup(d,{}); quitAfter=0;
        assert(!MGVK_PrepareFrame(&d) && acquired==0);
    }
    {
        MGG_GraphicsDevice d; setup(d,{VK_ERROR_UNKNOWN});
        bool failed=false;
        try { MGVK_PrepareFrame(&d); } catch (const std::runtime_error&) { failed=true; }
        assert(failed && resets==0 && !d.androidFrameReady);
    }
    {
        MGG_GraphicsDevice d; setup(d,{}); d.swapchain=0; noSurface=true;
        assert(!MGVK_PrepareFrame(&d));
        assert(acquired==0 && prepared==0 && MGG_GraphicsDevice_BeginFrame(&d)==-1);
    }
    std::puts("PASS Android WSI: success, suboptimal, timeout, invalidation, recreate, quit, deadline and failure");
}
'''


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--compiler", default="c++", help="Host C++17 compiler (GCC or Clang command)")
    args = parser.parse_args()
    source = SOURCE.read_text(encoding="utf-8")
    signatures = (
        "static bool MGVK_AndroidSurfaceInvalid(VkResult result)",
        "VkResult MGVK_TryAcquireSwap(MGG_GraphicsDevice* device, MGVK_Frame& frame)",
        "static bool MGVK_PrepareFrame(MGG_GraphicsDevice* device)",
        "mgint MGG_GraphicsDevice_BeginFrame(MGG_GraphicsDevice* device)",
    )
    with tempfile.TemporaryDirectory(prefix="etervale-wsi-") as temp:
        cpp = Path(temp) / "wsi.cpp"
        executable = Path(temp) / "wsi-test.exe"
        cpp.write_text(STUB + "\n".join(function(source, name) for name in signatures) + CASES, encoding="utf-8")
        subprocess.run([args.compiler, "-std=c++17", "-Wall", "-Wextra", "-Werror", str(cpp), "-o", str(executable)], check=True)
        subprocess.run([str(executable)], check=True)


if __name__ == "__main__":
    main()
