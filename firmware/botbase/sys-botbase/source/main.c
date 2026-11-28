#include <string.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/types.h>
#include <sys/socket.h>
#include <sys/errno.h>
#include <arpa/inet.h>
#include <unistd.h>
#include <math.h>
#include <switch.h>
#include "runtime.h"
#include "dispatcher.h"
#include "response.h"
#include "args.h"
#include "util.h"
#include "freeze.h"
#include <poll.h>
#include <time.h>
#include "ntp.h"
#include "transport.h"
#include "freeze2_profile.h"

#define TITLE_ID 0x430000000000000B
#define HEAP_SIZE 0x00480000
#define THREAD_SIZE 0x1A000

bool isUSB(void);
bool handle_connection(void);
void handle_disconnect(void);
bool usb = false;
static bool binary_v2 = false;
static bool dual_v2 = false;
static bool binary_writes=false,binary_hid=false,binary_freeze=false,binary_freeze2=false,binary_freeze2_screen=false,binary_freeze2_rearm=false;
static bool usb_initialized=false, socket_initialized=false;
static Result transport_init_result;
int fd_count = 0;

// we aren't an applet
u32 __nx_applet_type = AppletType_None;
TimeServiceType __nx_time_service_type = TimeServiceType_System;

// we override libnx internals to do a minimal init
void __libnx_initheap(void)
{
    static u8 inner_heap[HEAP_SIZE];
    extern void* fake_heap_start;
    extern void* fake_heap_end;

    // Configure the newlib heap.
    fake_heap_start = inner_heap;
    fake_heap_end = inner_heap + sizeof(inner_heap);
}

void __appInit(void)
{
    Result rc;
    svcSleepThread(20000000000L);

    rc = smInitialize();
    if (R_FAILED(rc))
        fatalThrow(rc);

    if (hosversionGet() == 0) {
        rc = setsysInitialize();
        if (R_SUCCEEDED(rc)) {
            SetSysFirmwareVersion fw;
            rc = setsysGetFirmwareVersion(&fw);
            if (R_SUCCEEDED(rc))
                hosversionSet(MAKEHOSVERSION(fw.major, fw.minor, fw.micro));
            setsysExit();
        }
    }

    rc = timeInitialize();
    if (R_FAILED(rc))
    {
        timeExit();
        __nx_time_service_type = TimeServiceType_User;
        rc = timeInitialize();
        if (R_FAILED(rc))
            fatalThrow(rc);
    }

    rc = pmdmntInitialize();
    if (R_FAILED(rc))
        fatalThrow(rc);

    rc = ldrDmntInitialize();
    if (R_FAILED(rc))
        fatalThrow(rc);

    rc = pminfoInitialize();
    if (R_FAILED(rc))
        fatalThrow(rc);

    rc = fsInitialize();
    if (R_FAILED(rc))
        fatalThrow(rc);

    rc = fsdevMountSdmc();
    if (R_FAILED(rc))
        fatalThrow(rc);

    bool success = handle_connection();
    if (!success)
        fatalThrow(transport_init_result);

    rc = capsscInitialize();
    if (R_FAILED(rc))
        fatalThrow(rc);

    rc = viInitialize(ViServiceType_Default);
    if (R_FAILED(rc))
        fatalThrow(rc);
}

void __appExit(void)
{
    smExit();
    timeExit();
    pmdmntExit();
    ldrDmntExit();
    pminfoExit();
    handle_disconnect();
    capsscExit();
    viExit();
}

int main(void)
{
    if (!runtime_start()) return 1;
    if (binary_v2) sbp2MainLoop(usb,dual_v2,binary_writes,binary_hid,binary_freeze,binary_freeze2,binary_freeze2_screen,binary_freeze2_rearm);
    else if (usb) usbMainLoop();
    else wifiMainLoop();
    runtime_stop();
    return 0;
}

void botbase_send_text(const char* text) { response_text(text); }

bool isUSB(void)
{
    char str[64] = {0};
    FILE* config = fopen("sdmc:/atmosphere/contents/430000000000000B/config.cfg", "r");
    if (config)
    {
        if (fgets(str, sizeof(str), config)) str[strcspn(str, "\r\n")] = 0;
        fclose(config);
        strlwr(str);
        const char* suffix=NULL;
        if(!strncmp(str,"wifi2",5)||!strncmp(str,"dual2",5))suffix=str+5;
        else if(!strncmp(str,"usb2",4))suffix=str+4;
        Freeze2Profile f2=f2_profile(suffix,!strncmp(str,"usb2",4),!strncmp(str,"dual2",5));
        if(suffix && (!*suffix||!strcmp(suffix,"-write")||!strcmp(suffix,"-hid")||!strcmp(suffix,"-write-hid")||!strcmp(suffix,"-write-freeze")||!strcmp(suffix,"-write-hid-freeze")||f2.enabled)){
            binary_v2=true;binary_writes=strstr(suffix,"-write")!=NULL;binary_hid=strstr(suffix,"-hid")!=NULL;binary_freeze=strstr(suffix,"-freeze")!=NULL;binary_freeze2=f2.enabled;binary_freeze2_screen=f2.screen;binary_freeze2_rearm=f2.rearm;
            dual_v2=!strncmp(str,"dual2",5);
            return strncmp(str,"wifi2",5)!=0;
        }
        if(!strcmp(str,"wifi"))return false;
    }
    return true;
}

bool handle_connection()
{
    Result rc;
    usb = isUSB();
    bool ok=true;
    if (usb || dual_v2) {
        rc=usbCommsInitialize();usb_initialized=R_SUCCEEDED(rc);ok=usb_initialized;
    }
    if (ok && (!usb || dual_v2)) {
        rc=socketInitializeDefault();socket_initialized=R_SUCCEEDED(rc);ok=socket_initialized;
    }
    fsExit();
    fsdevUnmountAll();
    if(!ok){transport_init_result=rc;handle_disconnect();}
    return ok;
}

/* Only called by the sole USB transport worker after serve() fully unwinds.
 * libnx closes/disables interfaces and cancels endpoint transfers during exit.
 * This is experimental: physical reenumeration and cancellation results must
 * still be measured; never reuse an old SBP/2 epoch or replay a request. */
bool botbase_usb_rearm(void)
{
    if(!usb_initialized||!binary_freeze2_rearm||dual_v2||atomic_load(&runtimeStopping))return false;
    usbCommsExit();usb_initialized=false;
    runtime_sleep(1000000000ULL);
    if(atomic_load(&runtimeStopping))return false;
    Result rc=usbCommsInitialize();
    usb_initialized=R_SUCCEEDED(rc);
    return usb_initialized;
}

void handle_disconnect()
{
    if(usb_initialized){usbCommsExit();usb_initialized=false;}
    if(socket_initialized){socketExit();socket_initialized=false;}
}

bool isConnectedToInternet(USBResponse* response)
{
    Result res = nifmInitialize(NifmServiceType_User);
    if (R_FAILED(res))
    {
        sendResult(0, response);
        return false;
    }

    NifmInternetConnectionStatus status;
    res = nifmGetInternetConnectionStatus(NULL, NULL, &status);
    if (R_FAILED(res) || status != NifmInternetConnectionStatus_Connected)
    {
        sendResult(0, response);
        nifmExit();
        return false;
    }

    return true;
}

void sendResult(uint16_t success, USBResponse* response)
{
    (void)response;
    response_clock_status(success);
}
