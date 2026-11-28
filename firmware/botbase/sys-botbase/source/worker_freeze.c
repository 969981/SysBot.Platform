#include "runtime.h"
#include "freeze.h"
#include "process_session.h"
#include <stdint.h>
#include <inttypes.h>
#include <stdio.h>
#include <stdlib.h>

static bool freeze_stop(void* context);
static bool batch_enabled,batch_fault;
static FreezeWorkerStats stats;
static uint8_t* batch_scratch;
static void release_scratch(void){free(batch_scratch);batch_scratch=NULL;}
void freeze_worker_reset(void){release_scratch();batch_enabled=false;batch_fault=false;stats=(FreezeWorkerStats){0};}
void freeze_worker_configure(bool enable){if(!batch_fault){batch_enabled=enable;if(!enable)release_scratch();}}
void freeze_worker_clear_fault(void){release_scratch();batch_fault=false;batch_enabled=false;}
bool freeze_worker_can_resume(void){return !batch_fault;}
void freeze_worker_log_stats(void)
{
    /* Local diagnostic log only: configure remains a no-response command. */
    printf("FreezeStats cycles=%" PRIu64 " wait_ns=%" PRIu64 " hold_ns=%" PRIu64
        " execute_ns=%" PRIu64 " calls=%" PRIu64 " attempted=%" PRIu64
        " confirmed=%" PRIu64 " failed=%" PRIu64 " uncertain=%" PRIu64
        " batch_cycles=%" PRIu64 " allocation_failures=%" PRIu64 " batch=%d fault=%d\n",
        stats.cycles,stats.lock_wait_ns,stats.lock_hold_ns,stats.execution_ns,
        stats.write_calls,stats.attempted_blocks,stats.confirmed_blocks,stats.failed_blocks,
        stats.uncertain_blocks,stats.batch_cycles,stats.allocation_failures,batch_enabled,batch_fault);
}
static uint64_t ns_since(uint64_t tick){return armTicksToNs(armGetSystemTick()-tick);}
static void apply_freeze(uint64_t heap,uint64_t title,ProcessSession* process)
{
    uint64_t start=armGetSystemTick();
    stats.cycles++;
    if(batch_enabled){
        if(!batch_scratch)batch_scratch=malloc(FREEZE_BATCH_CAP);
        if(!batch_scratch){stats.allocation_failures++;batch_enabled=false;freeze_thr_state=Pause;batch_fault=true;}
        else{
            FreezeBatchResult b=freeze_apply_batches(heap,title,batch_scratch,FREEZE_BATCH_CAP,process_session_write,freeze_stop,process);
            stats.batch_cycles++;stats.write_calls+=b.groups;stats.attempted_blocks+=b.blocks;
            stats.confirmed_blocks+=b.confirmed;stats.uncertain_blocks+=b.uncertain;
            if(b.uncertain){release_scratch();batch_enabled=false;batch_fault=true;freeze_thr_state=Pause;}
        }
    }else{
        FreezeCycleResult c=freeze_apply_cycle(heap,title,process_session_write,freeze_stop,process);
        stats.write_calls+=c.attempted;stats.attempted_blocks+=c.attempted;
        stats.confirmed_blocks+=c.succeeded;stats.failed_blocks+=c.attempted-c.succeeded;
    }
    stats.execution_ns+=ns_since(start);
}

static bool freeze_stop(void* context)
{
    /* RC3 stopped the entire cycle when active PID changed, rather than
     * repeatedly attempting rejected writes. Keep the per-write guard too. */
    return !process_session_current(context);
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
        uint64_t wait_start=armGetSystemTick();
        mutexLock(&freezeMutex);
        uint64_t hold_start=armGetSystemTick();
        stats.lock_wait_ns+=armTicksToNs(hold_start-wait_start);
        int active=getFreezeCount(false);
        if(freeze_thr_state==Idle && active>0 && !batch_fault) freeze_thr_state=Active;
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
                        if(heap)apply_freeze(heap,title,&process);
                    }
                    process_session_end(&process);
                    delay=freezeRate*1000000ULL;
                }
            }
        } else if(freeze_thr_state==Idle) { waiting=true; last_pid=last_title=0; }
        stats.lock_hold_ns+=ns_since(hold_start);
        mutexUnlock(&freezeMutex);
        runtime_sleep(delay?delay:1000000);
    }
}
