#include "sbp2_session.h"
#include "sbp2_write.h"
#include "controller_session.h"
#include "sbp2_screen.h"
#include "freeze_dispatch.h"
#include "freeze_worker_metrics.h"
#include <string.h>
static uint32_t u32(const uint8_t* p) { return (uint32_t)p[0]|((uint32_t)p[1]<<8)|((uint32_t)p[2]<<16)|((uint32_t)p[3]<<24); }
static uint64_t u64(const uint8_t* p) { return (uint64_t)u32(p)|((uint64_t)u32(p+4)<<32); }
static void put32(uint8_t* p,uint32_t n) { for(unsigned i=0;i<4;i++)p[i]=(uint8_t)(n>>(8*i)); }
static uint32_t caps(uint32_t value) {
    value &= SBP2_READ_CAPS|SBP2_META_CAPS|SBP2_CAP_DUAL_TRANSPORT|SBP2_WRITE_CAPS|SBP2_CAP_RUNTIME_METRICS|SBP2_CAP_HID_CONTROL|SBP2_CAP_HID_SEQUENCE|SBP2_CAP_SCREENSHOT|SBP2_CAP_FREEZE_OWNERSHIP|SBP2_CAP_FREEZE_MAP_V2;
    if(!(value&SBP2_CAP_HID_CONTROL))value&=~SBP2_CAP_HID_SEQUENCE;
    if(!(value&SBP2_CAP_DEVICE_IDENTITY))value&=~SBP2_WRITE_CAPS;
    if(!(value&SBP2_CAP_WRITE_ACK))value&=~(SBP2_CAP_WRITE_READBACK|SBP2_CAP_FREEZE_OWNERSHIP);
    if(!(value&SBP2_CAP_FREEZE_OWNERSHIP))value&=~SBP2_CAP_FREEZE_MAP_V2;
    if(!(value&SBP2_CAP_READ_POINTER)) value &= ~SBP2_CAP_POINTER_PREFIX_REUSE;
    return value;
}
static bool range_ok(uint32_t base,uint64_t address,uint32_t size,uint32_t limit)
{
    uint64_t max=base==1?UINT32_MAX:UINT64_MAX;
    return base<=2 && size && size<=limit && address<=max && size-1<=max-address;
}
bool sbp2_session_init(Sbp2Session* s,uint32_t epoch,uint32_t supported,uint32_t max)
{
    if(!s || !epoch || max<16 || max>SBP2_MAX_PAYLOAD) return false;
    *s=(Sbp2Session){.epoch=epoch,.supported=caps(supported),.server_limit=max}; return true;
}
void sbp2_session_close(Sbp2Session* s) { if(s) { s->active=false; s->closed=true; s->capabilities=0; s->max_payload=0; } }
bool sbp2_read_plan(uint16_t command,const uint8_t* data,size_t len,uint32_t limit,Sbp2ReadPlan* plan)
{
    if(!data || !plan || !len || len>limit || limit>SBP2_MAX_PAYLOAD) return false;
    Sbp2ReadPlan p={.command=command,.payload=data,.payload_length=len,.count=1};
    if(command>=SBP2_CMD_READ_MAIN && command<=SBP2_CMD_READ_ABSOLUTE) {
        if(len!=12) return false;
        p.base=command-SBP2_CMD_READ_MAIN; p.bytes=u32(data+8);
        if(!range_ok(p.base,u64(data),p.bytes,limit)) return false;
    } else if(command==SBP2_CMD_READ_BATCH) {
        if(len<8) return false;
        p.base=u32(data); p.count=u32(data+4);
        if(!p.count || p.count>SBP2_MAX_BATCH || len!=8u+12u*p.count) return false;
        for(uint32_t i=0;i<p.count;i++) {
            const uint8_t* entry=data+8+12*i;
            uint32_t n=u32(entry+8);
            if(!range_ok(p.base,u64(entry),n,limit-p.bytes)) return false;
            p.bytes+=n;
        }
    } else if(command==SBP2_CMD_READ_POINTER || command==SBP2_CMD_READ_POINTER_BATCH) {
        if(len<8) return false;
        p.flags=u32(data); p.count=command==SBP2_CMD_READ_POINTER?1:u32(data+4);
        if(p.flags>1 || (command==SBP2_CMD_READ_POINTER && p.flags) || !p.count || p.count>SBP2_MAX_BATCH) return false;
        size_t pos=command==SBP2_CMD_READ_POINTER?4:8;
        for(uint32_t i=0;i<p.count;i++) {
            if(len-pos<8) return false;
            uint32_t n=u32(data+pos), depth=u32(data+pos+4); pos+=8;
            if(!n || n>limit-p.bytes || depth<2 || depth>SBP2_MAX_JUMPS || len-pos<8u*depth) return false;
            p.bytes+=n; pos+=8u*depth;
        }
        if(pos!=len) return false;
    } else return false;
    *plan=p; return true;
}
bool sbp2_plan_range(const Sbp2ReadPlan* p,uint32_t index,Sbp2Range* range)
{
    if(!p || !range || index>=p->count || p->command<SBP2_CMD_READ_MAIN || p->command>SBP2_CMD_READ_BATCH) return false;
    const uint8_t* entry=p->payload+(p->command==SBP2_CMD_READ_BATCH?8+12*index:0);
    *range=(Sbp2Range){u64(entry),u32(entry+8)}; return true;
}
bool sbp2_plan_pointer(const Sbp2ReadPlan* p,uint32_t index,Sbp2Pointer* out)
{
    if(!p || !out || index>=p->count || (p->command!=SBP2_CMD_READ_POINTER && p->command!=SBP2_CMD_READ_POINTER_BATCH)) return false;
    size_t pos=p->command==SBP2_CMD_READ_POINTER?4:8;
    for(uint32_t i=0;i<index;i++) pos+=8u+8u*u32(p->payload+pos+4);
    out->length=u32(p->payload+pos); out->count=u32(p->payload+pos+4); pos+=8;
    for(uint32_t i=0;i<out->count;i++) {
        uint64_t raw=u64(p->payload+pos+8*i);
        out->jumps[i]=raw<=INT64_MAX?(int64_t)raw:-1-(int64_t)(UINT64_MAX-raw);
    }
    return true;
}
static void capability_body(uint8_t* out,uint32_t negotiated,uint32_t max)
{
    memset(out,0,16); put32(out,negotiated); put32(out+4,max);
}
bool sbp2_dispatch(Sbp2Session* s,const Sbp2Header* r,const uint8_t* payload,size_t len,
    Sbp2Header* response,uint8_t* out,size_t capacity,Sbp2ReadBackend backend,void* context)
{
    uint8_t header[SBP2_HEADER_SIZE];
    if(!s || s->closed || !r || !response || r->flags!=0 || !sbp2_encode(r,header,sizeof(header)) ||
        r->payload_length!=len || (len && !payload)) { sbp2_session_close(s); return false; }
    *response=(Sbp2Header){.flags=SBP2_RESPONSE,.request_id=r->request_id,.command=r->command,.session_epoch=r->session_epoch};
    if(r->command==SBP2_CMD_HELLO) {
        if(s->active) { response->status=SBP2_STATUS_INVALID_SESSION; sbp2_session_close(s); return true; }
        if(len!=8 || u32(payload+4)<16 || u32(payload+4)>SBP2_MAX_PAYLOAD) {
            response->status=SBP2_STATUS_INVALID_ARGUMENT; sbp2_session_close(s); return true;
        }
        if(!out || capacity<16) { response->status=SBP2_STATUS_INTERNAL_ERROR; sbp2_session_close(s); return true; }
        s->capabilities=backend?caps(u32(payload)&s->supported):0;
        s->max_payload=u32(payload+4)<s->server_limit?u32(payload+4):s->server_limit;
        if(s->max_payload<SBP2_IDENTITY_SIZE) s->capabilities&=~SBP2_CAP_DEVICE_IDENTITY;
        if(s->max_payload<SBP2_METRICS_SIZE) s->capabilities&=~SBP2_CAP_METRICS;
        if(s->max_payload<SBP2_WRITE_MIN_REQUEST)s->capabilities&=~SBP2_WRITE_CAPS;
        if(s->max_payload<SBP2_RUNTIME_METRICS_SIZE)s->capabilities&=~SBP2_CAP_RUNTIME_METRICS;
        if(s->max_payload<SBP2_HID_SIZE)s->capabilities&=~SBP2_CAP_HID_CONTROL;
        if(s->max_payload<28)s->capabilities&=~SBP2_CAP_HID_SEQUENCE;
        if(s->max_payload<FREEZE_SNAPSHOT_SIZE)s->capabilities&=~SBP2_CAP_FREEZE_OWNERSHIP;
        if(!(s->capabilities&SBP2_CAP_FREEZE_OWNERSHIP)||s->max_payload<F2_HEADER+F2_CHUNK)s->capabilities&=~SBP2_CAP_FREEZE_MAP_V2;
        if(s->max_payload<SBP2_SCREEN_CAP)s->capabilities&=~SBP2_CAP_SCREENSHOT;
        s->last_request=r->request_id; s->active=true;
        response->session_epoch=s->epoch; response->payload_length=16;
        capability_body(out,s->capabilities,s->max_payload); return true;
    }
    if(!s->active || r->session_epoch!=s->epoch || r->request_id<=s->last_request) {
        response->status=SBP2_STATUS_INVALID_SESSION; sbp2_session_close(s); return true;
    }
    s->last_request=r->request_id;
    if(len>s->max_payload) { response->status=SBP2_STATUS_INVALID_ARGUMENT; return true; }
    if(r->command==SBP2_CMD_GET_CAPABILITIES) {
        if(len) response->status=SBP2_STATUS_INVALID_ARGUMENT;
        else if(!out || capacity<16) response->status=SBP2_STATUS_INTERNAL_ERROR;
        else { capability_body(out,s->capabilities,s->max_payload); response->payload_length=16; }
        return true;
    }
    if(r->command==SBP2_CMD_GET_DEVICE_IDENTITY || r->command==SBP2_CMD_GET_PERFORMANCE_METRICS || r->command==SBP2_CMD_GET_RUNTIME_METRICS) {
        uint32_t cap=r->command==SBP2_CMD_GET_DEVICE_IDENTITY?SBP2_CAP_DEVICE_IDENTITY:r->command==SBP2_CMD_GET_RUNTIME_METRICS?SBP2_CAP_RUNTIME_METRICS:SBP2_CAP_METRICS;
        uint32_t bytes=r->command==SBP2_CMD_GET_DEVICE_IDENTITY?SBP2_IDENTITY_SIZE:r->command==SBP2_CMD_GET_RUNTIME_METRICS?SBP2_RUNTIME_METRICS_SIZE:SBP2_METRICS_SIZE;
        if(!(s->capabilities&cap) || !backend) response->status=SBP2_STATUS_UNSUPPORTED_COMMAND;
        else if(len) response->status=SBP2_STATUS_INVALID_ARGUMENT;
        else if(!out || capacity<bytes) response->status=SBP2_STATUS_INTERNAL_ERROR;
        else {
            Sbp2ReadPlan meta={.command=r->command,.bytes=bytes};
            if(backend(context,&meta,out,bytes))response->payload_length=bytes;
            else {memset(out,0,bytes);response->status=SBP2_STATUS_READ_FAILED;}
        }
        return true;
    }
    if(r->command==SBP2_CMD_CAPTURE_SCREENSHOT){
        if(!(s->capabilities&SBP2_CAP_SCREENSHOT)||!backend){response->status=SBP2_STATUS_UNSUPPORTED_COMMAND;return true;}
        if(len){response->status=SBP2_STATUS_INVALID_ARGUMENT;return true;}
        if(!out||capacity<SBP2_SCREEN_CAP){response->status=SBP2_STATUS_INTERNAL_ERROR;return true;}
        Sbp2ReadPlan plan={.command=r->command,.bytes=SBP2_SCREEN_CAP};
        if(backend(context,&plan,out,SBP2_SCREEN_CAP)){
            uint32_t size=u32(out);
            if(sbp2_jpeg_valid(out+4,size)){response->payload_length=4+size;return true;}
        }
        response->status=SBP2_STATUS_READ_FAILED;return true;
    }
    if(r->command==SBP2_CMD_GET_FREEZE_METRICS){
        if(!(s->capabilities&SBP2_CAP_FREEZE_MAP_V2)||!backend){response->status=SBP2_STATUS_UNSUPPORTED_COMMAND;return true;}
        if(len){response->status=SBP2_STATUS_INVALID_ARGUMENT;return true;}
        if(!out||capacity<FREEZE_METRICS_SIZE){response->status=SBP2_STATUS_INTERNAL_ERROR;return true;}
        Sbp2ReadPlan meta={.command=r->command,.bytes=FREEZE_METRICS_SIZE};
        if(!backend(context,&meta,out,FREEZE_METRICS_SIZE)){response->status=SBP2_STATUS_READ_FAILED;return true;}
        response->payload_length=FREEZE_METRICS_SIZE;return true;
    }
    size_t freeze_size=freeze_command_size(r->command);
    if(freeze_size){
        bool mutation=false;
        if(!(s->capabilities&freeze_command_capability(r->command))||!backend){response->status=SBP2_STATUS_UNSUPPORTED_COMMAND;return true;}
        if(!freeze_command_parse(r->command,payload,len,&mutation)){response->status=SBP2_STATUS_INVALID_ARGUMENT;return true;}
        if(!out||capacity<freeze_size||freeze_size>s->max_payload){response->status=SBP2_STATUS_INTERNAL_ERROR;return true;}
        Sbp2ReadPlan operation={.command=r->command,.bytes=(uint32_t)freeze_size,.payload=payload,.payload_length=len};
        if(!backend(context,&operation,out,freeze_size)){
            memset(out,0,freeze_size);
            response->status=mutation?SBP2_STATUS_OUTCOME_UNKNOWN:SBP2_STATUS_READ_FAILED;
            if(mutation)sbp2_session_close(s);
            return true;
        }
        response->payload_length=(uint32_t)freeze_size;return true;
    }
    if(r->command==SBP2_CMD_HID_SEQUENCE){
        if(!(s->capabilities&SBP2_CAP_HID_SEQUENCE)||!backend){response->status=SBP2_STATUS_UNSUPPORTED_COMMAND;return true;}
        ControllerStep steps[HID_SEQUENCE_MAX];uint32_t count;
        if(!controller_sequence_parse(payload,len,steps,&count)){response->status=SBP2_STATUS_INVALID_ARGUMENT;return true;}
        if(!out||capacity<4){response->status=SBP2_STATUS_INTERNAL_ERROR;return true;}
        Sbp2ReadPlan plan={.command=r->command,.bytes=4,.payload=payload,.payload_length=len,.count=count};
        if(!backend(context,&plan,out,4)){response->status=SBP2_STATUS_OUTCOME_UNKNOWN;sbp2_session_close(s);return true;}
        response->payload_length=4;return true;
    }
    if(r->command==SBP2_CMD_HID_CONTROL){
        if(!(s->capabilities&SBP2_CAP_HID_CONTROL)||!backend){response->status=SBP2_STATUS_UNSUPPORTED_COMMAND;return true;}
        ControllerOperation op;ControllerState value;
        if(!controller_parse(payload,len,&op,&value)){response->status=SBP2_STATUS_INVALID_ARGUMENT;return true;}
        if(!out||capacity<4){response->status=SBP2_STATUS_INTERNAL_ERROR;return true;}
        Sbp2ReadPlan operation={.command=r->command,.bytes=4,.payload=payload,.payload_length=len};
        if(!backend(context,&operation,out,4)){response->status=SBP2_STATUS_OUTCOME_UNKNOWN;sbp2_session_close(s);return true;}
        response->payload_length=4;return true;
    }
    if(r->command==SBP2_CMD_WRITE_MEMORY || r->command==SBP2_CMD_WRITE_BATCH){
        if(!(s->capabilities&SBP2_CAP_WRITE_ACK)||!backend){response->status=SBP2_STATUS_UNSUPPORTED_COMMAND;return true;}
        Sbp2WritePlan w;
        if(!sbp2_write_plan(r->command,payload,len,s->max_payload,&w)){response->status=SBP2_STATUS_INVALID_ARGUMENT;return true;}
        if(w.flags && !(s->capabilities&SBP2_CAP_WRITE_READBACK)){response->status=SBP2_STATUS_UNSUPPORTED_COMMAND;return true;}
        size_t bytes=8u+4u*w.count;
        if(!out||capacity<bytes){response->status=SBP2_STATUS_INTERNAL_ERROR;return true;}
        Sbp2ReadPlan operation={.command=r->command,.bytes=(uint32_t)bytes,.count=w.count,.flags=w.flags,.payload=payload,.payload_length=len};
        if(!backend(context,&operation,out,bytes)){memset(out,0,bytes);response->status=SBP2_STATUS_OUTCOME_UNKNOWN;sbp2_session_close(s);return true;}
        response->payload_length=(uint32_t)bytes;return true;
    }
    uint32_t required=0;
    switch(r->command) {
        case SBP2_CMD_READ_MAIN: case SBP2_CMD_READ_HEAP: case SBP2_CMD_READ_ABSOLUTE: required=SBP2_CAP_READ_MEMORY; break;
        case SBP2_CMD_READ_BATCH: required=SBP2_CAP_READ_BATCH; break;
        case SBP2_CMD_READ_POINTER: case SBP2_CMD_READ_POINTER_BATCH: required=SBP2_CAP_READ_POINTER; break;
        default: response->status=SBP2_STATUS_UNSUPPORTED_COMMAND; return true;
    }
    if(!(s->capabilities&required) || !backend) { response->status=SBP2_STATUS_UNSUPPORTED_COMMAND; return true; }
    Sbp2ReadPlan plan;
    if(!sbp2_read_plan(r->command,payload,len,s->max_payload,&plan)) { response->status=SBP2_STATUS_INVALID_ARGUMENT; return true; }
    if(plan.flags && !(s->capabilities&SBP2_CAP_POINTER_PREFIX_REUSE)) { response->status=SBP2_STATUS_UNSUPPORTED_COMMAND; return true; }
    if(!out || capacity<plan.bytes) { response->status=SBP2_STATUS_INTERNAL_ERROR; return true; }
    if(!backend(context,&plan,out,plan.bytes)) {
        memset(out,0,plan.bytes); response->status=SBP2_STATUS_READ_FAILED; return true;
    }
    response->payload_length=plan.bytes; return true;
}
