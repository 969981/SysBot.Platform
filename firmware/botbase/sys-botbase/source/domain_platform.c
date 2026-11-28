#include "performance_metrics.h"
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

/* platform command handlers; dispatch is owned by command_registry.def. */

int command_getProtocolVersion(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc == 1) botbase_send_text("1");
        return 0;
    return 0;
}

int command_getCapabilities(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc == 1)
            botbase_send_text(usb
                ? "platform=1;protocol=1;mode=usb;buildid8=1;freezecount32=1;icon=1;emptyerror=1;metrics=1"
                : "platform=1;protocol=1;mode=tcp;buildid8=1;icon=1;metrics=1");
        return 0;
    return 0;
}

int command_getPerformanceMetrics(int argc, char** argv)
{
    (void)argv;
    char text[243];
    if (argc == 1 && perf_format(text,sizeof(text))) response_text(text);
    return 0;
}
