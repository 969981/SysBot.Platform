#include "freeze_map_v2_dispatch.h"
#include <string.h>

bool f2_v1_mutation_allowed(const F2Transaction* t){
    return t&&!t->stage.candidate&&!t->v2_live;
}
void f2_transaction_dispose(F2Transaction* t){
    if(t){f2_dispose(&t->stage);*t=(F2Transaction){0};}
}
static uint32_t chunks(uint32_t total){return (total+F2_CHUNK-1u)/F2_CHUNK;}
static bool live_matches(const F2Manifest* m,const FreezeBlock* live,uint64_t title){
    if(!live)return false;
    uint32_t used=0,crc=UINT32_MAX;
    for(uint32_t i=0;i<chunks(m->total);i++){
        const FreezeBlock* b=&live[i];uint32_t size=m->total-used;
        if(size>F2_CHUNK)size=F2_CHUNK;
        if(!b->state||!b->vData||b->address!=m->offset+used||b->size!=size||b->titleId!=title)return false;
        crc=f2_crc_update(crc,b->vData,size);used+=size;
    }
    for(uint32_t i=chunks(m->total);i<FREEZE_DIC_LENGTH;i++)if(live[i].state)return false;
    return used==m->total&&~crc==m->crc;
}
static void ack(uint8_t* out,F2Result result,F2State state,const F2Manifest* m,uint32_t received,uint32_t count,uint64_t gen){
    memset(out,0,F2_ACK_SIZE);fo_put32(out,result);fo_put32(out+4,state);
    fo_put64(out+8,m->boot.lo);fo_put64(out+16,m->boot.hi);fo_put64(out+24,m->process);fo_put64(out+32,m->generation);
    fo_put64(out+40,m->token.lo);fo_put64(out+48,m->token.hi);fo_put64(out+56,m->offset);
    fo_put32(out+64,m->total);fo_put32(out+68,m->crc);fo_put32(out+72,received);fo_put32(out+76,count);fo_put64(out+80,gen);
}
bool f2_dispatch(F2Transaction* t,const uint8_t* p,size_t n,uint8_t* out,size_t cap,
    FreezeOwnership* owner,uint64_t title,uint64_t heap,FreezeBlock** live,bool identity_valid){
    F2Request q;
    if(!t||!out||cap!=F2_ACK_SIZE||!owner||!live||!*live||!f2_parse(p,n,&q))return false;
    const F2Manifest* m=&q.manifest;
    F2Result result=F2_INVALID;F2State state=F2_STATE_UNKNOWN;
    uint32_t received=0,count=0;uint64_t gen=0;
    if(!identity_valid||!title||!fo_equal(m->boot,owner->boot)||m->process!=owner->process){result=F2_IDENTITY;goto done;}
    if(owner->mode==FO_MODE_QUARANTINE){result=F2_FENCED;goto done;}
    if(q.op==F2_STATUS){
        if(t->has_receipt&&f2_manifest_equal(&t->receipt,m)){
            if(m->generation==UINT64_MAX||owner->generation!=m->generation+1){result=F2_STALE;goto done;}
            if(owner->mode!=FO_MODE_ACTIVE){result=F2_FENCED;goto done;}
            if(title!=t->receipt_title||m->offset>=heap||m->total>heap-m->offset){result=F2_IDENTITY;goto done;}
            if(!live_matches(m,*live,title)){result=F2_INTEGRITY;goto done;}
            result=F2_OK;state=F2_STATE_COMMITTED;received=m->total;count=chunks(m->total);gen=owner->generation;goto done;
        }
        if(!t->stage.candidate||!f2_manifest_equal(&t->stage.manifest,m)){result=F2_BUSY;goto done;}
        if(owner->generation!=m->generation){result=F2_STALE;goto done;}
        if(owner->mode!=FO_MODE_ACTIVE&&owner->mode!=FO_MODE_IDLE){result=F2_FENCED;goto done;}
        if(title!=t->stage.title||m->offset>=heap||m->total>heap-m->offset){result=F2_IDENTITY;goto done;}
        result=F2_OK;goto staged;
    }
    /* A previously committed token is never accepted as a new transaction. */
    if(t->has_receipt&&fo_equal(t->receipt.token,m->token)){result=F2_STALE;goto done;}
    switch(q.op){
        case F2_BEGIN: result=f2_begin(&t->stage,m,owner,title,heap);break;
        case F2_STAGE: result=f2_stage(&t->stage,&q,owner,title);break;
        case F2_VERIFY: result=f2_verify(&t->stage,m,owner,title);break;
        case F2_COMMIT:
            result=f2_commit(&t->stage,m,owner,title,heap,live);
            if(result==F2_OK){
                t->receipt=*m;t->receipt_title=title;t->has_receipt=true;t->v2_live=true;
                state=F2_STATE_COMMITTED;received=m->total;count=chunks(m->total);gen=owner->generation;
            }
            goto done;
        case F2_ABORT:
            /* Abort is explicit and discards staging only, even if generation changed. */
            result=f2_abort(&t->stage,m,owner);
            if(result==F2_OK){state=F2_STATE_ABORTED;gen=owner->generation;}
            goto done;
        default:goto done;
    }
    if(result!=F2_OK)goto done;
staged:
    state=t->stage.verified?F2_STATE_VERIFIED:F2_STATE_STAGING;
    received=t->stage.received;count=t->stage.count;gen=owner->generation;
done:
    ack(out,result,state,m,received,count,gen);return true;
}
