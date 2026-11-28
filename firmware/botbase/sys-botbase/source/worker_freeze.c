#include "runtime.h"
#include "freeze.h"
#include "process_session.h"
#include <stdint.h>

static bool freeze_stop(void* context)
{
    (void)context;
    return atomic_load(&runtimeStopping);
}
/* Require a stable observed process after absence/change; never reuse metadata
 * collected before the startup grace interval. */
void freeze_worker(void* arg)
{
    (void)arg;
    u64 last_pid=0,last_title=0;
    bool waiting=true;
    while(!atomic_load(&runtimeStopping)) {
        u64 delay=100000000;
        mutexLock(&freezeMutex);
        int active=getFreezeCount(false);
        if(freeze_thr_state==Idle && active>0) freeze_thr_state=Active;
        if(freeze_thr_state==Active && active>0) {
            u64 pid=0;
            if(R_FAILED(pmdmntGetApplicationProcessId(&pid))) pid=0;
            u64 title=pid?getTitleId(pid):0;
            if(!pid || !title) { waiting=true; last_pid=last_title=0; delay=1000000000; }
            else if(waiting || pid!=last_pid || title!=last_title) {
                waiting=false; last_pid=pid; last_title=title; delay=30000000000ULL;
            } else {
                ProcessSession process={0};
                if(process_session_begin_locked(&process)){
                    if(process.pid==pid){
                        u64 heap=getHeapBase(process.handle);
                        if(heap)(void)freeze_apply_cycle(heap,title,process_session_write,freeze_stop,&process);
                    }
                    process_session_end(&process);
                    delay=freezeRate*1000000ULL;
                }
            }
        } else if(freeze_thr_state==Idle) { waiting=true; last_pid=last_title=0; }
        mutexUnlock(&freezeMutex);
        runtime_sleep(delay?delay:1000000);
    }
}
