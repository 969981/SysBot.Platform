#include "runtime.h"
#include "freeze.h"
#include <stdint.h>
#include <string.h>
#include "performance_metrics.h"

/* Require a stable observed process after absence/change; never reuse metadata
 * collected before the startup grace interval. */
void freeze_worker(void* arg)
{
    (void)arg;
    u64 last_pid=0,last_title=0;
    bool waiting=true;
    uint8_t verify[4096];
    while(!atomic_load(&runtimeStopping)) {
        u64 delay=100000000;
        mutexLock(&freezeMutex);
        runtime_freeze_sync_locked();
        if(freeze_thr_state==Idle && getFreezeCount(false)>0) freeze_thr_state=Active;
        if(freeze_thr_state==Active && getFreezeCount(false)>0) {
            u64 pid=0;
            if(R_FAILED(pmdmntGetApplicationProcessId(&pid))) pid=0;
            u64 title=pid?getTitleId(pid):0;
            if(!pid || !title) { waiting=true; last_pid=last_title=0; delay=1000000000; }
            else if(waiting || pid!=last_pid || title!=last_title) {
                waiting=false; last_pid=pid; last_title=title; delay=30000000000ULL;
            } else {
                u64 attached_pid=0;
                bool native=runtime_freeze_v2_live_locked();
                uint64_t start=perf_now(),bytes=0,writes=0,reads=0,error=0;
                uint64_t generation=runtime_freeze_generation_locked();
                bool verify_cycle=native&&runtime_freeze_needs_verify_locked(),ok=false;
                if(attachReadProcess(&attached_pid)) {
                    u64 current=0;
                    if(attached_pid==pid && R_SUCCEEDED(pmdmntGetApplicationProcessId(&current)) && current==pid && runtime_freeze_worker_pid_locked(attached_pid)) {
                        u64 heap=getHeapBase(debughandle),heap_size=0;
                        ok=heap!=0;
                        if(native&&(R_FAILED(svcGetInfo(&heap_size,InfoType_HeapRegionSize,debughandle,0))||!heap_size))ok=false;
                        if(ok) for(int i=0;i<FREEZE_DIC_LENGTH && !atomic_load(&runtimeStopping);i++) {
                            FreezeBlock* b=&freezes[i];
                            if(!b->state)continue;
                            bool valid=b->titleId==title && b->address<=UINT64_MAX-heap && b->size &&
                                b->size-1<=UINT64_MAX-(heap+b->address);
                            if(!native){if(valid)writeMem(heap+b->address,b->size,b->vData);continue;}
                            if(!valid||!b->vData||b->size>sizeof(verify)||b->address>=heap_size||b->size>heap_size-b->address||
                                !readProcessCurrent(attached_pid)){ok=false;error=1;break;}
                            writes++;
                            Result rc=svcWriteDebugProcessMemory(debughandle,b->vData,heap+b->address,b->size);
                            if(R_FAILED(rc)){ok=false;error=rc;break;}
                            bytes+=b->size;
                            if(verify_cycle){
                                reads++;
                                rc=readMem(verify,heap+b->address,b->size);
                                if(R_FAILED(rc)||memcmp(verify,b->vData,b->size)){ok=false;error=R_FAILED(rc)?rc:2;break;}
                            }
                        }
                        if(native&&(!readProcessCurrent(attached_pid)||atomic_load(&runtimeStopping)))ok=false;
                    }
                    detach();
                }
                if(native)runtime_freeze_worker_record_locked(armTicksToNs(perf_now()-start),bytes,writes,reads,ok,error?error:ok?0:1,verify_cycle?generation:0);
                delay=freezeRate*1000000ULL;
            }
        } else if(freeze_thr_state==Idle) { waiting=true; last_pid=last_title=0; }
        runtime_freeze_sync_locked();
        mutexUnlock(&freezeMutex);
        runtime_sleep(delay?delay:1000000);
    }
}
