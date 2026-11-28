#include <switch.h>
#include "commands.h"
#include "transport.h"
#include "util.h"
#include "legacy_usb_io.h"

extern bool echoCommands;
bool legacyUsbFast=false;
static char line[BOTBASE_LINE_CAP];

static size_t usb_read_native(void* context,void* data,size_t size)
{
    (void)context;return usbCommsRead(data,size);
}
static size_t usb_write_native(void* context,const void* data,size_t size)
{
    (void)context;return usbCommsWrite(data,size);
}
static LegacyUsbIo io={.read=usb_read_native,.write=usb_write_native};
void sendUsbResponse(USBResponse response)
{
    (void)legacy_usb_send(&io,response.data,response.size);
}
static bool usb_write(void* context,const void* data,size_t size)
{
    return legacy_usb_send(context,data,size);
}
void usbMainLoop(void)
{
    flashLed();
    while(true){
        size_t payload=0;
        LegacyUsbResult result=legacy_usb_receive(&io,line,&payload);
        if(result==LEGACY_USB_READY){
            response_bind((ResponseSink){.binary=true,.write=usb_write,.context=&io});
            botbase_dispatch_line(line);
            if(echoCommands && !io.faulted)response_echo(line,payload+3);
            if(!response_unbind())io.faulted=true;
            if(io.faulted)result=LEGACY_USB_FAULT;
        }
        uint64_t delay=legacy_usb_delay_ns(legacyUsbFast,result,mainLoopSleepTime);
        if(!legacyUsbFast || delay)svcSleepThread(delay);
    }
}
