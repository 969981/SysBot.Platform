#include "runtime.h"
#include "freeze.h"
#include "process_session.h"
#include "freeze_lock_profile.h"
#include "freeze_pause_policy.h"
#include "freeze_worker_ownership.h"
#include "freeze_identity.h"
#include "freeze_wire_admission.h"
#include <string.h>
#include <stdint.h>
#include <inttypes.h>
#include <stdio.h>
#include <stdlib.h>

static bool freeze_stop(void* context);
static bool batch_enabled,batch_fault;
static FreezePausePolicy pause_policy;
static FreezeRuntime ownership_runtime;
static F2Transaction ownership_map;
static uint64_t verified_generation;
static bool verify_cycle;
static u64 ownership_pid,ownership_title;
static bool ownership_current(void)
{
    u64 pid=0;
    return ownership_pid&&ownership_title&&
        R_SUCCEEDED(pmdmntGetApplicationProcessId(&pid))&&pid==ownership_pid&&
        getTitleId(pid)==ownership_title&&readProcessCurrent(pid);
}
static FreezeMode ownership_observed(void)
{
    if(batch_fault)return FO_MODE_QUARANTINE;
    if(freeze_thr_state==Pause)return FO_MODE_EXTERNAL_PAUSE;
    if(freeze_thr_state==Active&&getFreezeCount(false)>0)return FO_MODE_ACTIVE;
    if(freeze_thr_state==Idle||freeze_thr_state==Active)return FO_MODE_IDLE;
    return FO_MODE_QUARANTINE;
}
static void ownership_fence(void)
{
    if(fr_fenced(&ownership_runtime))freeze_thr_state=Pause;
}
static void ownership_sync(void)
{
    if(!ownership_runtime.enabled)return;
    fr_sync(&ownership_runtime,ownership_current(),ownership_observed());
    ownership_fence();
}
static void ownership_fault(void)
{
    if(ownership_runtime.enabled){fo_quarantine(&ownership_runtime.ownership);ownership_fence();}
}
bool freeze_worker_ownership_bind(FreezeNonce boot,uint64_t incarnation,uint64_t pid,uint64_t title)
{
    if(ownership_runtime.enabled||atomic_load(&runtimeStopping)||!pid||!title||
       pause_policy.enabled||batch_enabled||batch_fault||getFreezeCount(false)!=0||freeze_thr_state!=Idle)return false;
    ownership_pid=pid;ownership_title=title;
    if(!ownership_current()||!fr_enable(&ownership_runtime,boot,incarnation,FO_MODE_IDLE)){
        ownership_pid=ownership_title=0;return false;
    }
    return true;
}
bool freeze_worker_ownership_bind_device(uint64_t pid,uint64_t title,FreezeNonce* boot,uint64_t* incarnation)
{
    if(!boot||!incarnation)return false;
    *boot=(FreezeNonce){0,0};*incarnation=0;
    if(ownership_runtime.enabled||atomic_load(&runtimeStopping)||!pid||!title||
       pause_policy.enabled||batch_enabled||batch_fault||getFreezeCount(false)!=0||freeze_thr_state!=Idle)return false;
    FreezeNonce nonce;uint64_t process;
    if(!freeze_identity_generate(&nonce,&process)||!freeze_worker_ownership_bind(nonce,process,pid,title))return false;
    *boot=nonce;*incarnation=process;return true;
}
static bool current_heap_size(uint64_t* size)
{
    ProcessSession session={0};u64 heap=0;
    if(!process_session_begin_locked(&session))return false;
    bool ok=session.pid==ownership_pid&&ownership_current()&&
        R_SUCCEEDED(svcGetInfo(&heap,InfoType_HeapRegionSize,session.handle,0))&&heap&&process_session_current(&session);
    process_session_end(&session);
    if(!ok||!ownership_current())return false;
    *size=heap;return true;
}
static bool bounded_old_table(void)
{
    size_t bytes=0;
    if(!freezes)return false;
    for(size_t i=0;i<FREEZE_DIC_LENGTH;i++)if(freezes[i].state){
        FreezeBlock* b=&freezes[i];
        if(!b->vData||!b->size||b->size>F2_CHUNK||b->size>F2_MAX_BYTES-bytes||b->titleId!=ownership_title)return false;
        bytes+=(size_t)b->size;
    }
    return true;
}
bool freeze_worker_v2_readback_verified(void)
{
    ownership_sync();
    return ownership_map.v2_live&&ownership_runtime.ownership.mode==FO_MODE_ACTIVE&&
        verified_generation!=0&&verified_generation==ownership_runtime.ownership.generation;
}
bool freeze_worker_map_v2_dispatch(const uint8_t* p,size_t n,uint8_t* out,size_t cap)
{
    F2Request q;
    if(!ownership_runtime.enabled||atomic_load(&runtimeStopping)||!out||cap!=F2_ACK_SIZE||!f2_parse(p,n,&q))return false;
    ownership_sync();
    if(ownership_runtime.ownership.mode==FO_MODE_QUARANTINE)return false;
    if(!ownership_map.v2_live&&!bounded_old_table()){ownership_fault();return false;}
    uint64_t heap=0;
    if(!current_heap_size(&heap)){ownership_fault();return false;}
    if(!f2_dispatch(&ownership_map,p,n,out,cap,&ownership_runtime.ownership,ownership_title,heap,&freezes,true))return false;
    /* A successful COMMIT is the sole pointer-swap operation. Do not inspect
     * the old pointer value after the transaction frees its allocation. */
    if(q.op==F2_COMMIT&&fo_get32(out)==F2_OK&&fo_get32(out+4)==F2_STATE_COMMITTED){
        freeze_reindex_live();
        verified_generation=0;
        freeze_thr_state=Active;
    }
    ownership_sync();
    return ownership_runtime.ownership.mode!=FO_MODE_QUARANTINE;
}
bool freeze_worker_legacy_mutation_begin(void)
{
    ownership_sync();
    if(!f2_v1_mutation_allowed(&ownership_map))return false;
    bool ok=fr_legacy_begin(&ownership_runtime);ownership_fence();return ok;
}
bool freeze_worker_ownership_execute(const FreezeRequest* q,FreezeAck* ack)
{
    if(!ownership_runtime.enabled||!q||!ack||atomic_load(&runtimeStopping)||
       (unsigned)q->op>FO_RELEASE||!fo_nonzero(q->boot)||!q->process||
       !fo_nonzero(q->token)||((q->op==FO_OBSERVE)!=(q->generation==0)))return false;
    if(ownership_map.stage.candidate&&q->op!=FO_OBSERVE)return false;
    if(ownership_map.v2_live&&q->op==FO_ACQUIRE&&!freeze_worker_v2_readback_verified())return false;
    FreezeMode desired;
    *ack=fr_execute(&ownership_runtime,q,ownership_current(),ownership_observed(),&desired);
    if(desired==FO_MODE_EXTERNAL_PAUSE)freeze_thr_state=Pause;
    else if(ack->result==FO_APPLIED&&desired==FO_MODE_ACTIVE)freeze_thr_state=Active;
    ownership_sync();
    if(ownership_runtime.ownership.mode==FO_MODE_QUARANTINE){
        if(ack->result!=FO_IDENTITY_MISMATCH)ack->result=FO_FAULT;
        ack->evidence=FO_UNKNOWN;
    }
    return true;
}
bool freeze_worker_wire_dispatch(uint16_t command,const uint8_t* p,size_t n,uint8_t* out,size_t cap)
{
    bool mutation=false;
    if(!out||cap!=freeze_wire_size(command)||!freeze_wire_parse(command,p,n,&mutation)||atomic_load(&runtimeStopping))return false;
    memset(out,0,cap);
    if(command==SBP2_CMD_FREEZE_IDENTITY){
        uint64_t pid=fo_get64(p+8),title=fo_get64(p+16);
        if(mutation){
            FreezeNonce boot;uint64_t incarnation;
            if(!freeze_worker_ownership_bind_device(pid,title,&boot,&incarnation))return false;
        }
        ownership_sync();
        if(!ownership_runtime.enabled||pid!=ownership_pid||title!=ownership_title||
           !ownership_current()||ownership_runtime.ownership.mode==FO_MODE_QUARANTINE)return false;
        const FreezeOwnership* o=&ownership_runtime.ownership;
        fo_put64(out,o->boot.lo);fo_put64(out+8,o->boot.hi);fo_put64(out+16,o->process);
        fo_put64(out+24,o->generation);fo_put64(out+32,pid);fo_put64(out+40,title);return true;
    }
    if(command==SBP2_CMD_FREEZE_OWNERSHIP){
        FreezeRequest q;FreezeAck ack;
        if(!fo_parse(p,n,&q)||!freeze_worker_ownership_execute(&q,&ack))return false;
        fo_encode_ack(&ack,out);return true;
    }
    if(command==SBP2_CMD_FREEZE_MAP_V2)return freeze_worker_map_v2_dispatch(p,n,out,cap);
    if(command==SBP2_CMD_GET_FREEZE_READBACK){
        ownership_sync();
        const FreezeOwnership* o=&ownership_runtime.ownership;
        FreezeNonce boot={fo_get64(p),fo_get64(p+8)};
        if(!ownership_runtime.enabled||!ownership_map.v2_live||!fo_equal(boot,o->boot)||fo_get64(p+16)!=o->process||
           fo_get64(p+24)!=o->generation||o->mode!=FO_MODE_ACTIVE||!ownership_current())return false;
        uint64_t bytes=0;for(size_t i=0;i<FREEZE_DIC_LENGTH;i++)if(freezes[i].state)bytes+=freezes[i].size;
        fo_put64(out,o->boot.lo);fo_put64(out+8,o->boot.hi);fo_put64(out+16,o->process);
        fo_put64(out+24,o->generation);fo_put64(out+32,freeze_worker_v2_readback_verified()?verified_generation:0);
        fo_put32(out+40,(uint32_t)getFreezeCount(false));fo_put32(out+44,(uint32_t)bytes);
        return true;
    }
    return false;
}
static u64 pause_pid,pause_title;
static bool pause_identity_rejected;
static void capture_pause_identity(void)
{
    pause_pid=pause_title=0;pause_identity_rejected=false;
    u64 pid=0;
    if(R_SUCCEEDED(pmdmntGetApplicationProcessId(&pid)) && pid){
        u64 title=getTitleId(pid);
        if(title){pause_pid=pid;pause_title=title;}
    }
}
static bool pause_identity_current(void)
{
    u64 pid=0;
    return pause_pid && pause_title &&
        R_SUCCEEDED(pmdmntGetApplicationProcessId(&pid)) && pid==pause_pid &&
        getTitleId(pid)==pause_title;
}
static FreezeWorkerStats stats;
typedef struct {
    uint64_t loops,active_loops,grace_loops,no_process,attach_attempts,attach_success,attach_ns,
        heap_queries,heap_ns,heap_missing,detach_ns,stop_checks,stop_rejected,stop_ns,
        legacy_cycles,batch_cycles,execute_ns,wait_ns,hold_ns;
    ProcessWriteProfile write;
} FreezeProfile;
static FreezeProfile profile;
static bool profile_enabled;
static uint64_t profile_epoch;
static _Atomic uint64_t dispatch_token;
static FreezeLockProfile dispatch_profile;
uint64_t freeze_profile_dispatch_token(void)
{
    return atomic_load_explicit(&dispatch_token,memory_order_acquire);
}
void freeze_profile_dispatch_record(uint64_t token,const char* line,uint64_t wait_ns,uint64_t hold_ns)
{
    if(token && token==freeze_profile_dispatch_token())
        freeze_lock_record(&dispatch_profile,freeze_lock_is_read(line),wait_ns,hold_ns);
}
static uint64_t ns_since(uint64_t tick);
void freeze_worker_profile_configure(bool enable)
{
    if(enable){profile=(FreezeProfile){0};dispatch_profile=(FreezeLockProfile){0};profile_epoch++;}
    profile_enabled=enable;
    atomic_store_explicit(&dispatch_token,enable?profile_epoch:0,memory_order_release);
}
void freeze_worker_profile_log(void)
{
    /* Versioned local diagnostic only. Caller holds freezeMutex.
     * One record is coherent; no device identity or memory contents. */
    printf("FreezeProfileV1 epoch=%" PRIu64 " enabled=%d loops=%" PRIu64 " active_loops=%" PRIu64
        " grace_loops=%" PRIu64 " no_process=%" PRIu64 " attach_attempts=%" PRIu64
        " attach_success=%" PRIu64 " attach_ns=%" PRIu64 " heap_queries=%" PRIu64
        " heap_ns=%" PRIu64 " heap_missing=%" PRIu64 " detach_ns=%" PRIu64
        " stop_checks=%" PRIu64 " stop_rejected=%" PRIu64 " stop_ns=%" PRIu64
        " guard_checks=%" PRIu64 " guard_rejected=%" PRIu64 " guard_ns=%" PRIu64
        " svc_calls=%" PRIu64 " svc_failed=%" PRIu64 " svc_ns=%" PRIu64
        " bytes_attempted=%" PRIu64 " bytes_svc_success=%" PRIu64
        " legacy_cycles=%" PRIu64 " batch_cycles=%" PRIu64 " execute_ns=%" PRIu64
        " wait_ns=%" PRIu64 " hold_ns=%" PRIu64 " active_blocks=%d batch=%d fault=%d\n",
        profile_epoch,profile_enabled,profile.loops,profile.active_loops,
        profile.grace_loops,profile.no_process,profile.attach_attempts,profile.attach_success,profile.attach_ns,
        profile.heap_queries,profile.heap_ns,profile.heap_missing,profile.detach_ns,
        profile.stop_checks,profile.stop_rejected,profile.stop_ns,
        profile.write.guard_checks,profile.write.guard_rejected,profile.write.guard_ns,
        profile.write.svc_calls,profile.write.svc_failed,profile.write.svc_ns,
        profile.write.bytes_attempted,profile.write.bytes_svc_success,
        profile.legacy_cycles,profile.batch_cycles,profile.execute_ns,profile.wait_ns,profile.hold_ns,
        getFreezeCount(false),batch_enabled,batch_fault);
    printf("FreezeLockProfileV1 epoch=%" PRIu64 " enabled=%d read_calls=%" PRIu64
        " read_wait_ns=%" PRIu64 " read_hold_ns=%" PRIu64 " read_max_wait_ns=%" PRIu64
        " read_max_hold_ns=%" PRIu64 " other_calls=%" PRIu64 " other_wait_ns=%" PRIu64
        " other_hold_ns=%" PRIu64 " other_max_wait_ns=%" PRIu64 " other_max_hold_ns=%" PRIu64 "\n",
        profile_epoch,profile_enabled,dispatch_profile.read.calls,dispatch_profile.read.wait_ns,
        dispatch_profile.read.hold_ns,dispatch_profile.read.max_wait_ns,dispatch_profile.read.max_hold_ns,
        dispatch_profile.other.calls,dispatch_profile.other.wait_ns,dispatch_profile.other.hold_ns,
        dispatch_profile.other.max_wait_ns,dispatch_profile.other.max_hold_ns);
}
static bool profile_write(void* context,uint64_t address,const uint8_t* data,size_t length)
{
    return process_session_write_profiled(context,address,data,length,&profile.write);
}
static uint8_t* batch_scratch;
static void release_scratch(void){free(batch_scratch);batch_scratch=NULL;}
void freeze_worker_reset(void){release_scratch();batch_enabled=false;batch_fault=false;pause_policy=(FreezePausePolicy){0};f2_transaction_dispose(&ownership_map);ownership_runtime=(FreezeRuntime){0};verified_generation=0;verify_cycle=false;ownership_pid=ownership_title=0;pause_pid=pause_title=0;pause_identity_rejected=false;stats=(FreezeWorkerStats){0};profile=(FreezeProfile){0};profile_enabled=false;profile_epoch=0;dispatch_profile=(FreezeLockProfile){0};atomic_store(&dispatch_token,0);}
void freeze_worker_configure(bool enable){if(!ownership_runtime.enabled&&!batch_fault){batch_enabled=enable;if(!enable)release_scratch();}}
void freeze_worker_clear_fault(void){release_scratch();batch_fault=false;batch_enabled=false;}
bool freeze_worker_can_resume(void){return !batch_fault;}
void freeze_worker_pause_configure(bool enable)
{
    if(ownership_runtime.enabled)return;
    /* Turning the setting off is not authorization to resume a held pause. */
    bool held=freeze_pause_held(&pause_policy);
    (void)freeze_pause_configure(&pause_policy,enable,freeze_thr_state==Pause);
    if(!held && freeze_pause_held(&pause_policy))capture_pause_identity();
}
void freeze_worker_pause_log(void)
{
    printf("FreezePauseStatusV2 sticky=%d latched=%d state=%d active_blocks=%d batch_fault=%d identity_captured=%d identity_rejected=%d\n",
        pause_policy.enabled,pause_policy.latched,(int)freeze_thr_state,getFreezeCount(false),batch_fault,
        pause_pid!=0 && pause_title!=0,pause_identity_rejected);
}
void freeze_worker_pause(void)
{
    bool held=freeze_pause_held(&pause_policy);
    freeze_pause_explicit(&pause_policy);
    if(!held && freeze_pause_held(&pause_policy))capture_pause_identity();
    freeze_thr_state=Pause;
}
void freeze_worker_resume(void)
{
    if(freeze_pause_held(&pause_policy) &&
       (pause_identity_rejected || !pause_identity_current())){
        /* Never refresh a held pause's identity on a repeat pause or resume. */
        pause_identity_rejected=true;freeze_thr_state=Pause;return;
    }
    if(freeze_pause_resume(&pause_policy,batch_fault)){
        pause_pid=pause_title=0;pause_identity_rejected=false;
        freeze_thr_state=Active;
    }
}
void freeze_worker_pause_abandon_empty(void)
{
    if(ownership_runtime.enabled)return;
    /* Explicit operator recovery, only after discarding all old freeze data.
     * This never resumes old writes, and is not a verified ownership release. */
    if(!freeze_pause_held(&pause_policy) || batch_fault || getFreezeCount(false)!=0)return;
    if(freeze_pause_resume(&pause_policy,false)){
        pause_pid=pause_title=0;pause_identity_rejected=false;
        freeze_thr_state=Idle;
    }
}
void freeze_worker_after_clear(void)
{
    freeze_thr_state=freeze_pause_held(&pause_policy)?Pause:Idle;
}
void freeze_worker_after_dispatch(void)
{
    ownership_sync();
    if(fr_fenced(&ownership_runtime)||freeze_pause_held(&pause_policy))freeze_thr_state=Pause;
    else if(getFreezeCount(false)==0)freeze_thr_state=Idle;
    ownership_sync();
}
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
static bool owned_runtime_write(void* context,uint64_t address,const uint8_t* data,size_t length)
{
    if(!ownership_current()||fr_fenced(&ownership_runtime)){ownership_fault();return false;}
    bool ok=process_session_write_profiled(context,address,data,length,profile_enabled?&profile.write:NULL);
    if(ok&&ownership_map.v2_live&&verify_cycle){
        uint8_t actual[F2_CHUNK];
        ok=length<=sizeof(actual)&&ownership_current()&&process_session_read_checked(context,address,actual,length)&&
            ownership_current()&&process_session_current(context)&&!memcmp(actual,data,length);
    }
    if(!ok)ownership_fault();
    return ok;
}
static bool native_preflight(uint64_t heap,uint64_t title,ProcessSession* process)
{
    u64 size=0;
    if(!heap||title!=ownership_title||!ownership_current()||!process_session_current(process)||
       R_FAILED(svcGetInfo(&size,InfoType_HeapRegionSize,process->handle,0))||!size)return false;
    size_t count=0,bytes=0;
    for(size_t i=0;i<FREEZE_DIC_LENGTH;i++)if(freezes[i].state){
        const FreezeBlock* b=&freezes[i];
        if(!b->vData||b->titleId!=title||!b->size||b->size>F2_CHUNK||
           b->size>F2_MAX_BYTES-bytes||b->address>=size||b->size>size-b->address||
           b->address>UINT64_MAX-heap||b->size-1>UINT64_MAX-(heap+b->address))return false;
        count++;bytes+=(size_t)b->size;
    }
    return count>0&&count==(size_t)getFreezeCount(false)&&ownership_current()&&process_session_current(process);
}
static void apply_freeze(uint64_t heap,uint64_t title,ProcessSession* process)
{
    uint64_t start=armGetSystemTick();
    if(ownership_map.v2_live&&!native_preflight(heap,title,process)){ownership_fault();return;}
    verify_cycle=ownership_map.v2_live&&verified_generation!=ownership_runtime.ownership.generation;
    stats.cycles++;
    FreezeWriteFn write=ownership_runtime.enabled?owned_runtime_write:profile_enabled?profile_write:process_session_write;
    if(batch_enabled){
        if(!batch_scratch)batch_scratch=malloc(FREEZE_BATCH_CAP);
        if(!batch_scratch){stats.allocation_failures++;batch_enabled=false;freeze_thr_state=Pause;batch_fault=true;}
        else{
            FreezeBatchResult b=freeze_apply_batches(heap,title,batch_scratch,FREEZE_BATCH_CAP,write,freeze_stop,process);
            if(profile_enabled)profile.batch_cycles++;
            stats.batch_cycles++;stats.write_calls+=b.groups;stats.attempted_blocks+=b.blocks;
            stats.confirmed_blocks+=b.confirmed;stats.uncertain_blocks+=b.uncertain;
            if(b.uncertain){release_scratch();batch_enabled=false;batch_fault=true;freeze_thr_state=Pause;}
        }
    }else{
        FreezeCycleResult c=freeze_apply_cycle(heap,title,write,freeze_stop,process);
        if(profile_enabled)profile.legacy_cycles++;
        stats.write_calls+=c.attempted;stats.attempted_blocks+=c.attempted;
        stats.confirmed_blocks+=c.succeeded;stats.failed_blocks+=c.attempted-c.succeeded;
        if(ownership_map.v2_live){
            if(c.succeeded!=(size_t)getFreezeCount(false)||!ownership_current()||!process_session_current(process))
                ownership_fault();
            else if(verify_cycle&&!fr_fenced(&ownership_runtime))
                verified_generation=ownership_runtime.ownership.generation;
        }
    }
    uint64_t elapsed=ns_since(start);
    stats.execution_ns+=elapsed;
    if(profile_enabled)profile.execute_ns+=elapsed;
}

