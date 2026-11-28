/* Binary mode never shares the legacy controller or its workers. */
#include <switch.h>
#include "controller_session.h"
#include "hid_native.h"
static HidNativeLease lease;
static bool failed;
bool binary_controller_apply(void* ignored,const ControllerState* value)
{
    (void)ignored;
    if(failed)return false;
    if(!hid_native_open(&lease,HidDeviceType_FullKey3,false,0x1000)){failed=true;return false;}
    HiddbgHdlsState state={0};
    state.battery_level=4;state.buttons=value->buttons;
    state.analog_stick_l.x=value->lx;state.analog_stick_l.y=value->ly;
    state.analog_stick_r.x=value->rx;state.analog_stick_r.y=value->ry;
    return R_SUCCEEDED(hid_native_submit(lease.handle,&state));
}
void binary_controller_shutdown(void)
{
    (void)hid_native_close(&lease,true);
    failed=true;
}
