#ifndef BOTBASE_FREEZE_RUNTIME_H
#define BOTBASE_FREEZE_RUNTIME_H
#include "freeze_ownership.h"

/* Portable adapter for a single freezeMutex-protected runtime. No live transport
 * enablement: the caller must supply trusted incarnation identity, not a PID alone.
 * Every state/map mutation path must participate. Disabled preserves legacy semantics. */
typedef struct { FreezeOwnership ownership; bool enabled; } FreezeRuntime;
static inline bool fr_enable(FreezeRuntime* r,FreezeNonce boot,uint64_t process,FreezeMode observed){
    if(!r||r->enabled||!fo_init(&r->ownership,boot,process,observed))return false;
    r->enabled=true;return true;
}
static inline bool fr_fenced(const FreezeRuntime* r){return r->enabled&&!fo_legacy_allowed(&r->ownership);}
static inline bool fr_legacy_begin(FreezeRuntime* r){
    if(!r->enabled)return true;
    if(fr_fenced(r))return false;
    if(r->ownership.generation==UINT64_MAX){fo_quarantine(&r->ownership);return false;}
    ++r->ownership.generation;return true;
}
/* On each observation, fail closed on identity or unexpected owned-state changes.
 * An ordinary unowned mode transition also invalidates any prior generation. */
static inline void fr_sync(FreezeRuntime* r,bool same_identity,FreezeMode observed){
    if(!r->enabled||r->ownership.mode==FO_MODE_QUARANTINE)return;
    FreezeOwnership* s=&r->ownership;
    if(!same_identity||observed==FO_MODE_QUARANTINE){fo_quarantine(s);return;}
    if(s->mode==FO_MODE_OWNED){
        if(observed!=FO_MODE_EXTERNAL_PAUSE)fo_quarantine(s);
        return;
    }
    if(s->mode!=observed){
        if(s->generation==UINT64_MAX){fo_quarantine(s);return;}
        ++s->generation;s->mode=observed;
    }
}
static inline FreezeAck fr_execute(FreezeRuntime* r,const FreezeRequest* request,bool same_identity,
    FreezeMode observed,FreezeMode* desired){
    fr_sync(r,same_identity,observed);
    *desired=observed;
    if(!r->enabled)return (FreezeAck){FO_FAULT,FO_UNKNOWN,request->boot,request->process,0,request->token};
    FreezeAck ack=fo_execute(&r->ownership,request);
    if(r->ownership.mode==FO_MODE_QUARANTINE||r->ownership.mode==FO_MODE_OWNED)*desired=FO_MODE_EXTERNAL_PAUSE;
    else if(ack.result==FO_APPLIED)*desired=FO_MODE_ACTIVE;
    return ack;
}
#endif