static bool freeze_stop(void* context)
{
    /* RC3 stopped the entire cycle when active PID changed, rather than
     * repeatedly attempting rejected writes. Keep the per-write guard too. */
    if(ownership_runtime.enabled&&(fr_fenced(&ownership_runtime)||!ownership_current()||!process_session_current(context))){
        ownership_fault();return true;
    }
    if(!profile_enabled)return !process_session_current(context);
    uint64_t start=armGetSystemTick();
    bool stop=!process_session_current(context);
    profile.stop_checks++;profile.stop_ns+=ns_since(start);
    if(stop)profile.stop_rejected++;
    return stop;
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
        uint64_t waited=armTicksToNs(hold_start-wait_start);
        stats.lock_wait_ns+=waited;
        if(profile_enabled){profile.loops++;profile.wait_ns+=waited;}
        ownership_sync();
        int active=getFreezeCount(false);
        if(freeze_pause_held(&pause_policy)){
            freeze_thr_state=Pause;
            /* Observe process loss/change while paused; absence is not a valid
             * scene signal. Keep rejection sticky even if the PID reappears. */
            if(!pause_identity_rejected && !pause_identity_current())pause_identity_rejected=true;
        }
        if(freeze_thr_state==Idle && active>0 && !batch_fault) freeze_thr_state=Active;
        if(freeze_thr_state==Active && active>0) {
            if(profile_enabled)profile.active_loops++;
            u64 pid=0;
            if(R_FAILED(pmdmntGetApplicationProcessId(&pid))) pid=0;
            u64 title=pid?getTitleId(pid):0;
            if(!pid || !title) { if(profile_enabled)profile.no_process++; waiting=true; last_pid=last_title=0; delay=1000000000; }
            else if(waiting || pid!=last_pid || title!=last_title) {
                if(profile_enabled)profile.grace_loops++;
                waiting=false; last_pid=pid; last_title=title; delay=30000000000ULL;
            } else {
                ProcessSession process={0};
                uint64_t phase=profile_enabled?armGetSystemTick():0;
                bool opened=process_session_begin_locked(&process);
                if(profile_enabled){
                    profile.attach_attempts++;profile.attach_ns+=ns_since(phase);
                    if(opened)profile.attach_success++;
                }
                if(opened){
                    if(process.pid==pid){
                        phase=profile_enabled?armGetSystemTick():0;
                        u64 heap=getHeapBase(process.handle);
                        if(profile_enabled){
                            profile.heap_queries++;profile.heap_ns+=ns_since(phase);
                            if(!heap)profile.heap_missing++;
                        }
                        if(heap)apply_freeze(heap,title,&process);
                        else ownership_fault();
                    }
                    if(process.pid!=pid)ownership_fault();
                    phase=profile_enabled?armGetSystemTick():0;
                    process_session_end(&process);
                    if(profile_enabled)profile.detach_ns+=ns_since(phase);
                    delay=freezeRate*1000000ULL;
                }else ownership_fault();
            }
        } else if(freeze_thr_state==Idle) { waiting=true; last_pid=last_title=0; }
        ownership_sync();
        uint64_t held=ns_since(hold_start);
        stats.lock_hold_ns+=held;
        if(profile_enabled)profile.hold_ns+=held;
        mutexUnlock(&freezeMutex);
        runtime_sleep(delay?delay:1000000);
    }
}
