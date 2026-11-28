#include <switch.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include "runtime.h"
#include "util.h"
#include "freeze.h"
#include "ntp.h"
#include "transport.h"
#include "response.h"

/* hid command handlers; dispatch is owned by command_registry.def. */

int command_click(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 2)
            return 0;
        HidNpadButton key = parseStringToButton(argv[1]);
        click(key);
    return 0;
}

int command_clickSeq(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 2)
            return 0;

        u64 sizeArg = strlen(argv[1]) + 1;
        char* seqNew = malloc(sizeArg);
        if (seqNew == NULL) {
            /* no ACK on legacy mutation failure */
            return 0;
        }
        strcpy(seqNew, argv[1]);
        makeClickSeq(seqNew);
    return 0;
}

int command_clickCancel(int argc, char** argv)
{
    (void)argc; (void)argv;
clickToken = 1;
    return 0;
}

int command_press(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 2)
            return 0;
        HidNpadButton key = parseStringToButton(argv[1]);
        press(key);
    return 0;
}

int command_release(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 2)
            return 0;
        HidNpadButton key = parseStringToButton(argv[1]);
        release(key);
    return 0;
}

int command_setStick(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 4)
            return 0;

        int side = 0;
        if (!strcmp(argv[1], "LEFT")) {
            side = JOYSTICK_LEFT;
        }
        else if (!strcmp(argv[1], "RIGHT")) {
            side = JOYSTICK_RIGHT;
        }
        else {
            return 0;
        }

        int dxVal = strtol(argv[2], NULL, 0);
        if (dxVal > JOYSTICK_MAX) dxVal = JOYSTICK_MAX; //0x7FFF
        if (dxVal < JOYSTICK_MIN) dxVal = JOYSTICK_MIN; //-0x8000
        int dyVal = strtol(argv[3], NULL, 0);
        if (dyVal > JOYSTICK_MAX) dyVal = JOYSTICK_MAX;
        if (dyVal < JOYSTICK_MIN) dyVal = JOYSTICK_MIN;

        setStickState(side, dxVal, dyVal);
    return 0;
}

int command_detachController(int argc, char** argv)
{
    (void)argc; (void)argv;

        detachController();
    return 0;
}

int command_touch(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 3 || argc % 2 == 0)
            return 0;

        u32 count = (argc - 1) / 2;
        HidTouchState* state = calloc(count, sizeof(HidTouchState));
        if (!state) return 0;
        u32 i, j = 0;
        for (i = 0; i < count; ++i)
        {
            state[i].diameter_x = state[i].diameter_y = fingerDiameter;
            state[i].x = (u32)parseStringToInt(argv[++j]);
            state[i].y = (u32)parseStringToInt(argv[++j]);
        }

        makeTouch(state, count, pollRate * 1e+6L, false);
    return 0;
}

int command_touchHold(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 4)
            return 0;

        HidTouchState* state = calloc(1, sizeof(HidTouchState));
        if (!state) return 0;
        state->diameter_x = state->diameter_y = fingerDiameter;
        state->x = (u32)parseStringToInt(argv[1]);
        state->y = (u32)parseStringToInt(argv[2]);
        u64 time = parseStringToInt(argv[3]);
        makeTouch(state, 1, time * 1e+6L, false);
    return 0;
}

int command_touchDraw(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 3 || argc % 2 == 0)
            return 0;

        u32 count = (argc - 1) / 2;
        HidTouchState* state = calloc(count, sizeof(HidTouchState));
        if (!state) return 0;
        u32 i, j = 0;
        for (i = 0; i < count; ++i)
        {
            state[i].diameter_x = state[i].diameter_y = fingerDiameter;
            state[i].x = (u32)parseStringToInt(argv[++j]);
            state[i].y = (u32)parseStringToInt(argv[++j]);
        }

        makeTouch(state, count, pollRate * 1e+6L * 2, true);
    return 0;
}

int command_touchCancel(int argc, char** argv)
{
    (void)argc; (void)argv;
touchToken = 1;
    return 0;
}

int command_key(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 2)
            return 0;

        u64 count = argc - 1;
        HiddbgKeyboardAutoPilotState* keystates = calloc(count, sizeof(HiddbgKeyboardAutoPilotState));
        if (!keystates) return 0;
        u64 i;
        for (i = 0; i < count; i++)
        {
            u8 key = (u8)parseStringToInt(argv[i + 1]);
            if (key < 4 || key > 231)
                continue;
            keystates[i].keys[key / 64] = 1UL << (key % 64);
            keystates[i].modifiers = 1024UL; //numlock
        }

        makeKeys(keystates, count);
    return 0;
}

int command_keyMod(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 3 || argc % 2 == 0)
            return 0;

        u32 count = (argc - 1) / 2;
        HiddbgKeyboardAutoPilotState* keystates = calloc(count, sizeof(HiddbgKeyboardAutoPilotState));
        if (!keystates) return 0;
        u64 i, j = 0;
        for (i = 0; i < count; i++)
        {
            u64 key = parseStringToInt(argv[++j]);
            u64 modifier = parseStringToInt(argv[++j]);
            if (key < 4 || key > 231 || modifier >= 32) continue;
            keystates[i].keys[key / 64] = 1UL << (key % 64);
            keystates[i].modifiers = BIT(modifier);
        }

        makeKeys(keystates, count);
    return 0;
}

int command_keyMulti(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 2)
            return 0;

        u64 count = argc - 1;
        HiddbgKeyboardAutoPilotState* keystate = calloc(1, sizeof(HiddbgKeyboardAutoPilotState));
        if (!keystate) return 0;
        u64 i;
        for (i = 0; i < count; i++)
        {
            u8 key = (u8)parseStringToInt(argv[i + 1]);
            if (key < 4 || key > 231)
                continue;
            keystate[0].keys[key / 64] |= 1UL << (key % 64);
        }

        makeKeys(keystate, 1);
    return 0;
}
