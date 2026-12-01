#ifndef BOTBASE_FREEZE_OWNERSHIP_H
#define BOTBASE_FREEZE_OWNERSHIP_H
#include <stdint.h>
#include <stdbool.h>
#include <stddef.h>

/* Experimental payload/state core. Not registered or advertised on live transport.
 * Caller must serialize with freezeMutex and bind the actual worker/map and identity.
 * No timeout, disconnect release or implicit resume after identity change. */
#define FREEZE_OWNERSHIP_WIRE_SIZE 56u
typedef struct { uint64_t lo,hi; } FreezeNonce;
typedef enum { FO_OBSERVE=0,FO_ACQUIRE=1,FO_RELEASE=2 } FreezeOperation;
typedef enum { FO_UNKNOWN=0,FO_ACTIVE=1,FO_IDLE=2,FO_OWNED=3,FO_OTHER=4 } FreezeEvidence;
typedef enum { FO_OBSERVED=0,FO_APPLIED=1,FO_IDENTITY_MISMATCH=2,FO_STALE=3,FO_CONFLICT=4,FO_INELIGIBLE=5,FO_FAULT=6 } FreezeResult;
typedef enum { FO_MODE_IDLE=0,FO_MODE_ACTIVE=1,FO_MODE_EXTERNAL_PAUSE=2,FO_MODE_OWNED=3,FO_MODE_QUARANTINE=4 } FreezeMode;
typedef struct { FreezeOperation op; FreezeNonce boot; uint64_t process,generation; FreezeNonce token; } FreezeRequest;
typedef struct { FreezeResult result; FreezeEvidence evidence; FreezeNonce boot; uint64_t process,generation; FreezeNonce token; } FreezeAck;
typedef struct { FreezeNonce boot,owner; uint64_t process,generation; FreezeMode mode; } FreezeOwnership;
static inline bool fo_nonzero(FreezeNonce n){return n.lo||n.hi;}
static inline bool fo_equal(FreezeNonce a,FreezeNonce b){return a.lo==b.lo&&a.hi==b.hi;}
static inline uint64_t fo_get64(const uint8_t* b){uint64_t v=0;for(unsigned i=0;i<8;i++)v|=(uint64_t)b[i]<<(8*i);return v;}
static inline uint32_t fo_get32(const uint8_t* b){uint32_t v=0;for(unsigned i=0;i<4;i++)v|=(uint32_t)b[i]<<(8*i);return v;}
static inline void fo_put64(uint8_t* b,uint64_t v){for(unsigned i=0;i<8;i++)b[i]=(uint8_t)(v>>(8*i));}
static inline void fo_put32(uint8_t* b,uint32_t v){for(unsigned i=0;i<4;i++)b[i]=(uint8_t)(v>>(8*i));}
static inline bool fo_parse(const uint8_t* b,size_t n,FreezeRequest* r){
    if(!b||!r||n!=FREEZE_OWNERSHIP_WIRE_SIZE||fo_get32(b)>FO_RELEASE||fo_get32(b+4))return false;
    *r=(FreezeRequest){(FreezeOperation)fo_get32(b),{fo_get64(b+8),fo_get64(b+16)},fo_get64(b+24),fo_get64(b+32),{fo_get64(b+40),fo_get64(b+48)}};
    return fo_nonzero(r->boot)&&r->process&&fo_nonzero(r->token)&&((r->op==FO_OBSERVE)==(r->generation==0));
}
static inline void fo_encode_ack(const FreezeAck* a,uint8_t b[FREEZE_OWNERSHIP_WIRE_SIZE]){
    fo_put32(b,a->result);fo_put32(b+4,a->evidence);fo_put64(b+8,a->boot.lo);fo_put64(b+16,a->boot.hi);
    fo_put64(b+24,a->process);fo_put64(b+32,a->generation);fo_put64(b+40,a->token.lo);fo_put64(b+48,a->token.hi);
}
static inline bool fo_init(FreezeOwnership* s,FreezeNonce boot,uint64_t process,FreezeMode mode){
    if(!s||!fo_nonzero(boot)||!process||(mode!=FO_MODE_IDLE&&mode!=FO_MODE_ACTIVE&&mode!=FO_MODE_EXTERNAL_PAUSE))return false;
    *s=(FreezeOwnership){boot,{0,0},process,1,mode};return true;
}
static inline FreezeEvidence fo_evidence(const FreezeOwnership* s,FreezeNonce token){
    switch(s->mode){
        case FO_MODE_IDLE:return FO_IDLE;
        case FO_MODE_ACTIVE:return FO_ACTIVE;
        case FO_MODE_EXTERNAL_PAUSE:return FO_OTHER;
        case FO_MODE_OWNED:return fo_equal(s->owner,token)?FO_OWNED:FO_OTHER;
        default:return FO_UNKNOWN;
    }
}
/* External state/identity discrepancy is sticky; no auto-unpause or reinitialization
 * of a live instance. Integration must retain quarantine until explicit operator handling. */
static inline void fo_quarantine(FreezeOwnership* s){s->mode=FO_MODE_QUARANTINE;}
static inline bool fo_legacy_allowed(const FreezeOwnership* s){return s->mode!=FO_MODE_OWNED&&s->mode!=FO_MODE_QUARANTINE;}
static inline FreezeAck fo_execute(FreezeOwnership* s,const FreezeRequest* r){
    FreezeAck a={FO_OBSERVED,FO_UNKNOWN,s->boot,s->process,s->generation,r->token};
    if(!fo_equal(s->boot,r->boot)||s->process!=r->process){a.result=FO_IDENTITY_MISMATCH;return a;}
    if(s->mode==FO_MODE_QUARANTINE){a.result=FO_FAULT;return a;}
    a.evidence=fo_evidence(s,r->token);
    if(r->op==FO_OBSERVE)return a;
    if(r->generation!=s->generation){a.result=FO_STALE;return a;}
    if(r->op==FO_ACQUIRE){
        if(s->mode==FO_MODE_OWNED||s->mode==FO_MODE_EXTERNAL_PAUSE){a.result=FO_CONFLICT;return a;}
        if(s->mode!=FO_MODE_ACTIVE){a.result=FO_INELIGIBLE;return a;}
    }else if(r->op==FO_RELEASE){
        if(s->mode!=FO_MODE_OWNED||!fo_equal(s->owner,r->token)){a.result=FO_CONFLICT;return a;}
    }else{a.result=FO_FAULT;a.evidence=FO_UNKNOWN;return a;}
    if(s->generation==UINT64_MAX){fo_quarantine(s);a.result=FO_FAULT;a.evidence=FO_UNKNOWN;return a;}
    s->generation++;
    if(r->op==FO_ACQUIRE){s->owner=r->token;s->mode=FO_MODE_OWNED;}
    else{s->owner=(FreezeNonce){0,0};s->mode=FO_MODE_ACTIVE;}
    a.result=FO_APPLIED;a.generation=s->generation;a.evidence=fo_evidence(s,r->token);return a;
}
#endif
