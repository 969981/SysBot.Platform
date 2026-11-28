/* Binary mode never shares the legacy controller or its workers. */
#include <switch.h>
#include <stdlib.h>
#include "controller_session.h"
static HiddbgHdlsHandle handle;
static HiddbgHdlsSessionId session_id;
static void* work;
static bool initialized,attached,buffer_attached,failed;
bool binary_controller_apply(void* ignored,const ControllerState* value)
{
    (void)ignored;
    if(failed)return false;
    if(!attached){
        if(R_FAILED(hiddbgInitialize())){failed=true;return false;}
        initialized=true;
        work=aligned_alloc(0x1000,0x1000);
        if(!work){failed=true;return false;}
        if(R_FAILED(hiddbgAttachHdlsWorkBuffer(&session_id,work,0x1000))){failed=true;return false;}
        buffer_attached=true;
        HiddbgHdlsDeviceInfo device={0};
        device.deviceType=HidDeviceType_FullKey3;device.npadInterfaceType=HidNpadInterfaceType_Bluetooth;
        device.singleColorBody=RGBA8_MAXALPHA(255,255,255);
        device.singleColorButtons=RGBA8_MAXALPHA(0,0,0);
        if(R_FAILED(hiddbgAttachHdlsVirtualDevice(&handle,&device))){failed=true;return false;}
        attached=true;
    }
    HiddbgHdlsState state={0};
    state.battery_level=4;state.buttons=value->buttons;
    state.analog_stick_l.x=value->lx;state.analog_stick_l.y=value->ly;
    state.analog_stick_r.x=value->rx;state.analog_stick_r.y=value->ry;
    return R_SUCCEEDED(hiddbgSetHdlsState(handle,&state));
}
void binary_controller_shutdown(void)
{
    if(attached){
        HiddbgHdlsState neutral={0};neutral.battery_level=4;
        (void)hiddbgSetHdlsState(handle,&neutral);
        (void)hiddbgDetachHdlsVirtualDevice(handle);attached=false;
    }
    bool released=!buffer_attached||R_SUCCEEDED(hiddbgReleaseHdlsWorkBuffer(session_id));
    if(initialized)hiddbgExit();
    /* Never free memory that may still be owned by the driver. */
    if(released)free(work);
    work=NULL;initialized=false;buffer_attached=false;failed=true;
}
