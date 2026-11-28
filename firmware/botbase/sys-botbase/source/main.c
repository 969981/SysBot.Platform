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

#define TITLE_ID 0x430000000000000B
#define HEAP_SIZE 0x00480000
#define THREAD_SIZE 0x1A000

Thread freezeThread, touchThread, keyboardThread, clickThread;

// prototype thread functions to give the illusion of cleanliness
void sub_freeze(void* arg);
void sub_touch(void* arg);
void sub_key(void* arg);
void sub_click(void* arg);
void usbMainLoop();
void wifiMainLoop();
bool isUSB();
bool handle_connection();
void handle_disconnect();
bool isConnectedToInternet(USBResponse* response);
void sendResult(uint16_t success, USBResponse* response);

// locks for thread
Mutex freezeMutex, touchMutex, keyMutex, clickMutex;

// events for releasing or idling threads
FreezeThreadState freeze_thr_state = Active;
u8 clickThreadState = 0; // 1 = break thread
// key and touch events currently being processed
KeyData currentKeyEvent = { 0 };
TouchData currentTouchEvent = { 0 };
char* currentClick = NULL;
bool usb = false;

// for cancelling the touch/click thread
u8 touchToken = 0;
u8 clickToken = 0;

// fd counters and max size
int fd_count = 0;
int fd_size = 5;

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
        fatalThrow(rc);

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

u64 mainLoopSleepTime = 50;
u64 freezeRate = 3;
bool debugResultCodes = false;
bool echoCommands = false;

void makeTouch(HidTouchState* state, u64 sequentialCount, u64 holdTime, bool hold)
{
    mutexLock(&touchMutex);
    memset(&currentTouchEvent, 0, sizeof(currentTouchEvent));
    currentTouchEvent.states = state;
    currentTouchEvent.sequentialCount = sequentialCount;
    currentTouchEvent.holdTime = holdTime;
    currentTouchEvent.hold = hold;
    currentTouchEvent.state = 1;
    mutexUnlock(&touchMutex);
}

void makeKeys(HiddbgKeyboardAutoPilotState* states, u64 sequentialCount)
{
    mutexLock(&keyMutex);
    memset(&currentKeyEvent, 0, sizeof(currentKeyEvent));
    currentKeyEvent.states = states;
    currentKeyEvent.sequentialCount = sequentialCount;
    currentKeyEvent.state = 1;
    mutexUnlock(&keyMutex);
}

void makeClickSeq(char* seq)
{
    mutexLock(&clickMutex);
    currentClick = seq;
    mutexUnlock(&clickMutex);
}

int main()
{
    Result rc;
    initFreezes();

    // freeze thread
    mutexInit(&freezeMutex);
    rc = threadCreate(&freezeThread, sub_freeze, (void*)&freeze_thr_state, NULL, THREAD_SIZE, 0x2C, -2);
    if (R_SUCCEEDED(rc))
        rc = threadStart(&freezeThread);

    // touch thread
    mutexInit(&touchMutex);
    rc = threadCreate(&touchThread, sub_touch, (void*)&currentTouchEvent, NULL, THREAD_SIZE, 0x2C, -2);
    if (R_SUCCEEDED(rc))
        rc = threadStart(&touchThread);

    // key thread
    mutexInit(&keyMutex);
    rc = threadCreate(&keyboardThread, sub_key, (void*)&currentKeyEvent, NULL, THREAD_SIZE, 0x2C, -2);
    if (R_SUCCEEDED(rc))
        rc = threadStart(&keyboardThread);

    // click sequence thread
    mutexInit(&clickMutex);
    rc = threadCreate(&clickThread, sub_click, (void*)currentClick, NULL, THREAD_SIZE, 0x2C, -2);
    if (R_SUCCEEDED(rc))
        rc = threadStart(&clickThread);

    if (usb)
        usbMainLoop();
    else wifiMainLoop();

    if (R_SUCCEEDED(rc))
    {
        freeze_thr_state = Exit;
        threadWaitForExit(&freezeThread);
        threadClose(&freezeThread);
        currentTouchEvent.state = 3;
        threadWaitForExit(&touchThread);
        threadClose(&touchThread);
        currentKeyEvent.state = 3;
        threadWaitForExit(&keyboardThread);
        threadClose(&keyboardThread);
        clickThreadState = 1;
        threadWaitForExit(&clickThread);
    }

    clearFreezes();
    freeFreezes();
    return 0;
}

/* Shared command dispatch, independent of the active transport. */
void botbase_dispatch_line(char* line)
{
    mutexLock(&freezeMutex);
    parseArgs(line, &argmain);
    if (getFreezeCount(false) == 0) freeze_thr_state = Idle;
    mutexUnlock(&freezeMutex);
}

