#ifndef SBP2_WRITE_H
#define SBP2_WRITE_H
#include "sbp2_session.h"
#include <string.h>
#define SBP2_WRITE_CAPS (SBP2_CAP_WRITE_ACK|SBP2_CAP_WRITE_READBACK)
#define SBP2_WRITE_MAX_ITEM 4096u
#define SBP2_WRITE_MAX_REQUEST 21128u
#define SBP2_WRITE_PREFIX 80u
#define SBP2_WRITE_MIN_REQUEST 93u
typedef enum { WRITE_NOT_ATTEMPTED=0, WRITE_EXECUTED=1, WRITE_VERIFIED=2, WRITE_UNCERTAIN=3, WRITE_VERIFY_FAILED=4 } Sbp2WriteItemStatus;
typedef enum { WRITE_ALL_OK=0, WRITE_IDENTITY_REJECTED=1, WRITE_STOPPED=2 } Sbp2WriteOutcome;
typedef struct { uint64_t address; uint32_t length; const uint8_t* data; } Sbp2WriteItem;
typedef struct { uint32_t count,flags; const uint8_t* identity; Sbp2WriteItem items[SBP2_MAX_BATCH]; } Sbp2WritePlan;
static inline uint32_t sw_u32(const uint8_t* p){return (uint32_t)p[0]|((uint32_t)p[1]<<8)|((uint32_t)p[2]<<16)|((uint32_t)p[3]<<24);}
static inline uint64_t sw_u64(const uint8_t* p){return (uint64_t)sw_u32(p)|((uint64_t)sw_u32(p+4)<<32);}
static inline void sw_put32(uint8_t* p,uint32_t n){for(unsigned i=0;i<4;i++)p[i]=(uint8_t)(n>>(8*i));}
static inline bool sbp2_write_plan(uint16_t cmd,const uint8_t* p,size_t n,uint32_t limit,Sbp2WritePlan* out)
{
    if(!p || !out || n<SBP2_WRITE_MIN_REQUEST || n>limit || n>SBP2_WRITE_MAX_REQUEST)return false;
    if(cmd!=SBP2_CMD_WRITE_MEMORY && cmd!=SBP2_CMD_WRITE_BATCH)return false;
    Sbp2WritePlan plan={.identity=p,.flags=sw_u32(p+72),.count=sw_u32(p+76)};
    if(!sw_u64(p)||!sw_u64(p+8)||!sw_u64(p+24)||!sw_u64(p+32)||plan.flags>1 ||
       !plan.count||plan.count>SBP2_MAX_BATCH||(cmd==SBP2_CMD_WRITE_MEMORY&&plan.count!=1))return false;
    size_t pos=SBP2_WRITE_PREFIX;
    for(uint32_t i=0;i<plan.count;i++){
        if(n-pos<12)return false;
        uint64_t address=sw_u64(p+pos);uint32_t size=sw_u32(p+pos+8);pos+=12;
        if(!address||!size||size>SBP2_WRITE_MAX_ITEM||size>n-pos||size-1>UINT64_MAX-address)return false;
        uint64_t end=address+size-1;
        for(uint32_t j=0;j<i;j++){
            Sbp2WriteItem old=plan.items[j];
            if(address<=old.address+old.length-1 && old.address<=end)return false;
        }
        plan.items[i]=(Sbp2WriteItem){address,size,p+pos};pos+=size;
    }
    if(pos!=n || 8u+4u*plan.count>limit)return false;
    *out=plan;return true;
}
typedef bool (*WriteIdentityFn)(void*,uint8_t*,size_t);
typedef bool (*WriteCurrentFn)(void*);
typedef bool (*WriteApplyFn)(void*,uint64_t,const uint8_t*,size_t);
typedef bool (*WriteReadFn)(void*,uint64_t,void*,size_t);
/* ACK is structured even on partial failure; no rollback and no retries.
 * Verify scratch is bounded; the caller owns exclusive process execution. */
static inline bool sbp2_write_execute(const Sbp2WritePlan* p,uint8_t* out,size_t n,
    void* ctx,WriteIdentityFn identity,WriteCurrentFn current,WriteApplyFn apply,WriteReadFn read)
{
    if(!p||!out||!identity||!current||!apply||!read||!p->count||p->count>SBP2_MAX_BATCH||n!=8u+4u*p->count)return false;
    memset(out,0,n);sw_put32(out+4,p->count);
    uint8_t actual[SBP2_IDENTITY_SIZE];
    if(!identity(ctx,actual,sizeof(actual))||memcmp(actual,p->identity,sizeof(actual))||!current(ctx)){
        sw_put32(out,WRITE_IDENTITY_REJECTED);return true;
    }
    for(uint32_t i=0;i<p->count;i++){
        const Sbp2WriteItem* item=&p->items[i];uint32_t result=WRITE_NOT_ATTEMPTED;
        if(current(ctx)){
            if(!apply(ctx,item->address,item->data,item->length)||!current(ctx))result=WRITE_UNCERTAIN;
            else if(!p->flags)result=WRITE_EXECUTED;
            else{
                uint8_t scratch[256];bool match=true;
                for(size_t at=0;at<item->length;){
                    size_t chunk=item->length-at;if(chunk>sizeof(scratch))chunk=sizeof(scratch);
                    if(!read(ctx,item->address+at,scratch,chunk)||memcmp(scratch,item->data+at,chunk)){match=false;break;}
                    at+=chunk;
                }
                result=!current(ctx)?WRITE_UNCERTAIN:match?WRITE_VERIFIED:WRITE_VERIFY_FAILED;
            }
        }
        sw_put32(out+8+4*i,result);
        if(result!=WRITE_EXECUTED && result!=WRITE_VERIFIED){sw_put32(out,WRITE_STOPPED);return true;}
    }
    return true;
}
#endif
