#include <switch.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include "commands.h"
#include "runtime.h"
#include "wire.h"
#include "response.h"
#include "util.h"
#include "hid_native.h"



//Controller:
bool bControllerIsInitialised = false;
HidDeviceType controllerInitializedType = HidDeviceType_FullKey3;
HiddbgHdlsHandle controllerHandle = { 0 };
HiddbgHdlsDeviceInfo controllerDevice = { 0 };
HiddbgHdlsState controllerState = { 0 };

//Keyboard:
HiddbgKeyboardAutoPilotState dummyKeyboardState = { 0 };

u64 buttonClickSleepTime = 50;
u64 keyPressSleepTime = 25;
u64 pollRate = 17; // polling is linked to screen refresh rate (system UI) or game framerate. Most cases this is 1/60 or 1/30
u32 fingerDiameter = 50;
static HidNativeLease legacy_lease;
static Mutex legacy_hid_mutex; /* zero-init libnx mutex; guards lifecycle and pad state */
static bool initController(void)
{
    if(bControllerIsInitialised)return true;
    if(!hid_native_open(&legacy_lease,controllerInitializedType,true,0x1000))return false;
    controllerDevice=hid_native_device(controllerInitializedType,true);
    controllerHandle=legacy_lease.handle;
    controllerState.battery_level=4;
    controllerState.analog_stick_l.x=controllerState.analog_stick_l.y=0;
    controllerState.analog_stick_r.x=controllerState.analog_stick_r.y=0;
    dummyKeyboardState.keys[3]=0x800000000000000UL;
    bControllerIsInitialised=true;
    return true;
}
void detachController()
{
    mutexLock(&legacy_hid_mutex);
    if(bControllerIsInitialised)(void)hid_native_close(&legacy_lease,false);
    bControllerIsInitialised=false;
    mutexUnlock(&legacy_hid_mutex);
}

void click(HidNpadButton btn)
{
    press(btn);
    runtime_sleep(buttonClickSleepTime * 1e+6L);
    release(btn);
}

void press(HidNpadButton btn)
{
    mutexLock(&legacy_hid_mutex);
    if(!initController()){mutexUnlock(&legacy_hid_mutex);return;}
    controllerState.buttons |= btn;
    Result rc = hid_native_submit(controllerHandle, &controllerState);
    if (R_FAILED(rc) && debugResultCodes)
        printf("hiddbgSetHdlsState: %d\n", rc);
    mutexUnlock(&legacy_hid_mutex);
}

void release(HidNpadButton btn)
{
    mutexLock(&legacy_hid_mutex);
    if(!initController()){mutexUnlock(&legacy_hid_mutex);return;}
    controllerState.buttons &= ~btn;
    Result rc = hid_native_submit(controllerHandle, &controllerState);
    if (R_FAILED(rc) && debugResultCodes)
        printf("hiddbgSetHdlsState: %d\n", rc);
    mutexUnlock(&legacy_hid_mutex);
}

void setStickState(int side, int dxVal, int dyVal)
{
    mutexLock(&legacy_hid_mutex);
    if(!initController()){mutexUnlock(&legacy_hid_mutex);return;}
    if (side == JOYSTICK_LEFT)
    {
        controllerState.analog_stick_l.x = dxVal;
        controllerState.analog_stick_l.y = dyVal;
    }
    else
    {
        controllerState.analog_stick_r.x = dxVal;
        controllerState.analog_stick_r.y = dyVal;
    }
    hid_native_submit(controllerHandle, &controllerState);
    mutexUnlock(&legacy_hid_mutex);
}

static bool legacy_service_ready(void)
{
    mutexLock(&legacy_hid_mutex);
    bool ok=initController();
    mutexUnlock(&legacy_hid_mutex);
    return ok;
}
static void legacy_touch_state(HidTouchState* state,size_t count)
{
    mutexLock(&legacy_hid_mutex);
    if(bControllerIsInitialised)hiddbgSetTouchScreenAutoPilotState(state,count);
    mutexUnlock(&legacy_hid_mutex);
}
static void legacy_touch_unset(void)
{
    mutexLock(&legacy_hid_mutex);
    if(bControllerIsInitialised)hiddbgUnsetTouchScreenAutoPilotState();
    mutexUnlock(&legacy_hid_mutex);
}
static void legacy_key_state(HiddbgKeyboardAutoPilotState* state)
{
    mutexLock(&legacy_hid_mutex);
    if(bControllerIsInitialised)hiddbgSetKeyboardAutoPilotState(state);
    mutexUnlock(&legacy_hid_mutex);
}
static void legacy_key_unset(void)
{
    mutexLock(&legacy_hid_mutex);
    if(bControllerIsInitialised)hiddbgUnsetKeyboardAutoPilotState();
    mutexUnlock(&legacy_hid_mutex);
}
void touch(HidTouchState* state, u64 sequentialCount, u64 holdTime, bool hold, atomic_uchar* token)
{
    if(!legacy_service_ready())return;
    state->delta_time = holdTime; // only the first touch needs this for whatever reason
    for (u32 i = 0; i < sequentialCount && !atomic_load(&runtimeStopping); i++)
    {
        legacy_touch_state(&state[i], 1);
        runtime_sleep(holdTime);
        if (!hold)
        {
            legacy_touch_state(NULL, 0);
            runtime_sleep(pollRate * 1e+6L);
        }

        if (atomic_load(token) == 1)
            break;
    }

    if (hold) // send finger release event
    {
        legacy_touch_state(NULL, 0);
        runtime_sleep(pollRate * 1e+6L);
    }

    legacy_touch_unset();
}

