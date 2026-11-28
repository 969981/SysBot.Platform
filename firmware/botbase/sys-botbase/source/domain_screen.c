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
#include "sbp2_screen.h"
#include "sbp2_write.h"

/* screen command handlers; dispatch is owned by command_registry.def.
 * Share capture only: Legacy accepts raw successful bytes; SBP/2 also
 * validates JPEG and adds a length prefix. */
static bool capture_screen(uint8_t* buffer,size_t capacity,u64* size)
{
    *size=0;
    Result rc=capsscCaptureForDebug(buffer,capacity,size);
    if(R_FAILED(rc) || *size>capacity){*size=0;return false;}
    return true;
}

int command_pixelPeek(int argc, char** argv)
{
    (void)argc; (void)argv;

        //errors with 0x668CE, unless debugunit flag is patched
        u64 bSize = 0x7D000;
        unsigned char* buf = malloc(bSize);
        if (!buf) { response_empty(); return 0; }
        u64 outSize = 0;

        (void)capture_screen(buf,bSize,&outSize);
        response_bytes(buf, outSize, false);

        free(buf);
    return 0;
}

int command_screenOff(int argc, char** argv)
{
    (void)argc; (void)argv;

        ViDisplay temp_display;
        Result rc = viOpenDisplay("Internal", &temp_display);
        if (R_FAILED(rc))
            rc = viOpenDefaultDisplay(&temp_display);
        if (R_SUCCEEDED(rc))
        {
            rc = viSetDisplayPowerState(&temp_display, ViPowerState_NotScanning); // not scanning keeps the screen on but does not push new pixels to the display. Battery save is non-negligible and should be used where possible
            svcSleepThread(1e+6l);
            viCloseDisplay(&temp_display);

            rc = lblInitialize();
            if (R_FAILED(rc))
                fatalThrow(rc);
            lblSwitchBacklightOff(1ul);
            lblExit();
        }
    return 0;
}

int command_screenOn(int argc, char** argv)
{
    (void)argc; (void)argv;

        ViDisplay temp_display;
        Result rc = viOpenDisplay("Internal", &temp_display);
        if (R_FAILED(rc))
            rc = viOpenDefaultDisplay(&temp_display);
        if (R_SUCCEEDED(rc))
        {
            rc = viSetDisplayPowerState(&temp_display, ViPowerState_On);
            svcSleepThread(1e+6l);
            viCloseDisplay(&temp_display);

            rc = lblInitialize();
            if (R_FAILED(rc))
                fatalThrow(rc);
            lblSwitchBacklightOn(1ul);
            lblExit();
        }
    return 0;
}

/* The caller owns a budgeted response lease. No second large allocation.
 * Capture into the aligned allocation start, then prepend the actual size. */
bool sbp2_capture_jpeg(uint8_t* out,size_t capacity)
{
    if(!out||capacity!=SBP2_SCREEN_CAP)return false;
    u64 size=0;
    if(!capture_screen(out,SBP2_JPEG_CAP,&size)||!sbp2_jpeg_valid(out,(size_t)size))return false;
    memmove(out+4,out,(size_t)size);sw_put32(out,(uint32_t)size);return true;
}
