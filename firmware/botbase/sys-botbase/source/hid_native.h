#ifndef BOTBASE_HID_NATIVE_H
#define BOTBASE_HID_NATIVE_H
#include <switch.h>
#include <stdlib.h>
/* Shared native primitives; the protocol-specific callers retain ownership,
 * synchronization, state transitions, timing, and failure policy. */
static inline HiddbgHdlsDeviceInfo hid_native_device(HidDeviceType type,bool legacy_grip)
{
    HiddbgHdlsDeviceInfo device={0};
    device.deviceType=type;
    device.npadInterfaceType=HidNpadInterfaceType_Bluetooth;
    device.singleColorBody=RGBA8_MAXALPHA(255,255,255);
    device.singleColorButtons=RGBA8_MAXALPHA(0,0,0);
    if(legacy_grip){
        device.colorLeftGrip=RGBA8_MAXALPHA(230,255,0);
        device.colorRightGrip=RGBA8_MAXALPHA(0,40,20);
    }
    return device;
}
static inline void* hid_native_alloc(size_t size)
{
    return aligned_alloc(0x1000,size);
}
static inline Result hid_native_submit(HiddbgHdlsHandle handle,HiddbgHdlsState* state)
{
    return hiddbgSetHdlsState(handle,state);
}
typedef struct {
    HiddbgHdlsHandle handle;
    HiddbgHdlsSessionId session;
    void* work;
    bool initialized,buffer_attached,attached,faulted;
} HidNativeLease;
/* Release only acquired stages. Never free a buffer whose release failed. */
static inline bool hid_native_close(HidNativeLease* lease,bool neutralize)
{
    if(lease->faulted)return false;
    bool ok=true;
    if(lease->attached){
        if(neutralize){
            HiddbgHdlsState neutral={0};neutral.battery_level=4;
            if(R_FAILED(hid_native_submit(lease->handle,&neutral)))ok=false;
        }
        if(R_FAILED(hiddbgDetachHdlsVirtualDevice(lease->handle)))ok=false;
        lease->attached=false;
    }
    bool released=!lease->buffer_attached||R_SUCCEEDED(hiddbgReleaseHdlsWorkBuffer(lease->session));
    if(lease->initialized)hiddbgExit();
    if(released)free(lease->work);
    else ok=false;
    *lease=(HidNativeLease){.faulted=!ok};
    return ok;
}
static inline bool hid_native_open(HidNativeLease* lease,HidDeviceType type,bool legacy_grip,size_t size)
{
    if(lease->faulted)return false;
    if(lease->attached)return true;
    if(R_FAILED(hiddbgInitialize()))return false;
    lease->initialized=true;
    lease->work=hid_native_alloc(size);
    if(!lease->work)goto fail;
    if(R_FAILED(hiddbgAttachHdlsWorkBuffer(&lease->session,lease->work,size)))goto fail;
    lease->buffer_attached=true;
    HiddbgHdlsDeviceInfo device=hid_native_device(type,legacy_grip);
    if(R_FAILED(hiddbgAttachHdlsVirtualDevice(&lease->handle,&device)))goto fail;
    lease->attached=true;
    return true;
fail:
    (void)hid_native_close(lease,false);
    return false;
}
#endif
