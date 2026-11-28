/* Actual RequestRuntime/Session/Scheduler, fake device backend, channel labels
 * only. Not physical TCP/USB or runtime_backend. */
#include "request_runtime.h"
#include "request_scheduler.h"
#include "freeze_wire_admission.h"
#include "memory_plan.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>
static unsigned calls,mutations;
static bool fail;
static bool backend(void* ctx,const Sbp2ReadPlan* p,uint8_t* out,size_t n)
{
    (void)ctx;
    bool mutation=false;assert(freeze_wire_parse(p->command,p->payload,p->payload_length,&mutation));
    assert(n==freeze_wire_size(p->command));calls++;if(mutation)mutations++;
    memset(out,0x5a,n);return !fail;
}
static void hello(DeviceSession* d,DeviceChannel channel,uint32_t epoch,uint32_t supported,uint32_t requested,uint32_t max)
{
    assert(device_session_open(d,channel,epoch,supported,SBP2_MAX_PAYLOAD));
    uint8_t body[8];fo_put32(body,requested);fo_put32(body+4,max);
    Sbp2Header h={.request_id=1,.command=SBP2_CMD_HELLO,.payload_length=8};
    RequestContext r={0};assert(request_begin(&r,d,&h));memcpy(r.payload,body,8);
    assert(request_received(&r,8)&&request_execute(&r,backend,NULL)&&r.response.header.status==0);
    request_release(&r);
}
static void exchange(DeviceSession* d,uint32_t id,uint16_t command,const uint8_t* body,size_t len,size_t cap,uint16_t status)
{
    RequestContext r={0};Sbp2Header h={.request_id=id,.session_epoch=d->protocol.epoch,.command=command,.payload_length=(uint32_t)len};
    assert(request_begin(&r,d,&h));if(len)memcpy(r.payload,body,len);
    assert(request_received(&r,len)&&request_response_capacity(&r)==cap);
    RequestScheduler scheduler={0};RequestTicket ticket={0};
    assert(scheduler_submit(&scheduler,&ticket,cap)&&scheduler_take(&scheduler,&ticket));
    assert(request_execute(&r,backend,NULL)&&r.response.header.status==status);
    assert(r.response.header.payload_length==(status?0:freeze_wire_size(command)));
    assert(scheduler_complete(&scheduler,&ticket));request_release(&r);assert(scheduler_release(&scheduler,&ticket));
    assert(!scheduler.reserved&&!scheduler.outstanding&&memory_runtime_stats().live_response==0);
}
int main(void)
{
    uint32_t all=SBP2_FREEZE_CAPS|SBP2_CAP_WRITE_ACK|SBP2_CAP_DEVICE_IDENTITY;
    DeviceSession d;
    uint8_t id[24]={0};fo_put64(id+8,1);fo_put64(id+16,2);
    hello(&d,DEVICE_TCP,1,all,SBP2_FREEZE_CAPS,SBP2_MAX_PAYLOAD);
    assert(!(d.protocol.capabilities&SBP2_FREEZE_CAPS));
    exchange(&d,2,SBP2_CMD_FREEZE_IDENTITY,id,sizeof(id),16,SBP2_STATUS_UNSUPPORTED_COMMAND);
    hello(&d,DEVICE_USB,2,all,all,96);
    assert((d.protocol.capabilities&SBP2_FREEZE_CAPS)==SBP2_CAP_FREEZE_OWNERSHIP);
    uint8_t map[F2_HEADER+F2_CHUNK]={0};fo_put64(map+8,1);fo_put64(map+24,2);fo_put64(map+32,3);fo_put64(map+40,4);fo_put32(map+64,4096);
    exchange(&d,2,SBP2_CMD_FREEZE_MAP_V2,map,F2_HEADER,16,SBP2_STATUS_UNSUPPORTED_COMMAND);
    for(unsigned channel=DEVICE_TCP;channel<=DEVICE_USB;channel++){
        hello(&d,(DeviceChannel)channel,3+channel,all,all,SBP2_MAX_PAYLOAD);
        assert((d.protocol.capabilities&SBP2_FREEZE_CAPS)==SBP2_FREEZE_CAPS);
        unsigned before=calls,prior=mutations;
        exchange(&d,2,SBP2_CMD_FREEZE_IDENTITY,id,23,16,SBP2_STATUS_INVALID_ARGUMENT);
        exchange(&d,3,SBP2_CMD_FREEZE_IDENTITY,id,sizeof(id),48,0);
        fo_put32(map,F2_STAGE);fo_put32(map+4,F2_CHUNK);
        exchange(&d,4,SBP2_CMD_FREEZE_MAP_V2,map,sizeof(map),96,0);
        fo_put32(map,F2_COMMIT);fo_put32(map+4,0);
        fail=true;exchange(&d,5,SBP2_CMD_FREEZE_MAP_V2,map,F2_HEADER,96,SBP2_STATUS_OUTCOME_UNKNOWN);
        assert(d.protocol.closed&&mutations==prior+3);
        /* Fresh session observes only; no automatic retry of unknown commit. */
        hello(&d,(DeviceChannel)channel,10+channel,all,all,SBP2_MAX_PAYLOAD);
        fo_put32(map,F2_STATUS);
        exchange(&d,2,SBP2_CMD_FREEZE_MAP_V2,map,F2_HEADER,96,SBP2_STATUS_READ_FAILED);
        assert(!d.protocol.closed);
        fail=false;exchange(&d,3,SBP2_CMD_FREEZE_MAP_V2,map,F2_HEADER,96,0);
        assert(calls==before+5&&mutations==prior+3);
    }
    printf("{\"environment\":\"host_sbp2_request_scheduler_mock_backend\",\"hardware_verified\":false,\"channel_models\":2,\"backend_calls\":%u,\"mutation_calls\":%u,\"negotiation_and_unknown_outcome_verified\":true,\"live_wire_advertised\":false}\n",calls,mutations);
}
