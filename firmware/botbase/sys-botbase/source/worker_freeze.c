#include "runtime.h"
#include "freeze.h"
#include <stdint.h>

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
        if(freeze_thr_state==Idle && getFreezeCount(false)>0) freeze_thr_state=Active;
        if(freeze_thr_state==Active && getFreezeCount(false)>0) {
            u64 pid=0;
            if(R_FAILED(pmdmntGetApplicationProcessId(&pid))) pid=0;
            u64 title=pid?getTitleId(pid):0;
            if(!pid || !title) { waiting=true; last_pid=last_title=0; delay=1000000000; }
            else if(waiting || pid!=last_pid || title!=last_title) {
                waiting=false; last_pid=pid; last_title=title; delay=30000000000ULL;
            } else if(attachProcess(pid)) {
                u64 current=0;
                if(R_SUCCEEDED(pmdmntGetApplicationProcessId(&current)) && current==pid) {
                    u64 heap=getHeapBase(debughandle);
                    if(heap) for(int i=0;i<FREEZE_DIC_LENGTH && !atomic_load(&runtimeStopping);i++) {
                        if(R_FAILED(pmdmntGetApplicationProcessId(&current)) || current!=pid) break;
                        FreezeBlock* b=&freezes[i];
                        if(b->state && b->titleId==title && b->address<=UINT64_MAX-heap &&
                           b->size && b->size-1<=UINT64_MAX-(heap+b->address))
                            writeMem(heap+b->address,b->size,b->vData);
                    }
                }
                detach();
                delay=freezeRate*1000000ULL;
            }
        } else if(freeze_thr_state==Idle) { waiting=true; last_pid=last_title=0; }
        mutexUnlock(&freezeMutex);
        runtime_sleep(delay?delay:1000000);
    }
}
