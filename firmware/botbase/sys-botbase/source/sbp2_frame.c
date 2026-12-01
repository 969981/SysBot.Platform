#include "sbp2_frame.h"
#include <string.h>
static uint16_t get16(const uint8_t* p) { return (uint16_t)((uint16_t)p[0] | ((uint16_t)p[1]<<8)); }
static uint32_t get32(const uint8_t* p) { return (uint32_t)p[0] | ((uint32_t)p[1]<<8) | ((uint32_t)p[2]<<16) | ((uint32_t)p[3]<<24); }
static void put16(uint8_t* p,uint16_t n) { p[0]=(uint8_t)n; p[1]=(uint8_t)(n>>8); }
static void put32(uint8_t* p,uint32_t n) { for(unsigned i=0;i<4;i++) p[i]=(uint8_t)(n>>(i*8)); }
static bool valid(const Sbp2Header* h)
{
    if(!h || h->flags>SBP2_RESPONSE || !h->request_id || !h->command || h->payload_length>SBP2_MAX_PAYLOAD) return false;
    bool response=h->flags==SBP2_RESPONSE;
    if(!response && h->status!=SBP2_STATUS_OK) return false;
    if(response && h->status>SBP2_STATUS_OUTCOME_UNKNOWN) return false;
    if(response && h->status!=SBP2_STATUS_OK && h->payload_length) return false;
    if(h->command==SBP2_CMD_HELLO)
        return h->session_epoch==0 ? (!response || h->status!=SBP2_STATUS_OK) : (response && h->status==SBP2_STATUS_OK);
    return h->session_epoch!=0;
}
bool sbp2_encode(const Sbp2Header* h,uint8_t* output,size_t size)
{
    if(!output || size!=SBP2_HEADER_SIZE || !valid(h)) return false;
    memset(output,0,size); memcpy(output,"SBP2",4);
    put16(output+4,2); put16(output+6,h->flags); put32(output+8,h->request_id);
    put16(output+12,h->command); put16(output+14,h->status);
    put32(output+16,h->payload_length); put32(output+20,h->session_epoch);
    return true;
}
bool sbp2_decode(const uint8_t* input,size_t size,Sbp2Header* h)
{
    if(!input || !h || size!=SBP2_HEADER_SIZE || memcmp(input,"SBP2",4) || get16(input+4)!=2 ||
       get32(input+24) || get32(input+28)) return false;
    Sbp2Header result={.flags=get16(input+6),.request_id=get32(input+8),.command=get16(input+12),
        .status=get16(input+14),.payload_length=get32(input+16),.session_epoch=get32(input+20)};
    if(!valid(&result)) return false;
    *h=result; return true;
}
bool sbp2_matches(const Sbp2Header* req,const Sbp2Header* res)
{
    return valid(req) && valid(res) && req->flags==0 && res->flags==SBP2_RESPONSE &&
        req->request_id==res->request_id && req->command==res->command &&
        (req->command==SBP2_CMD_HELLO || req->session_epoch==res->session_epoch);
}
bool sbp2_known_command(uint16_t command)
{
    switch(command) {
        case SBP2_CMD_HELLO:
        case SBP2_CMD_GET_CAPABILITIES:
        case SBP2_CMD_GET_DEVICE_IDENTITY:
        case SBP2_CMD_GET_PERFORMANCE_METRICS:
        case SBP2_CMD_GET_RUNTIME_METRICS:
        case SBP2_CMD_HID_CONTROL:
        case SBP2_CMD_HID_SEQUENCE:
        case SBP2_CMD_CAPTURE_SCREENSHOT:
        case SBP2_CMD_READ_MAIN:
        case SBP2_CMD_READ_HEAP:
        case SBP2_CMD_READ_ABSOLUTE:
        case SBP2_CMD_READ_BATCH:
        case SBP2_CMD_READ_POINTER:
        case SBP2_CMD_READ_POINTER_BATCH:
        case SBP2_CMD_WRITE_MEMORY:
        case SBP2_CMD_WRITE_BATCH:
        case SBP2_CMD_FREEZE_IDENTITY:
        case SBP2_CMD_FREEZE_OWNERSHIP:
        case SBP2_CMD_FREEZE_MAP_V2:
        case SBP2_CMD_GET_FREEZE_READBACK:
            return true;
        default: return false;
    }
}
