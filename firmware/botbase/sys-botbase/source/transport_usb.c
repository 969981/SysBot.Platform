#include <switch.h>
#include <string.h>
#include <stdio.h>
#include "commands.h"
#include "transport.h"
#include "util.h"

extern bool echoCommands;
static bool faulted;
static char line[BOTBASE_LINE_CAP];

void sendUsbResponse(USBResponse response)
{
    uint8_t header[4];
    if (faulted) return;
    if (!botbase_response_header(response.size, header) ||
        (response.size && response.data == NULL))
    {
        /* A recognized query still receives a complete empty error frame. */
        memset(header, 0, sizeof(header));
        response.size = 0;
    }
    if (usbCommsWrite(header, sizeof(header)) != sizeof(header) ||
        (response.size && usbCommsWrite(response.data, response.size) != response.size))
        faulted = true;
}

static bool usb_write(void* context, const void* data, size_t size)
{
    (void)context;
    USBResponse response = { .size = size, .data = (void*)data };
    sendUsbResponse(response);
    return !faulted;
}

void usbMainLoop(void)
{
    flashLed();
    while (true)
    {
        if (faulted)
        {
            /* Untagged stream cannot safely be resynchronized after a malformed
             * header/partial transfer. Require sysmodule restart, never replay. */
            svcSleepThread(1000000000L);
            continue;
        }
        uint8_t header[4];
        size_t got = usbCommsRead(header, sizeof(header));
        if (got == 0)
        {
            svcSleepThread(mainLoopSleepTime * 1000000L);
            continue;
        }
        size_t payload;
        if (got != sizeof(header) || !botbase_usb_request_size(header, &payload))
        {
            faulted = true;
            continue;
        }
        got = usbCommsRead(line, payload);
        if (got != payload || !botbase_valid_payload(line, payload))
        {
            faulted = true;
            continue;
        }
        line[payload] = '\r';
        line[payload + 1] = '\n';
        line[payload + 2] = 0;
        response_bind((ResponseSink){ .binary = true, .write = usb_write, .context = NULL });
        botbase_dispatch_line(line);
        if (echoCommands && !faulted) response_echo(line, payload + 3);
        if (!response_unbind()) faulted = true;
        svcSleepThread(mainLoopSleepTime * 1000000L);
    }
}
