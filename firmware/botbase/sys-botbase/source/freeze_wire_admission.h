#ifndef BOTBASE_FREEZE_WIRE_ADMISSION_H
#define BOTBASE_FREEZE_WIRE_ADMISSION_H
#include "sbp2_registry.h"
#include "freeze_map_v2.h"
#define FREEZE_ID_REQUEST 24u
#define FREEZE_ID_ACK 48u
#define FREEZE_READBACK_REQUEST 32u
#define FREEZE_READBACK_ACK 48u
#define FREEZE_MAP_ACK 96u
#define SBP2_FREEZE_CAPS (SBP2_CAP_FREEZE_OWNERSHIP|SBP2_CAP_FREEZE_MAP_V2)
/* 66,67,69 remain reserved for the earlier research protocol. Do not reuse. */
static inline size_t freeze_wire_size(uint16_t command)
{
    switch(command){
        case SBP2_CMD_FREEZE_IDENTITY:return FREEZE_ID_ACK;
        case SBP2_CMD_FREEZE_OWNERSHIP:return FREEZE_OWNERSHIP_WIRE_SIZE;
        case SBP2_CMD_FREEZE_MAP_V2:return FREEZE_MAP_ACK;
        case SBP2_CMD_GET_FREEZE_READBACK:return FREEZE_READBACK_ACK;
        default:return 0;
    }
}
static inline uint32_t freeze_wire_cap(uint16_t command)
{
    return command==SBP2_CMD_FREEZE_MAP_V2||command==SBP2_CMD_GET_FREEZE_READBACK?
        SBP2_CAP_FREEZE_MAP_V2:SBP2_CAP_FREEZE_OWNERSHIP;
}
static inline bool freeze_wire_parse(uint16_t command,const uint8_t* p,size_t n,bool* mutation)
{
    if(!p||!mutation)return false;
    if(command==SBP2_CMD_FREEZE_IDENTITY){
        if(n!=FREEZE_ID_REQUEST||fo_get32(p)>1||fo_get32(p+4)||!fo_get64(p+8)||!fo_get64(p+16))return false;
        *mutation=fo_get32(p)==0;return true;
    }
    if(command==SBP2_CMD_FREEZE_OWNERSHIP){
        FreezeRequest q;if(!fo_parse(p,n,&q))return false;
        *mutation=q.op!=FO_OBSERVE;return true;
    }
    if(command==SBP2_CMD_GET_FREEZE_READBACK){
        if(n!=FREEZE_READBACK_REQUEST||!(fo_get64(p)||fo_get64(p+8))||!fo_get64(p+16)||!fo_get64(p+24))return false;
        *mutation=false;return true;
    }
    if(command!=SBP2_CMD_FREEZE_MAP_V2||n<F2_HEADER||fo_get32(p)>F2_ABORT||fo_get32(p+76))return false;
    uint32_t op=fo_get32(p),size=fo_get32(p+4),total=fo_get32(p+64),index=fo_get32(p+72);
    uint64_t offset=fo_get64(p+56);
    if(!total||total>F2_MAX_BYTES||offset>UINT64_MAX-(total-1u)||!fo_get64(p+24)||!fo_get64(p+32)||
       !(fo_get64(p+8)||fo_get64(p+16))||!(fo_get64(p+40)||fo_get64(p+48))||size>F2_CHUNK||n!=F2_HEADER+size)return false;
    if(op==F2_STAGE){
        if(index>=(total+F2_CHUNK-1u)/F2_CHUNK)return false;
        uint32_t rest=total-index*F2_CHUNK;
        if(size!=(rest>F2_CHUNK?F2_CHUNK:rest))return false;
    }else if(size||index)return false;
    *mutation=op!=F2_STATUS;return true;
}
#endif
