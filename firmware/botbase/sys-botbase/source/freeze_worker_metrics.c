#include "freeze_worker_metrics.h"
#include "freeze_ownership.h"
void fwm_record(FreezeWorkerMetrics* m,uint64_t ns,uint64_t bytes,uint64_t writes,uint64_t reads,bool ok,uint64_t error,uint64_t verified){
    m->cycles++;m->bytes+=bytes;m->write_calls+=writes;m->verify_calls+=reads;m->total_ns+=ns;m->last_ns=ns;
    if(ns>m->max_ns)m->max_ns=ns;
    if(!ok){m->failed++;m->last_error=error;m->verified_generation=0;}
    else if(verified)m->verified_generation=verified;
}
void fwm_payload(FreezeWorkerMetrics* m,uint64_t active,uint64_t staging,uint64_t ac,uint64_t sc){
    m->active_bytes=active;m->staging_bytes=staging;m->active_count=ac;m->staging_count=sc;
    if(active+staging>m->peak_payload)m->peak_payload=active+staging;
}
bool fwm_encode(const FreezeWorkerMetrics* m,uint8_t* out,size_t size){
    if(!m||!out||size!=FREEZE_METRICS_SIZE)return false;
    const uint64_t v[]={m->cycles,m->failed,m->bytes,m->write_calls,m->verify_calls,m->total_ns,m->max_ns,m->last_ns,
        m->active_bytes,m->staging_bytes,m->peak_payload,m->verified_generation,m->current_generation,m->last_error,
        m->alloc_failures,m->active_count,m->staging_count,m->mode};
    for(unsigned i=0;i<18;i++)fo_put64(out+i*8,v[i]);
    return true;
}
