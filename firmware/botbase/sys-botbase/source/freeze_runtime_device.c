#include "runtime.h"
#include "freeze.h"
#include "freeze_runtime.h"
#include "freeze_identity.h"
#include "freeze_map_protocol.h"
#include "sbp2_registry.h"
#include "freeze_dispatch.h"
#include <stdlib.h>
#include <string.h>
#include "freeze_worker_metrics.h"

/* All entry points below require freezeMutex, except initialization which runs
 * before workers start. Only explicit binary Freeze capability calls enable/execute hooks. */
static FreezeRuntime runtime_freeze;
static F2Transaction runtime_v2;
static FreezeWorkerMetrics worker_metrics;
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
    f2_transaction_dispose(&runtime_v2);
    worker_metrics=(FreezeWorkerMetrics){0};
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
bool runtime_freeze_v2_live_locked(void){return runtime_v2.v2_live;}
uint64_t runtime_freeze_generation_locked(void){return runtime_freeze.ownership.generation;}
bool runtime_freeze_needs_verify_locked(void){return worker_metrics.verified_generation!=runtime_freeze.ownership.generation;}
static void update_payload_metrics(void){
    uint64_t bytes=0,count=0;
    for(unsigned i=0;i<FREEZE_DIC_LENGTH;i++)if(freezes[i].state){bytes+=freezes[i].size;count++;}
    fwm_payload(&worker_metrics,bytes,runtime_v2.stage.received,count,runtime_v2.stage.count);
}
void runtime_freeze_worker_record_locked(uint64_t ns,uint64_t bytes,uint64_t writes,uint64_t reads,bool ok,uint64_t error,uint64_t verified){
    fwm_record(&worker_metrics,ns,bytes,writes,reads,ok,error,verified);
    if(!ok&&!atomic_load(&runtimeStopping)){fo_quarantine(&runtime_freeze.ownership);enforce_fence();}
}
bool runtime_freeze_metrics_locked(uint8_t* out,size_t size){
    if(!runtime_freeze.enabled||!freezes)return false;
    runtime_freeze_sync_locked();update_payload_metrics();
    worker_metrics.current_generation=runtime_freeze.ownership.generation;
    worker_metrics.mode=runtime_freeze.ownership.mode;
    return fwm_encode(&worker_metrics,out,size);
}
bool runtime_freeze_fenced_locked(void){return fr_fenced(&runtime_freeze);}
bool runtime_freeze_legacy_begin_locked(void){
    runtime_freeze_sync_locked();
    if(!f2_v1_mutation_allowed(&runtime_v2))return false;
    bool allowed=fr_legacy_begin(&runtime_freeze);enforce_fence();return allowed;
}
bool runtime_freeze_execute_locked(const FreezeRequest* request,FreezeAck* ack){
    if(!request||!ack||!runtime_freeze.enabled||atomic_load(&runtimeStopping))return false;
    if(runtime_v2.stage.candidate&&request->op!=FO_OBSERVE)return false;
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

/* Explicit binary-mode bootstrap only. Never called by legacy or auto-rebound.
 * Require empty map so old legacy entries cannot silently acquire new identity. */
bool runtime_freeze_bind_locked(u64 expected_pid,u64 expected_title,FreezeNonce* boot,uint64_t* incarnation){
    if(!boot||!incarnation||runtime_freeze.enabled||!expected_pid||!expected_title||getFreezeCount(false)!=0||freeze_thr_state!=Idle)return false;
    FreezeNonce n;uint64_t p;
    if(!freeze_identity_generate(&n,&p)||!runtime_freeze_enable_locked(n,p,expected_pid,expected_title))return false;
    *boot=n;*incarnation=p;return true;
}
/* Called before worker writes, with the actual attached PID under freezeMutex.
 * Disabled mode retains original behavior. */
bool runtime_freeze_worker_pid_locked(u64 pid){
    if(!runtime_freeze.enabled)return true;
    runtime_freeze_sync_locked();
    if(pid!=bound_pid){fo_quarantine(&runtime_freeze.ownership);enforce_fence();}
    return !fr_fenced(&runtime_freeze)&&pid==bound_pid&&same_identity();
}
static bool map_totals(uint32_t* count,uint32_t* bytes){
    *count=*bytes=0;
    for(int i=0;i<FREEZE_DIC_LENGTH;i++)if(freezes[i].state){
        FreezeBlock* b=&freezes[i];
        if(!b->size||b->size>FM_MAX_ITEM||b->size>FM_MAX_BYTES-*bytes||b->titleId!=bound_title||!b->vData)return false;
        ++*count;*bytes+=(uint32_t)b->size;
    }
    return true;
}
static bool bound_heap_size(uint64_t* size){
    u64 pid=0,heap=0;
    if(!attachReadProcess(&pid))return false;
    bool ok=pid==bound_pid&&same_identity()&&R_SUCCEEDED(svcGetInfo(&heap,InfoType_HeapRegionSize,debughandle,0));
    detach();if(!ok||!same_identity()||!heap)return false;
    *size=heap;return true;
}
static bool map_heap_range(uint64_t offset,uint32_t size){
    uint64_t heap=0;return bound_heap_size(&heap)&&fm_range(offset,size,heap);
}
bool runtime_freeze_map_locked(const FreezeMapRequest* q,FreezeMapAck* a){
    if(!q||!a||!runtime_freeze.enabled||atomic_load(&runtimeStopping)||!f2_v1_mutation_allowed(&runtime_v2))return false;
    runtime_freeze_sync_locked();
    FreezeOwnership* s=&runtime_freeze.ownership;
    *a=(FreezeMapAck){FM_FAULT,FO_UNKNOWN,s->boot,s->process,s->generation,0,0};
    if(!fo_equal(q->boot,s->boot)||q->process!=s->process){a->result=FM_IDENTITY;return true;}
    if(s->mode==FO_MODE_QUARANTINE)return true;
    if(!map_totals(&a->count,&a->bytes)){fo_quarantine(s);enforce_fence();a->count=a->bytes=0;return true;}
    a->evidence=fo_evidence(s,(FreezeNonce){0,0});
    if(q->op==FM_COUNT){a->result=FM_OBSERVED;return true;}
    if(q->generation!=s->generation){a->result=FM_STALE;return true;}
    if(s->mode!=FO_MODE_IDLE&&s->mode!=FO_MODE_ACTIVE){a->result=FM_FENCED;return true;}
    if(s->generation==UINT64_MAX){fo_quarantine(s);enforce_fence();a->evidence=FO_UNKNOWN;a->count=a->bytes=0;return true;}
    int slot=findAddrSlot(q->offset);
    if(q->op==FM_PUT){
        if(!q->data||!map_heap_range(q->offset,q->size)){a->result=FM_INVALID;goto finish;}
        for(int i=0;i<FREEZE_DIC_LENGTH;i++)if(i!=slot&&freezes[i].state&&fm_overlap(q->offset,q->size,freezes[i].address,freezes[i].size)){
            a->result=FM_INVALID;goto finish;
        }
        uint32_t old=slot<0?0:(uint32_t)freezes[slot].size;
        if(!fm_budget(a->count,a->bytes,old,q->size)){a->result=FM_LIMIT;goto finish;}
        u8* data=malloc(q->size);if(!data)goto finish;
        memcpy(data,q->data,q->size);
        if(addToFreezeMap(q->offset,data,q->size,bound_title)<0)goto finish;
    }else if(q->op==FM_REMOVE){
        if(slot<0){a->result=FM_NOT_FOUND;goto finish;}
        removeFromFreezeMap(q->offset);
    }else if(q->op==FM_CLEAR){clearFreezes();}
    else{a->result=FM_INVALID;goto finish;}
    ++s->generation;
    freeze_thr_state=getFreezeCount(false)?Active:Idle;
    s->mode=freeze_thr_state==Active?FO_MODE_ACTIVE:FO_MODE_IDLE;
    a->result=FM_APPLIED;
finish:
    runtime_freeze_sync_locked();
    a->generation=s->generation;
    if(s->mode==FO_MODE_QUARANTINE||!map_totals(&a->count,&a->bytes)){
        fo_quarantine(s);enforce_fence();a->result=FM_FAULT;a->evidence=FO_UNKNOWN;a->count=a->bytes=0;
    }else if(a->result==FM_FAULT){a->evidence=FO_UNKNOWN;a->count=a->bytes=0;}
    else a->evidence=fo_evidence(s,(FreezeNonce){0,0});
    return true;
}

/* Snapshot is a fixed zero-padded frame: map ACK followed by 255 metadata slots
 * (offset u64, length u32, reserved u32), then packed values in the same order.
 * The lock protects all map data from the worker and other commands. */
bool runtime_freeze_dispatch_locked(uint16_t command,const uint8_t* p,size_t n,uint8_t* out,size_t capacity){
    bool mutation;
    if(!out||capacity!=freeze_command_size(command)||!freeze_command_parse(command,p,n,&mutation)||atomic_load(&runtimeStopping))return false;
    memset(out,0,capacity);
    if(command==SBP2_CMD_FREEZE_IDENTITY){
        uint64_t pid=fo_get64(p+8),title=fo_get64(p+16);
        if(mutation){
            FreezeNonce boot;uint64_t incarnation;
            if(!runtime_freeze_bind_locked(pid,title,&boot,&incarnation))return false;
        }
        runtime_freeze_sync_locked();
        if(!runtime_freeze.enabled||pid!=bound_pid||title!=bound_title||!same_identity()||runtime_freeze.ownership.mode==FO_MODE_QUARANTINE)return false;
        FreezeOwnership* s=&runtime_freeze.ownership;
        fo_put64(out,s->boot.lo);fo_put64(out+8,s->boot.hi);fo_put64(out+16,s->process);
        fo_put64(out+24,s->generation);fo_put64(out+32,pid);fo_put64(out+40,title);return true;
    }
    if(command==SBP2_CMD_FREEZE_MAP_V2){
        if(!runtime_freeze.enabled)return false;
        runtime_freeze_sync_locked();
        uint64_t heap=0;bool valid=bound_heap_size(&heap);
        /* Before the first V2 begin, require an empty or bounded V1 active map.
         * V2-to-V2 replacement stays within two 512 KiB tables. */
        uint32_t count=0,bytes=0;
        if(!runtime_v2.v2_live&&!map_totals(&count,&bytes)){fo_quarantine(&runtime_freeze.ownership);enforce_fence();return false;}
        update_payload_metrics();
        if(!f2_dispatch(&runtime_v2,p,n,out,capacity,&runtime_freeze.ownership,bound_title,heap,&freezes,valid))return false;
        if(fo_get32(out)==F2_NO_MEMORY)worker_metrics.alloc_failures++;
        update_payload_metrics();
        if(fo_get32(out)==F2_OK&&fo_get32(out+4)==F2_STATE_COMMITTED)
            freeze_thr_state=Active;
        runtime_freeze_sync_locked();
        if(runtime_freeze.ownership.mode==FO_MODE_QUARANTINE)return false;
        return true;
    }
    if(command==SBP2_CMD_FREEZE_OWNERSHIP){
        FreezeRequest q;FreezeAck a;
        if(!fo_parse(p,n,&q)||!runtime_freeze_execute_locked(&q,&a))return false;
        fo_encode_ack(&a,out);return true;
    }
    FreezeMapRequest q;FreezeMapAck a;
    if(!fm_parse(p,n,&q)||!runtime_freeze_map_locked(&q,&a))return false;
    if(command==SBP2_CMD_FREEZE_SNAPSHOT&&a.result==FM_OBSERVED){
        uint32_t index=0,bytes=0;
        for(int i=0;i<FREEZE_DIC_LENGTH;i++)if(freezes[i].state){
            FreezeBlock* b=&freezes[i];
            if(index>=a.count||b->size>a.bytes-bytes)return false;
            fo_put64(out+FM_ACK_SIZE+16u*index,b->address);
            fo_put32(out+FM_ACK_SIZE+16u*index+8,(uint32_t)b->size);
            memcpy(out+FM_ACK_SIZE+16u*FM_MAX_COUNT+bytes,b->vData,b->size);
            ++index;bytes+=(uint32_t)b->size;
        }
        runtime_freeze_sync_locked();
        if(index!=a.count||bytes!=a.bytes||runtime_freeze.ownership.mode==FO_MODE_QUARANTINE)return false;
    }
    fm_encode_ack(&a,out);return true;
}
