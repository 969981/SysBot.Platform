#include "request_runtime.h"
#include "sbp2_write.h"
#include "controller_session.h"
#include "sbp2_screen.h"
#include "freeze_dispatch.h"
#include "freeze_worker_metrics.h"
#include "memory_plan.h"
#include <stdlib.h>
#include <string.h>

bool device_epoch_next(atomic_uint_least32_t* counter,uint32_t* epoch)
{
    if(!counter || !epoch)return false;
    uint_least32_t old=atomic_load_explicit(counter,memory_order_relaxed);
    do {if(old>=UINT32_MAX)return false;}
    while(!atomic_compare_exchange_weak_explicit(counter,&old,old+1,memory_order_relaxed,memory_order_relaxed));
    *epoch=(uint32_t)(old+1);return true;
}
bool device_session_open(DeviceSession* d,DeviceChannel c,uint32_t epoch,uint32_t caps,uint32_t max)
{
    if(!d || c<DEVICE_TCP || c>DEVICE_SIMULATOR)return false;
    *d=(DeviceSession){.channel=c};
    return sbp2_session_init(&d->protocol,epoch,caps,max);
}
void device_session_close(DeviceSession* d)
{
    if(d)sbp2_session_close(&d->protocol);
}
bool request_begin(RequestContext* r,DeviceSession* d,const Sbp2Header* h)
{
    if(!r || !d || !h || r->state!=REQUEST_EMPTY || d->busy || d->protocol.closed)return false;
    uint8_t encoded[32];
    if(h->flags || !sbp2_encode(h,encoded,sizeof(encoded)) || h->payload_length>SBP2_REQUEST_CAP)return false;
    uint8_t* payload=h->payload_length>sizeof(r->inline_payload)?malloc(h->payload_length):NULL;
    if(h->payload_length>sizeof(r->inline_payload) && !payload)return false;
    if(payload)memory_track_request(h->payload_length,true);
    *r=(RequestContext){.owner=d,.state=REQUEST_RECEIVING,.header=*h,.length=h->payload_length};
    r->payload=payload?payload:h->payload_length?r->inline_payload:NULL;
    d->busy=true;return true;
}
bool request_received(RequestContext* r,size_t length)
{
    if(!r || r->state!=REQUEST_RECEIVING || length!=r->length || r->owner->protocol.closed)return false;
    r->state=REQUEST_READY;return true;
}
size_t request_response_capacity(const RequestContext* r)
{
    if(!r || r->state!=REQUEST_READY || !r->owner || r->owner->protocol.closed)return 0;
    const Sbp2Session* s=&r->owner->protocol;
    size_t cap=16;
    if(s->active && r->header.session_epoch==s->epoch && r->header.request_id>s->last_request) {
        if(r->header.command==SBP2_CMD_GET_DEVICE_IDENTITY && (s->capabilities&SBP2_CAP_DEVICE_IDENTITY))cap=SBP2_IDENTITY_SIZE;
        if(r->header.command==SBP2_CMD_GET_PERFORMANCE_METRICS && (s->capabilities&SBP2_CAP_METRICS))cap=SBP2_METRICS_SIZE;
        if(r->header.command==SBP2_CMD_GET_RUNTIME_METRICS && (s->capabilities&SBP2_CAP_RUNTIME_METRICS))cap=SBP2_RUNTIME_METRICS_SIZE;
        if(r->header.command==SBP2_CMD_CAPTURE_SCREENSHOT&&(s->capabilities&SBP2_CAP_SCREENSHOT)&&!r->length)cap=SBP2_SCREEN_CAP;
        if(r->header.command==SBP2_CMD_GET_FREEZE_METRICS&&(s->capabilities&SBP2_CAP_FREEZE_MAP_V2)&&!r->length)cap=FREEZE_METRICS_SIZE;
        if(s->capabilities&freeze_command_capability(r->header.command)){
            bool mutation;
            size_t bytes=freeze_command_size(r->header.command);
            if(bytes&&bytes<=s->max_payload&&freeze_command_parse(r->header.command,r->payload,r->length,&mutation)&&bytes>cap)cap=bytes;
        }
        Sbp2WritePlan write;
        if((s->capabilities&SBP2_CAP_WRITE_ACK)&&sbp2_write_plan(r->header.command,r->payload,r->length,s->max_payload,&write)){
            size_t ack=8u+4u*write.count;if(ack>cap)cap=ack;
        }
        Sbp2ReadPlan plan;
        if(sbp2_read_plan(r->header.command,r->payload,r->length,s->max_payload,&plan) && plan.bytes>cap)cap=plan.bytes;
    }
    return cap;
}
bool request_execute(RequestContext* r,Sbp2ReadBackend backend,void* context)
{
    size_t cap=request_response_capacity(r);
    if(!cap)return false;
    r->state=REQUEST_EXECUTING;
    Sbp2Session* s=&r->owner->protocol;
    ResponseContext* out=&r->response;
    out->bytes=cap>sizeof(out->fallback)?memory_buffer_acquire(cap):NULL;
    out->leased=out->bytes!=NULL;
    if(!out->leased){out->bytes=out->fallback;cap=sizeof(out->fallback);}
    out->capacity=cap;
    bool ok=sbp2_dispatch(s,&r->header,r->payload,r->length,&out->header,out->bytes,cap,backend,context);
    if(!ok || out->header.payload_length>cap){device_session_close(r->owner);return false;}
    r->state=REQUEST_COMPLETE;return true;
}
void request_release(RequestContext* r)
{
    if(!r || r->state==REQUEST_EMPTY || r->state==REQUEST_RELEASED)return;
    if(r->state!=REQUEST_COMPLETE)device_session_close(r->owner);
    if(r->response.leased)memory_buffer_release(r->response.bytes,r->response.capacity);
    if(r->payload && r->payload!=r->inline_payload){memory_track_request(r->length,false);free(r->payload);}
    if(r->owner)r->owner->busy=false;
    memset(r,0,sizeof(*r));r->state=REQUEST_RELEASED;
}
