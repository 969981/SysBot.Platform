#include "runtime.h"
#include "freeze.h"
#include "dispatcher.h"
#include "args.h"
#include "transport.h"
#include "response.h"
#include <stdlib.h>
#include <string.h>

#define THREAD_SIZE 0x1A000
Mutex freezeMutex, touchMutex, keyMutex, clickMutex;
FreezeThreadState freeze_thr_state = Idle;
atomic_bool runtimeStopping = false;
atomic_uchar touchToken = 0, clickToken = 0;
u64 mainLoopSleepTime = 50, freezeRate = 3;
bool debugResultCodes = false, echoCommands = false;
TouchData currentTouchEvent;
KeyData currentKeyEvent;
char* currentClick;
static Thread workers[4];
static bool created[4], started[4];
static bool initialized;
typedef void (*WorkerEntry)(void*);

void runtime_sleep(u64 ns)
{
    while (ns && !atomic_load(&runtimeStopping)) {
        u64 chunk = ns > 100000000ULL ? 100000000ULL : ns;
        svcSleepThread(chunk); ns -= chunk;
    }
}

bool runtime_start(void)
{
    if (initialized) return false;
    atomic_store(&runtimeStopping, false);
    atomic_store(&touchToken,0); atomic_store(&clickToken,0);
    mutexInit(&freezeMutex); mutexInit(&touchMutex); mutexInit(&keyMutex); mutexInit(&clickMutex);
    freeze_thr_state = Idle;
    freeze_worker_reset();
    initFreezes();
    if (!freezes) return false;
    initialized = true;
    WorkerEntry entries[] = {freeze_worker,touch_worker,key_worker,click_worker};
    for (int i=0;i<4;i++) {
        Result rc=threadCreate(&workers[i],entries[i],NULL,NULL,THREAD_SIZE,0x2C,-2);
        if (R_FAILED(rc)) { runtime_stop(); return false; }
        created[i]=true;
        rc=threadStart(&workers[i]);
        if (R_FAILED(rc)) { runtime_stop(); return false; }
        started[i]=true;
    }
    return true;
}

void runtime_stop(void)
{
    if (!initialized) return;
    atomic_store(&runtimeStopping,true);
    atomic_store(&touchToken,1); atomic_store(&clickToken,1);
    for(int i=3;i>=0;i--) {
        if(started[i]) threadWaitForExit(&workers[i]);
        if(created[i]) threadClose(&workers[i]);
        started[i]=created[i]=false;
    }
    free(currentTouchEvent.states); memset(&currentTouchEvent,0,sizeof(currentTouchEvent));
    free(currentKeyEvent.states); memset(&currentKeyEvent,0,sizeof(currentKeyEvent));
    free(currentClick); currentClick=NULL;
    detachController();
    detach();
    freeze_worker_reset();
    clearFreezes(); freeFreezes();
    initialized=false;
}

void botbase_dispatch_line(char* line)
{
    uint64_t token=freeze_profile_dispatch_token();
    uint64_t start=token?armGetSystemTick():0;
    mutexLock(&freezeMutex);
    uint64_t acquired=token?armGetSystemTick():0;
    if(!atomic_load(&runtimeStopping)){
        response_defer_begin();
        parseArgs(line,&argmain);
        if(getFreezeCount(false)==0) freeze_thr_state=Idle;
        if(token)freeze_profile_dispatch_record(token,line,armTicksToNs(acquired-start),
            armTicksToNs(armGetSystemTick()-acquired));
    }else if(getFreezeCount(false)==0) freeze_thr_state=Idle;
    mutexUnlock(&freezeMutex);
    /* Legacy transport still owns the single bound sink until unbind.
     * Only an immutable, completed read buffer may survive this lock. */
    response_defer_flush();
}
