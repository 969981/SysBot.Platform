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
#endif
