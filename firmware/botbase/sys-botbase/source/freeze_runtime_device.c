#include "runtime.h"
#include "freeze.h"
#include "freeze_runtime.h"

/* All entry points below require freezeMutex, except initialization which runs
 * before workers start. No transport currently calls the enable/execute hooks. */
static FreezeRuntime runtime_freeze;
static u64 bound_pid,bound_title;
static bool same_identity(void){
    u64 pid=0;
    return R_SUCCEEDED(pmdmntGetApplicationProcessId(&pid))&&pid&&pid==bound_pid&&
        getTitleId(pid)==bound_title&&readProcessCurrent(pid);
}
static FreezeMode observed_mode(void){
    if(freeze_thr_state==Pause)return FO_MODE_EXTERNAL_PAUSE;
    if(freeze_thr_state==Active&&getFreezeCount(false)>0)return FO_MODE_ACTIVE;
    if(freeze_thr_state==Idle||(freeze_thr_state==Active&&getFreezeCount(false)==0))return FO_MODE_IDLE;
    return FO_MODE_QUARANTINE;
}
static void enforce_fence(void){
    if(fr_fenced(&runtime_freeze))freeze_thr_state=Pause;
}
void runtime_freeze_reset(void){
    runtime_freeze=(FreezeRuntime){0};bound_pid=bound_title=0;
}
bool runtime_freeze_enable_locked(FreezeNonce boot,uint64_t incarnation,u64 pid,u64 title){
    if(runtime_freeze.enabled||!pid||!title||atomic_load(&runtimeStopping))return false;
    bound_pid=pid;bound_title=title;
    if(!same_identity()||!fr_enable(&runtime_freeze,boot,incarnation,observed_mode())){
        bound_pid=bound_title=0;return false;
    }
    return true;
}
void runtime_freeze_sync_locked(void){
    if(!runtime_freeze.enabled)return;
    fr_sync(&runtime_freeze,same_identity(),observed_mode());enforce_fence();
}
bool runtime_freeze_fenced_locked(void){return fr_fenced(&runtime_freeze);}
bool runtime_freeze_legacy_begin_locked(void){
    runtime_freeze_sync_locked();
    bool allowed=fr_legacy_begin(&runtime_freeze);enforce_fence();return allowed;
}
bool runtime_freeze_execute_locked(const FreezeRequest* request,FreezeAck* ack){
    if(!request||!ack||!runtime_freeze.enabled||atomic_load(&runtimeStopping))return false;
    FreezeMode desired;
    *ack=fr_execute(&runtime_freeze,request,same_identity(),observed_mode(),&desired);
    if(desired==FO_MODE_EXTERNAL_PAUSE)freeze_thr_state=Pause;
    else if(ack->result==FO_APPLIED&&desired==FO_MODE_ACTIVE)freeze_thr_state=Active;
    /* Verify after applying while still under the same lock; identity can
     * change outside our mutex, so an inconsistent observation quarantines. */
    runtime_freeze_sync_locked();
    if(runtime_freeze.ownership.mode==FO_MODE_QUARANTINE){
        if(ack->result!=FO_IDENTITY_MISMATCH)ack->result=FO_FAULT;
        ack->evidence=FO_UNKNOWN;
    }
    return true;
}