void key(HiddbgKeyboardAutoPilotState* states, u64 sequentialCount)
{
    if(!legacy_service_ready())return;
    HiddbgKeyboardAutoPilotState tempState = { 0 };
    u32 i;
    for (i = 0; i < sequentialCount && !atomic_load(&runtimeStopping); i++)
    {
        memcpy(&tempState.keys, states[i].keys, sizeof(u64) * 4);
        tempState.modifiers = states[i].modifiers;
        legacy_key_state(&tempState);
        runtime_sleep(keyPressSleepTime * 1e+6L);

        if (i != (sequentialCount - 1))
        {
            if (memcmp(states[i].keys, states[i + 1].keys, sizeof(u64) * 4) == 0 && states[i].modifiers == states[i + 1].modifiers)
            {
                legacy_key_state(&dummyKeyboardState);
                runtime_sleep(pollRate * 1e+6L);
            }
        }
        else
        {
            legacy_key_state(&dummyKeyboardState);
            runtime_sleep(pollRate * 1e+6L);
        }
    }

    legacy_key_unset();
}

void clickSequence(char* seq, atomic_uchar* token)
{
    const char delim[] = ","; // used for chars and sticks
    const char startWait = 'W';
    const char startPress = '+';
    const char startRelease = '-';
    const char startLStick = '%';
    const char startRStick = '&';
    char* command = strtok(seq, delim);
    HidNpadButton currKey = { 0 };
    u64 currentWait = 0;

    if(!legacy_service_ready())return;
    while (command != NULL && !atomic_load(&runtimeStopping))
    {
        if (atomic_load(token) == 1)
            break;

        if (!strncmp(command, &startLStick, 1))
        {
            // l stick
            s64 x = parseStringToSignedLong(&command[1]);
            if (x > JOYSTICK_MAX) x = JOYSTICK_MAX;
            if (x < JOYSTICK_MIN) x = JOYSTICK_MIN;
            s64 y = 0;
            command = strtok(NULL, delim);
            if (command != NULL)
                y = parseStringToSignedLong(command);
            if (y > JOYSTICK_MAX) y = JOYSTICK_MAX;
            if (y < JOYSTICK_MIN) y = JOYSTICK_MIN;
            setStickState(JOYSTICK_LEFT, (s32)x, (s32)y);
        }
        else if (!strncmp(command, &startRStick, 1))
        {
            // r stick
            s64 x = parseStringToSignedLong(&command[1]);
            if (x > JOYSTICK_MAX) x = JOYSTICK_MAX;
            if (x < JOYSTICK_MIN) x = JOYSTICK_MIN;
            s64 y = 0;
            command = strtok(NULL, delim);
            if (command != NULL)
                y = parseStringToSignedLong(command);
            if (y > JOYSTICK_MAX) y = JOYSTICK_MAX;
            if (y < JOYSTICK_MIN) y = JOYSTICK_MIN;
            setStickState(JOYSTICK_RIGHT, (s32)x, (s32)y);
        }
        else if (!strncmp(command, &startPress, 1))
        {
            // press
            currKey = parseStringToButton(&command[1]);
            press(currKey);
        }
        else if (!strncmp(command, &startRelease, 1))
        {
            // release
            currKey = parseStringToButton(&command[1]);
            release(currKey);
        }
        else if (!strncmp(command, &startWait, 1))
        {
            // wait
            currentWait = parseStringToInt(&command[1]);
            runtime_sleep(currentWait * 1e+6l);
        }
        else
        {
            // click
            currKey = parseStringToButton(command);
            press(currKey);
            runtime_sleep(buttonClickSleepTime * 1e+6L);
            release(currKey);
        }

        command = strtok(NULL, delim);
    }
}

