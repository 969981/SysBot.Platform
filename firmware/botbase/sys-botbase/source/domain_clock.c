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

/* clock command handlers; dispatch is owned by command_registry.def. */

int command_getSwitchTime(int argc, char** argv)
{
    (void)argc; (void)argv;
    USBResponse response;

        time_t posix = 0;
        Result res = timeGetCurrentTime(TimeType_UserSystemClock, (u64*)&posix);
        if (R_FAILED(res))
        {
            sendResult(0, &response);
            return 0;
        }

        struct tm* time = localtime(&posix);
        if (!time) { response_clock_status(0); return 0; }
        if (time->tm_year >= 160)
        {
            time->tm_year = 100;
            time->tm_mon = 0;
            time->tm_mday = 1;

            res = timeSetCurrentTime(TimeType_NetworkSystemClock, mktime(time));
            if (R_FAILED(res))
            {
                sendResult(0, &response);
                return 0;
            }

            posix = mktime(time);
        }

        response_clock_time(posix);
    return 0;
}

int command_setSwitchTime(int argc, char** argv)
{
    (void)argc; (void)argv;
    USBResponse response;

        if (argc != 2)
            return 0;

        time_t input = (time_t)strtoull(argv[1], NULL, 10);
        struct tm* toSet = localtime(&input);
        if (!toSet || toSet->tm_year >= 160)
        {
            response_i32(0); /* Preserve legacy four-byte USB rejection. */
            return 0;
        }

        Result res = timeSetCurrentTime(TimeType_NetworkSystemClock, input);
        if (R_FAILED(res))
        {
            sendResult(0, &response);
            return 0;
        }

        sendResult(1, &response);
    return 0;
}

int command_resetSwitchTime(int argc, char** argv)
{
    (void)argc; (void)argv;
    USBResponse response;

        bool sync;
        Result res = setsysInitialize();
        if (R_FAILED(res))
        {
            sendResult(0, &response);
            return 0;
        }

        res = setsysIsUserSystemClockAutomaticCorrectionEnabled(&sync);
        if (R_FAILED(res) || !sync)
        {
            setsysExit();
            sendResult(0, &response);
            return 0;
        }

        setsysExit();
        if (!isConnectedToInternet(&response))
            return 0;

        time_t ntp = ntpGetTime();
        res = timeSetCurrentTime(TimeType_NetworkSystemClock, ntp);
        if (R_FAILED(res)) { sendResult(0, &response); return 0; }

        sendResult(1, &response);
    return 0;
}
