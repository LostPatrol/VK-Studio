#pragma once
#include <windows.h>
#ifdef VK_RENDER
#define VK_API extern "C" __declspec(dllexport)
#else
#define VK_API extern "C" __declspec(dllimport)
#endif

// All calls on one thread. Pixel memory belongs to the renderer until next draw.
VK_API void* vk_open(const wchar_t* path,const wchar_t* text,int forcePage,wchar_t* error);
VK_API int vk_draw(void* ctx,const void** pixels,int* page,wchar_t* error);
VK_API void vk_close(void* ctx);
VK_API void vk_values(void* ctx,double* values);
VK_API void vk_vram(void* ctx,double* values);
VK_API bool vk_move(void* ctx,int page,int layer,int x,int y,int w,int h);
VK_API void vk_power(void* ctx,double* values);
