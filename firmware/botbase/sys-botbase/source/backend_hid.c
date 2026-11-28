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
HiddbgHdlsSessionId sessionId = { 0 };
bool initflag = 0;
u8* workmem = NULL;
size_t workmem_size = 0x1000;

void initController()
{
    if (bControllerIsInitialised) return;
    //taken from switchexamples github
    Result rc = hiddbgInitialize();

    //old
    //if (R_FAILED(rc) && debugResultCodes)
    //printf("hiddbgInitialize: %d\n", rc);

    //new
    if (R_FAILED(rc) && debugResultCodes) {
        printf("hiddbgInitialize(): 0x%x\n", rc);
    }
    else {
        workmem = aligned_alloc(0x1000, workmem_size);
        if (workmem) initflag = 1;
        else printf("workmem alloc failed\n");
    }

    // Set the controller type to Pro-Controller, and set the npadInterfaceType.
    controllerDevice.deviceType = controllerInitializedType;
    controllerDevice.npadInterfaceType = HidNpadInterfaceType_Bluetooth;
    // Set the controller colors. The grip colors are for Pro-Controller on [9.0.0+].
    controllerDevice.singleColorBody = RGBA8_MAXALPHA(255, 255, 255);
    controllerDevice.singleColorButtons = RGBA8_MAXALPHA(0, 0, 0);
    controllerDevice.colorLeftGrip = RGBA8_MAXALPHA(230, 255, 0);
    controllerDevice.colorRightGrip = RGBA8_MAXALPHA(0, 40, 20);

    // Setup example controller state.
    controllerState.battery_level = 4; // Set battery charge to full.
    controllerState.analog_stick_l.x = 0x0;
    controllerState.analog_stick_l.y = -0x0;
    controllerState.analog_stick_r.x = 0x0;
    controllerState.analog_stick_r.y = -0x0;

    rc = hiddbgAttachHdlsWorkBuffer(&sessionId, workmem, workmem_size);
    if (R_FAILED(rc) && debugResultCodes)
        printf("hiddbgAttachHdlsWorkBuffer: %d\n", rc);
    rc = hiddbgAttachHdlsVirtualDevice(&controllerHandle, &controllerDevice);
    if (R_FAILED(rc) && debugResultCodes)
        printf("hiddbgAttachHdlsVirtualDevice: %d\n", rc);
    //init a dummy keyboard state for assignment between keypresses
    dummyKeyboardState.keys[3] = 0x800000000000000UL; // Hackfix found by Red: an unused key press (KBD_MEDIA_CALC) is required to allow sequential same-key presses. bitfield[3]
    bControllerIsInitialised = true;
}

void detachController()
{
    initController();

    Result rc = hiddbgDetachHdlsVirtualDevice(controllerHandle);
    if (R_FAILED(rc) && debugResultCodes)
        printf("hiddbgDetachHdlsVirtualDevice: %d\n", rc);
    rc = hiddbgReleaseHdlsWorkBuffer(sessionId);
    if (R_FAILED(rc) && debugResultCodes)
        printf("hiddbgReleaseHdlsWorkBuffer: %d\n", rc);
    hiddbgExit();
    free(workmem);
    bControllerIsInitialised = false;
    sessionId.id = 0;
}

void click(HidNpadButton btn)
{
    initController();
    press(btn);
    runtime_sleep(buttonClickSleepTime * 1e+6L);
    release(btn);
}

void press(HidNpadButton btn)
{
    initController();
    controllerState.buttons |= btn;
    Result rc = hiddbgSetHdlsState(controllerHandle, &controllerState);
    if (R_FAILED(rc) && debugResultCodes)
        printf("hiddbgSetHdlsState: %d\n", rc);
}

void release(HidNpadButton btn)
{
    initController();
    controllerState.buttons &= ~btn;
    Result rc = hiddbgSetHdlsState(controllerHandle, &controllerState);
    if (R_FAILED(rc) && debugResultCodes)
        printf("hiddbgSetHdlsState: %d\n", rc);
}

void setStickState(int side, int dxVal, int dyVal)
{
    initController();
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
    hiddbgSetHdlsState(controllerHandle, &controllerState);
}

void touch(HidTouchState* state, u64 sequentialCount, u64 holdTime, bool hold, atomic_uchar* token)
{
    initController();
    state->delta_time = holdTime; // only the first touch needs this for whatever reason
    for (u32 i = 0; i < sequentialCount && !atomic_load(&runtimeStopping); i++)
    {
        hiddbgSetTouchScreenAutoPilotState(&state[i], 1);
        runtime_sleep(holdTime);
        if (!hold)
        {
            hiddbgSetTouchScreenAutoPilotState(NULL, 0);
            runtime_sleep(pollRate * 1e+6L);
        }

        if (atomic_load(token) == 1)
            break;
    }

    if (hold) // send finger release event
    {
        hiddbgSetTouchScreenAutoPilotState(NULL, 0);
        runtime_sleep(pollRate * 1e+6L);
    }

    hiddbgUnsetTouchScreenAutoPilotState();
}

void key(HiddbgKeyboardAutoPilotState* states, u64 sequentialCount)
{
    initController();
    HiddbgKeyboardAutoPilotState tempState = { 0 };
    u32 i;
    for (i = 0; i < sequentialCount && !atomic_load(&runtimeStopping); i++)
    {
        memcpy(&tempState.keys, states[i].keys, sizeof(u64) * 4);
        tempState.modifiers = states[i].modifiers;
        hiddbgSetKeyboardAutoPilotState(&tempState);
        runtime_sleep(keyPressSleepTime * 1e+6L);

        if (i != (sequentialCount - 1))
        {
            if (memcmp(states[i].keys, states[i + 1].keys, sizeof(u64) * 4) == 0 && states[i].modifiers == states[i + 1].modifiers)
            {
                hiddbgSetKeyboardAutoPilotState(&dummyKeyboardState);
                runtime_sleep(pollRate * 1e+6L);
            }
        }
        else
        {
            hiddbgSetKeyboardAutoPilotState(&dummyKeyboardState);
            runtime_sleep(pollRate * 1e+6L);
        }
    }

    hiddbgUnsetKeyboardAutoPilotState();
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

    initController();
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

