#ifndef BOTBASE_CONTROLLER_SESSION_H
#define BOTBASE_CONTROLLER_SESSION_H
#include "sbp2_session.h"
#define SBP2_HID_SIZE 24u
#define SBP2_RUNTIME_METRICS_SIZE 144u
#define CONTROLLER_LEASE_NS UINT64_C(2000000000)
typedef enum { HID_ACQUIRE=0,HID_SET_STATE=1,HID_RESET=2,HID_RELEASE=3 } ControllerOperation;
typedef enum { HID_APPLIED=0,HID_BUSY=1,HID_NOT_OWNER=2,HID_DEVICE_FAULT=3 } ControllerResult;
/* Stable wire mask: libnx standard 16 gamepad bits, excluding system buttons. */
typedef struct { uint32_t buttons; int32_t lx,ly,rx,ry; } ControllerState;
typedef struct { uint32_t owner; uint64_t renewed; bool faulted; } ControllerSession;
typedef bool (*ControllerApply)(void*,const ControllerState*);
static inline uint32_t hid_u32(const uint8_t* p){return (uint32_t)p[0]|(uint32_t)p[1]<<8|(uint32_t)p[2]<<16|(uint32_t)p[3]<<24;}
static inline int32_t hid_i32(const uint8_t* p){uint32_t n=hid_u32(p);return n<=INT32_MAX?(int32_t)n:-1-(int32_t)(UINT32_MAX-n);}
static inline bool controller_parse(const uint8_t* p,size_t n,ControllerOperation* op,ControllerState* state)
{
    if(!p||n!=SBP2_HID_SIZE||!op||!state||hid_u32(p)>HID_RELEASE)return false;
    *op=(ControllerOperation)hid_u32(p);
    *state=(ControllerState){hid_u32(p+4),hid_i32(p+8),hid_i32(p+12),hid_i32(p+16),hid_i32(p+20)};
    if(state->buttons>0xffffu||state->lx< -32767||state->lx>32767||state->ly< -32767||state->ly>32767||state->rx< -32767||state->rx>32767||state->ry< -32767||state->ry>32767)return false;
    return *op==HID_SET_STATE||(!state->buttons&&!state->lx&&!state->ly&&!state->rx&&!state->ry);
}
/* All calls externally serialized. On failed apply, quarantine until restart.
 * A reset failure is not a claim of successful neutralization. */
static inline bool controller_clear(ControllerSession* s,ControllerApply apply,void* ctx)
{
    ControllerState neutral={0};
    bool ok=apply(ctx,&neutral);
    s->owner=0;s->renewed=0;if(!ok)s->faulted=true;
    return ok;
}
static inline void controller_expire(ControllerSession* s,uint64_t now,ControllerApply apply,void* ctx)
{
    if(s->owner && now-s->renewed>=CONTROLLER_LEASE_NS)(void)controller_clear(s,apply,ctx);
}
static inline void controller_disconnect(ControllerSession* s,uint32_t epoch,ControllerApply apply,void* ctx)
{
    if(epoch && s->owner==epoch)(void)controller_clear(s,apply,ctx);
}
static inline ControllerResult controller_execute(ControllerSession* s,uint32_t epoch,uint64_t now,ControllerOperation op,const ControllerState* value,ControllerApply apply,void* ctx)
{
    controller_expire(s,now,apply,ctx);
    if(s->faulted)return HID_DEVICE_FAULT;
    if(!epoch)return HID_NOT_OWNER;
    if(op==HID_ACQUIRE){
        if(s->owner && s->owner!=epoch)return HID_BUSY;
        if(s->owner==epoch){s->renewed=now;return HID_APPLIED;}
        ControllerState neutral={0};
        if(!apply(ctx,&neutral)){s->faulted=true;return HID_DEVICE_FAULT;}
        s->owner=epoch;s->renewed=now;return HID_APPLIED;
    }
    if(s->owner!=epoch)return s->owner?HID_BUSY:HID_NOT_OWNER;
    if(op==HID_RELEASE)return controller_clear(s,apply,ctx)?HID_APPLIED:HID_DEVICE_FAULT;
    ControllerState neutral={0};
    if(!apply(ctx,op==HID_RESET?&neutral:value)){
        (void)controller_clear(s,apply,ctx);s->faulted=true;return HID_DEVICE_FAULT;
    }
    s->renewed=now;return HID_APPLIED;
}

#define HID_SEQUENCE_MAX 16u
#define HID_SEQUENCE_MAX_MS 1000u
typedef struct { uint32_t ms; ControllerState state; } ControllerStep;
typedef bool (*ControllerWait)(void*,uint32_t);
static inline bool controller_sequence_parse(const uint8_t* p,size_t n,ControllerStep* steps,uint32_t* count)
{
    if(!p||!steps||!count||n<28)return false;
    uint32_t k=hid_u32(p),total=0;
    if(!k||k>HID_SEQUENCE_MAX||n!=4u+24u*k)return false;
    for(uint32_t i=0;i<k;i++){
        const uint8_t* item=p+4+24*i;
        uint32_t ms=hid_u32(item);
        if(!ms||ms>250||total>HID_SEQUENCE_MAX_MS-ms)return false;
        total+=ms;
        uint8_t state[24]={1};
        for(unsigned j=4;j<24;j++)state[j]=item[j];
        ControllerOperation op;
        if(!controller_parse(state,sizeof(state),&op,&steps[i].state))return false;
        steps[i].ms=ms;
    }
    *count=k;return true;
}
/* Caller holds controller lock for the entire bounded sequence. Always
 * neutralize on completion; never automatically acquire ownership. */
static inline ControllerResult controller_sequence(ControllerSession* s,uint32_t epoch,uint64_t now,
    const ControllerStep* steps,uint32_t count,ControllerApply apply,ControllerWait wait,void* ctx)
{
    controller_expire(s,now,apply,ctx);
    if(s->faulted)return HID_DEVICE_FAULT;
    if(!epoch||s->owner!=epoch)return s->owner?HID_BUSY:HID_NOT_OWNER;
    s->renewed=now;
    for(uint32_t i=0;i<count;i++){
        if(!apply(ctx,&steps[i].state)||!wait(ctx,steps[i].ms)){
            (void)controller_clear(s,apply,ctx);s->faulted=true;return HID_DEVICE_FAULT;
        }
    }
    /* Sequence ends neutral and relinquishes lease, preventing stale holds. */
    return controller_clear(s,apply,ctx)?HID_APPLIED:HID_DEVICE_FAULT;
}
#endif
