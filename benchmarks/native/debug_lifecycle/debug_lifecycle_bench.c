#include "debug_lifecycle_bench.h"
#include <string.h>
static void record(DlReport* r,DlStage stage,uint64_t elapsed,bool ok){
    DlCounter* c=&r->stage[stage];
    if(!c->calls || elapsed<c->min)c->min=elapsed;
    if(elapsed>c->max)c->max=elapsed;
    c->calls++;c->ticks+=elapsed;if(!ok)c->failures++;
}
static bool pid_check(const DlOps* o,DlReport* r,DlStage s,uint64_t expected){
    uint64_t p=0,t=o->now(o->ctx);
    bool ok=o->pid(o->ctx,&p)&&p==expected;
    record(r,s,o->now(o->ctx)-t,ok);return ok;
}
bool dl_run(const DlOps* o,uint64_t expected_pid,uint64_t address,const void* expected,
            void* scratch,size_t bytes,size_t reads,size_t batch,DlReport* r){
    if(!r)return false;
    memset(r,0,sizeof(*r));
    if(!o||!o->now||!o->pid||!o->attach||!o->read||!o->close||!expected_pid||!address||
       !expected||!scratch||!bytes||bytes>65536||bytes-1>UINT64_MAX-address||
       !reads||reads>10000||!batch||batch>64)return false;
    uintptr_t e=(uintptr_t)expected,b=(uintptr_t)scratch;
    if((e<=b?b-e:e-b)<bytes)return false;
    uint64_t all=o->now(o->ctx);bool ok=true;
    for(size_t i=0;i<reads&&ok;){
        uint32_t handle=0;
        if(!pid_check(o,r,DL_PID,expected_pid)){ok=false;break;}
        uint64_t t=o->now(o->ctx);
        ok=o->attach(o->ctx,expected_pid,&handle)&&handle!=0;
        record(r,DL_ATTACH,o->now(o->ctx)-t,ok);
        if(ok)ok=pid_check(o,r,DL_VERIFY,expected_pid);
        for(size_t j=0;j<batch&&i<reads&&ok;j++,i++){
            if(!pid_check(o,r,DL_VERIFY,expected_pid)){ok=false;break;}
            t=o->now(o->ctx);
            ok=o->read(o->ctx,handle,address,scratch,bytes);
            record(r,DL_READ,o->now(o->ctx)-t,ok);
            if(ok)ok=pid_check(o,r,DL_VERIFY,expected_pid);
            if(ok)ok=memcmp(scratch,expected,bytes)==0;
            if(ok){r->bytes+=bytes;r->completed++;}
        }
        if(handle){
            t=o->now(o->ctx);
            bool closed=o->close(o->ctx,handle);
            record(r,DL_CLOSE,o->now(o->ctx)-t,closed);
            ok=ok&&closed;
        }
    }
    record(r,DL_TOTAL,o->now(o->ctx)-all,ok);
    return ok&&r->completed==reads;
}
