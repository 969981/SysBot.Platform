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

/* screen command handlers; dispatch is owned by command_registry.def. */

int command_pixelPeek(int argc, char** argv)
{
    (void)argc; (void)argv;

        //errors with 0x668CE, unless debugunit flag is patched
        u64 bSize = 0x7D000;
        unsigned char* buf = malloc(bSize);
        if (!buf) { response_empty(); return 0; }
        u64 outSize = 0;

        Result rc = capsscCaptureForDebug(buf, bSize, &outSize);

        if (R_FAILED(rc) && debugResultCodes)
            printf("capssc, 1204: %d\n", rc);

        if (R_FAILED(rc) || outSize > bSize) outSize = 0;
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
