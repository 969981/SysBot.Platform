#include <switch.h>
#include <string.h>
#include <stdio.h>
#include "commands.h"
#include "transport.h"
#include "util.h"

extern bool echoCommands;
static bool faulted;
static bool replied;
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
    replied = true;
    if (usbCommsWrite(header, sizeof(header)) != sizeof(header) ||
        (response.size && usbCommsWrite(response.data, response.size) != response.size))
        faulted = true;
}

void botbase_usb_reply_bytes(const void* data, size_t size)
{
    USBResponse response = { .size = size, .data = (void*)data };
    sendUsbResponse(response);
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
        bool expects = botbase_expects_reply(line);
        replied = false;
        botbase_dispatch_line(line);
        if (expects && !replied && !faulted)
        {
            USBResponse empty = { .size = 0, .data = NULL };
            sendUsbResponse(empty);
        }
        if (echoCommands && !faulted)
        {
            USBResponse echo = { .size = payload + 3, .data = line };
            sendUsbResponse(echo);
        }
        svcSleepThread(mainLoopSleepTime * 1000000L);
    }
}
