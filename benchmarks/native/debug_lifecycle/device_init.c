#include "device_common.h"
u32 __nx_applet_type=AppletType_None;
static bool sm_ok,pm_ok,fs_ok,sd_ok;
void __libnx_initheap(void){
    static u8 heap[0x200000] __attribute__((aligned(0x1000)));
    extern void* fake_heap_start;extern void* fake_heap_end;
    fake_heap_start=heap;fake_heap_end=heap+sizeof heap;
}
void __appInit(void){
    if(R_FAILED(smInitialize()))return;
    sm_ok=true;
    if(R_SUCCEEDED(setsysInitialize())){
        SetSysFirmwareVersion v;
        if(R_SUCCEEDED(setsysGetFirmwareVersion(&v)))hosversionSet(MAKEHOSVERSION(v.major,v.minor,v.micro));
        setsysExit();
    }
    if(R_FAILED(pmdmntInitialize()))return;
    pm_ok=true;
    if(R_FAILED(fsInitialize()))return;
    fs_ok=true;
    if(R_FAILED(fsdevMountSdmc()))return;
    sd_ok=true;
}
bool dhl_initialized(void){return sd_ok;}
void __appExit(void){
    if(sd_ok)fsdevUnmountAll();
    if(fs_ok)fsExit();
    if(pm_ok)pmdmntExit();
    if(sm_ok)smExit();
}
