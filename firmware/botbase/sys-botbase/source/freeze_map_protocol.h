#ifndef BOTBASE_FREEZE_MAP_PROTOCOL_H
#define BOTBASE_FREEZE_MAP_PROTOCOL_H
#include "freeze_ownership.h"
#define FM_HEADER_SIZE 48u
#define FM_ACK_SIZE 48u
#define FM_MAX_ITEM 4096u
#define FM_MAX_BYTES 65536u
#define FM_MAX_COUNT 255u
typedef enum { FM_COUNT=0,FM_PUT=1,FM_REMOVE=2,FM_CLEAR=3 } FreezeMapOp;
typedef enum { FM_OBSERVED=0,FM_APPLIED=1,FM_IDENTITY=2,FM_STALE=3,FM_FENCED=4,FM_INVALID=5,FM_LIMIT=6,FM_FAULT=7,FM_NOT_FOUND=8 } FreezeMapResult;
typedef struct { FreezeMapOp op; FreezeNonce boot; uint64_t process,generation,offset; uint32_t size; const uint8_t* data; } FreezeMapRequest;
typedef struct { FreezeMapResult result; FreezeEvidence evidence; FreezeNonce boot; uint64_t process,generation; uint32_t count,bytes; } FreezeMapAck;
static inline bool fm_parse(const uint8_t* p,size_t n,FreezeMapRequest* r){
    if(!p||!r||n<FM_HEADER_SIZE||fo_get32(p)>FM_CLEAR)return false;
    uint32_t size=fo_get32(p+4);
    if(size>FM_MAX_ITEM||n!=FM_HEADER_SIZE+size)return false;
    *r=(FreezeMapRequest){(FreezeMapOp)fo_get32(p),{fo_get64(p+8),fo_get64(p+16)},fo_get64(p+24),fo_get64(p+32),fo_get64(p+40),size,p+48};
    if(!fo_nonzero(r->boot)||!r->process)return false;
    if(r->op==FM_COUNT)return !r->generation&&!r->offset&&!size;
    if(!r->generation)return false;
    if(r->op==FM_PUT)return size&&r->offset<=UINT64_MAX-(size-1);
    if(r->op==FM_REMOVE)return !size;
    return !size&&!r->offset;
}
static inline bool fm_range(uint64_t offset,uint32_t size,uint64_t heap_size){
    return size&&offset<heap_size&&size<=heap_size-offset;
}
static inline bool fm_overlap(uint64_t a,uint64_t an,uint64_t b,uint64_t bn){
    if(!an||!bn)return false;
    return a<=b?b-a<an:a-b<bn;
}
static inline bool fm_budget(uint32_t count,uint32_t bytes,uint32_t old_size,uint32_t new_size){
    if(count>FM_MAX_COUNT||bytes>FM_MAX_BYTES||old_size>bytes||new_size>FM_MAX_ITEM)return false;
    return (old_size||count<FM_MAX_COUNT)&&new_size<=FM_MAX_BYTES-(bytes-old_size);
}
static inline void fm_encode_ack(const FreezeMapAck* a,uint8_t b[FM_ACK_SIZE]){
    fo_put32(b,a->result);fo_put32(b+4,a->evidence);fo_put64(b+8,a->boot.lo);fo_put64(b+16,a->boot.hi);
    fo_put64(b+24,a->process);fo_put64(b+32,a->generation);fo_put32(b+40,a->count);fo_put32(b+44,a->bytes);
}
#endif
