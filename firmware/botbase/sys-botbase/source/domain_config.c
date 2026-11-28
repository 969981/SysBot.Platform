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

/* config command handlers; dispatch is owned by command_registry.def. */

int command_configure(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 3)
            return 0;

        if (!strcmp(argv[1], "mainLoopSleepTime")) {
            u64 time = parseStringToInt(argv[2]);
            mainLoopSleepTime = time;
        }

        if (!strcmp(argv[1], "buttonClickSleepTime")) {
            u64 time = parseStringToInt(argv[2]);
            buttonClickSleepTime = time;
        }

        if (!strcmp(argv[1], "echoCommands")) {
            u64 shouldActivate = parseStringToInt(argv[2]);
            echoCommands = shouldActivate != 0;
        }

        if (!strcmp(argv[1], "printDebugResultCodes")) {
            u64 shouldActivate = parseStringToInt(argv[2]);
            debugResultCodes = shouldActivate != 0;
        }

        if (!strcmp(argv[1], "keySleepTime")) {
            u64 keyTime = parseStringToInt(argv[2]);
            keyPressSleepTime = keyTime;
        }

        if (!strcmp(argv[1], "fingerDiameter")) {
            u32 fDiameter = (u32)parseStringToInt(argv[2]);
            fingerDiameter = fDiameter;
        }

        if (!strcmp(argv[1], "pollRate")) {
            u64 fPollRate = parseStringToInt(argv[2]);
            pollRate = fPollRate;
        }

        if (!strcmp(argv[1], "freezeRate")) {
            u64 fFreezeRate = parseStringToInt(argv[2]);
            freezeRate = fFreezeRate;
        }

        /* New opt-in settings; original configure commands and no-ACK wire unchanged. */
        if (!strcmp(argv[1], "freezeBatchExperimental") &&
            (!strcmp(argv[2],"0") || !strcmp(argv[2],"1"))) {
            freeze_worker_configure(!strcmp(argv[2],"1"));
        }
        if (!strcmp(argv[1], "freezeStats") && !strcmp(argv[2],"1")) {
            freeze_worker_log_stats();
        }
        if (!strcmp(argv[1], "freezeProfile") &&
            (!strcmp(argv[2],"0") || !strcmp(argv[2],"1"))) {
            freeze_worker_profile_configure(!strcmp(argv[2],"1"));
        }
        if (!strcmp(argv[1], "freezeProfileStats") && !strcmp(argv[2],"1")) {
            freeze_worker_profile_log();
        }

        if (!strcmp(argv[1], "freezePauseSticky") &&
            (!strcmp(argv[2],"0") || !strcmp(argv[2],"1"))) {
            freeze_worker_pause_configure(!strcmp(argv[2],"1"));
        }
        if (!strcmp(argv[1], "freezePauseStats") && !strcmp(argv[2],"1")) {
            freeze_worker_pause_log();
        }
        if (!strcmp(argv[1], "freezePauseAbandonEmpty") && !strcmp(argv[2],"1")) {
            freeze_worker_pause_abandon_empty();
        }

        if (!strcmp(argv[1], "readUnlockExperimental") &&
            (!strcmp(argv[2],"0") || !strcmp(argv[2],"1"))) {
            response_read_unlock_configure(!strcmp(argv[2],"1"));
        }

        if (!strcmp(argv[1], "controllerType")) {
            detachController();
            u8 fControllerType = (u8)parseStringToInt(argv[2]);
            controllerInitializedType = fControllerType;
        }
    return 0;
}
