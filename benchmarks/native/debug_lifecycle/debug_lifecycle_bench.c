#include "debug_lifecycle_bench.h"
#include <string.h>
#include <stdlib.h>
static void record(DlReport* r,DlSamples* samples,DlStage stage,uint64_t elapsed,bool ok){
    if(samples&&samples->used[stage]<samples->capacity){
        samples->storage[stage*samples->capacity+samples->used[stage]++]=elapsed;
    }
    DlCounter* c=&r->stage[stage];
    if(!c->calls || elapsed<c->min)c->min=elapsed;
    if(elapsed>c->max)c->max=elapsed;
    c->calls++;c->ticks+=elapsed;if(!ok)c->failures++;
}
static bool pid_check(const DlOps* o,DlReport* r,DlSamples* samples,DlStage s,uint64_t expected){
    uint64_t p=0,t=o->now(o->ctx);
    bool ok=o->pid(o->ctx,&p)&&p==expected;
    record(r,samples,s,o->now(o->ctx)-t,ok);return ok;
}
bool dl_run_sampled(const DlOps* o,uint64_t expected_pid,uint64_t address,const void* expected,
            void* scratch,size_t bytes,size_t reads,size_t batch,DlReport* r,DlSamples* samples){
    if(!r)return false;
    memset(r,0,sizeof(*r));
    if(samples){
        memset(samples->used,0,sizeof samples->used);
        if(!samples->storage||!samples->capacity||samples->capacity>DL_SAMPLE_CAP)return false;
    }
    if(!o||!o->now||!o->pid||!o->attach||!o->read||!o->close||!expected_pid||!address||
       !expected||!scratch||!bytes||bytes>65536||bytes-1>UINT64_MAX-address||
       !reads||reads>10000||!batch||batch>64)return false;
    uintptr_t e=(uintptr_t)expected,b=(uintptr_t)scratch;
    if((e<=b?b-e:e-b)<bytes)return false;
    uint64_t all=o->now(o->ctx);bool ok=true;
    for(size_t i=0;i<reads&&ok;){
        uint32_t handle=0;
        if(!pid_check(o,r,samples,DL_PID,expected_pid)){ok=false;break;}
        uint64_t t=o->now(o->ctx);
        ok=o->attach(o->ctx,expected_pid,&handle)&&handle!=0;
        record(r,samples,DL_ATTACH,o->now(o->ctx)-t,ok);
        if(ok)ok=pid_check(o,r,samples,DL_VERIFY,expected_pid);
        for(size_t j=0;j<batch&&i<reads&&ok;j++,i++){
            if(!pid_check(o,r,samples,DL_VERIFY,expected_pid)){ok=false;break;}
            t=o->now(o->ctx);
            ok=o->read(o->ctx,handle,address,scratch,bytes);
            record(r,samples,DL_READ,o->now(o->ctx)-t,ok);
            if(ok)ok=pid_check(o,r,samples,DL_VERIFY,expected_pid);
            if(ok)ok=memcmp(scratch,expected,bytes)==0;
            if(ok){r->bytes+=bytes;r->completed++;}
        }
        if(handle){
            t=o->now(o->ctx);
            bool closed=o->close(o->ctx,handle);
            record(r,samples,DL_CLOSE,o->now(o->ctx)-t,closed);
            ok=ok&&closed;
        }
    }
    record(r,samples,DL_TOTAL,o->now(o->ctx)-all,ok);
    return ok&&r->completed==reads;
}

bool dl_run(const DlOps* o,uint64_t expected_pid,uint64_t address,const void* expected,
            void* scratch,size_t bytes,size_t reads,size_t batch,DlReport* r){
    return dl_run_sampled(o,expected_pid,address,expected,scratch,bytes,reads,batch,r,NULL);
}
bool dl_calibrate(const DlOps* o,size_t count,uint64_t* values,size_t capacity,DlCounter* c){
    if(!o||!o->now||!values||!c||!count||count>capacity||count>DL_SAMPLE_CAP)return false;
    *c=(DlCounter){0};
    for(size_t i=0;i<count;i++){
        uint64_t a=o->now(o->ctx),b=o->now(o->ctx),d=b-a;
        values[i]=d;
        if(!i||d<c->min)c->min=d;
        if(d>c->max)c->max=d;
        c->ticks+=d;c->calls++;
    }
    return true;
}
static int cmp_tick(const void* a,const void* b){
    uint64_t x=*(const uint64_t*)a,y=*(const uint64_t*)b;
    return (x>y)-(x<y);
}
bool dl_quantiles(const uint64_t* values,size_t n,uint64_t* workspace,size_t capacity,DlQuantiles* q){
    if(!values||!workspace||!q||!n||n>capacity||n>DL_SAMPLE_CAP)return false;
    uintptr_t a=(uintptr_t)values,b=(uintptr_t)workspace;
    if((a<=b?b-a:a-b)<n*sizeof(*values))return false;
    memcpy(workspace,values,n*sizeof(*values));
    qsort(workspace,n,sizeof(*workspace),cmp_tick);
    *q=(DlQuantiles){workspace[(50*n+99)/100-1],workspace[(95*n+99)/100-1],workspace[(99*n+99)/100-1]};
    return true;
}
