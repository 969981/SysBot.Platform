#ifndef BOTBASE_FREEZE_DISPATCH_H
#define BOTBASE_FREEZE_DISPATCH_H
#include "sbp2_registry.h"
#include "freeze_map_protocol.h"
#include "freeze_map_v2_dispatch.h"
#define FREEZE_ID_REQUEST 24u
#define FREEZE_ID_ACK 48u
#define FREEZE_SNAPSHOT_SIZE (FM_ACK_SIZE+FM_MAX_COUNT*16u+FM_MAX_BYTES)
static inline size_t freeze_command_size(uint16_t command){
    switch(command){
        case SBP2_CMD_FREEZE_IDENTITY:return FREEZE_ID_ACK;
        case SBP2_CMD_FREEZE_OWNERSHIP:return FREEZE_OWNERSHIP_WIRE_SIZE;
        case SBP2_CMD_FREEZE_MAP:return FM_ACK_SIZE;
        case SBP2_CMD_FREEZE_SNAPSHOT:return FREEZE_SNAPSHOT_SIZE;
        case SBP2_CMD_FREEZE_MAP_V2:return F2_ACK_SIZE;
        default:return 0;
    }
}
static inline uint32_t freeze_command_capability(uint16_t command){
    return command==SBP2_CMD_FREEZE_MAP_V2?SBP2_CAP_FREEZE_MAP_V2:SBP2_CAP_FREEZE_OWNERSHIP;
}
static inline bool freeze_command_parse(uint16_t command,const uint8_t* p,size_t n,bool* mutation){
    if(!p||!mutation)return false;
    if(command==SBP2_CMD_FREEZE_IDENTITY){
        if(n!=FREEZE_ID_REQUEST||fo_get32(p)>1||fo_get32(p+4)||!fo_get64(p+8)||!fo_get64(p+16))return false;
        *mutation=fo_get32(p)==0;return true;
    }
    if(command==SBP2_CMD_FREEZE_OWNERSHIP){
        FreezeRequest q;if(!fo_parse(p,n,&q))return false;*mutation=q.op!=FO_OBSERVE;return true;
    }
    if(command==SBP2_CMD_FREEZE_MAP_V2){
        /* Header-only validation also used by portable session admission. */
        if(n<F2_HEADER||fo_get32(p)>F2_ABORT||fo_get32(p+76))return false;
        uint32_t op=fo_get32(p),size=fo_get32(p+4),total=fo_get32(p+64),index=fo_get32(p+72);
        uint64_t offset=fo_get64(p+56);
        if(!total||total>F2_MAX_BYTES||offset>UINT64_MAX-(total-1u)||!fo_get64(p+24)||!fo_get64(p+32)||
            !(fo_get64(p+8)||fo_get64(p+16))||!(fo_get64(p+40)||fo_get64(p+48))||size>F2_CHUNK||n!=F2_HEADER+size)return false;
        if(op==F2_STAGE){
            if(index>=(total+F2_CHUNK-1u)/F2_CHUNK)return false;
            uint32_t rest=total-index*F2_CHUNK;if(size!=(rest>F2_CHUNK?F2_CHUNK:rest))return false;
        }else if(size||index)return false;
        *mutation=op!=F2_STATUS;return true;
    }
    FreezeMapRequest q;
    if(!fm_parse(p,n,&q))return false;
    if(command==SBP2_CMD_FREEZE_SNAPSHOT&&q.op!=FM_COUNT)return false;
    if(command!=SBP2_CMD_FREEZE_MAP&&command!=SBP2_CMD_FREEZE_SNAPSHOT)return false;
    *mutation=q.op!=FM_COUNT;return true;
}
#endif