void botbase_send_text(const char* text) { response_text(text); }

void sub_freeze(void* arg)
{
    u64 heap_base;
    u64 tid_now = 0;
    u64 pid = 0;
    bool wait_su = false;
    int freezecount = 0;

IDLE:while (freezecount == 0)
{
    if (*(FreezeThreadState*)arg == Exit)
        break;

    // do nothing
    svcSleepThread(1e+9L);
    freezecount = getFreezeCount(false);
}

while (1)
{
    if (*(FreezeThreadState*)arg == Exit)
        break;

    if (*(FreezeThreadState*)arg == Idle) // no freeze
    {
        mutexLock(&freezeMutex);
        freeze_thr_state = Active;
        mutexUnlock(&freezeMutex); // stupid but it works so is it really stupid? (yes)
        freezecount = 0;
        wait_su = false;
        goto IDLE;
    }
    else if (*(FreezeThreadState*)arg == Pause)
    {
        svcSleepThread(1e+8L); //1s
        continue;
    }

    mutexLock(&freezeMutex);
    attach();
    heap_base = getHeapBase(debughandle);
    pmdmntGetApplicationProcessId(&pid);
    tid_now = getTitleId(pid);
    detach();

    // don't freeze on startup of new tid to remove any chance of save corruption
    if (tid_now == 0)
    {
        mutexUnlock(&freezeMutex);
        svcSleepThread(1e+10L);
        wait_su = true;
        continue;
    }

    if (wait_su)
    {
        mutexUnlock(&freezeMutex);
        svcSleepThread(3e+10L);
        wait_su = false;
        mutexLock(&freezeMutex);
    }

    if (heap_base > 0)
    {
        attach();
        for (int j = 0; j < FREEZE_DIC_LENGTH; j++)
        {
            if (freezes[j].state == 1 && freezes[j].titleId == tid_now)
            {
                writeMem(heap_base + freezes[j].address, freezes[j].size, freezes[j].vData);
            }
        }
        detach();
    }

    mutexUnlock(&freezeMutex);
    svcSleepThread(freezeRate * 1e+6L);
    tid_now = 0;
    pid = 0;
}
}

void sub_touch(void* arg)
{
    while (1)
    {
        TouchData* touchPtr = (TouchData*)arg;
        if (touchPtr->state == 1)
        {
            mutexLock(&touchMutex); // don't allow any more assignments to the touch var (will lock the main thread)
            touch(touchPtr->states, touchPtr->sequentialCount, touchPtr->holdTime, touchPtr->hold, &touchToken);
            free(touchPtr->states);
            touchPtr->state = 0;
            mutexUnlock(&touchMutex);
        }

        svcSleepThread(1e+6L);

        touchToken = 0;

        if (touchPtr->state == 3)
            break;
    }
}

void sub_key(void* arg)
{
    while (1)
    {
        KeyData* keyPtr = (KeyData*)arg;
        if (keyPtr->state == 1)
        {
            mutexLock(&keyMutex);
            key(keyPtr->states, keyPtr->sequentialCount);
            free(keyPtr->states);
            keyPtr->state = 0;
            mutexUnlock(&keyMutex);
        }

        svcSleepThread(1e+6L);

        if (keyPtr->state == 3)
            break;
    }
}

void sub_click(void* arg)
{
    while (1)
    {
        if (clickThreadState == 1)
            break;

        if (currentClick != NULL)
        {
            mutexLock(&clickMutex);
            clickSequence(currentClick, &clickToken);
            free(currentClick); currentClick = NULL;
            mutexUnlock(&clickMutex);
            /* No unsolicited completion frame on an untagged connection. */
        }

        clickToken = 0;
        svcSleepThread(1e+6L);
    }
}

bool isUSB()
{
    char str[16] = {0};
    FILE* config = fopen("sdmc:/atmosphere/contents/430000000000000B/config.cfg", "r");
    if (config)
    {
        if (fgets(str, sizeof(str), config)) str[strcspn(str, "\r\n")] = 0;
        fclose(config);
        if (strcmp(strlwr(str), "wifi") == 0)
            return false;
    }
    return true;
}

bool handle_connection()
{
    Result rc;
    usb = isUSB();
    if (usb)
        rc = usbCommsInitialize();
    else rc = socketInitializeDefault();

    fsExit();
    fsdevUnmountAll();

    if (R_FAILED(rc))
        return false;
    return true;
}

void handle_disconnect()
{
    if (usb)
        usbCommsExit();
    else socketExit();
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
