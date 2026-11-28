#ifndef BOTBASE_FREEZE_DISPATCH_H
#define BOTBASE_FREEZE_DISPATCH_H
#include "sbp2_registry.h"
#include "freeze_map_protocol.h"
#define FREEZE_ID_REQUEST 24u
#define FREEZE_ID_ACK 48u
#define FREEZE_SNAPSHOT_SIZE (FM_ACK_SIZE+FM_MAX_COUNT*16u+FM_MAX_BYTES)
static inline size_t freeze_command_size(uint16_t command){
    switch(command){
        case SBP2_CMD_FREEZE_IDENTITY:return FREEZE_ID_ACK;
        case SBP2_CMD_FREEZE_OWNERSHIP:return FREEZE_OWNERSHIP_WIRE_SIZE;
        case SBP2_CMD_FREEZE_MAP:return FM_ACK_SIZE;
        case SBP2_CMD_FREEZE_SNAPSHOT:return FREEZE_SNAPSHOT_SIZE;
        default:return 0;
    }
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
    FreezeMapRequest q;
    if(!fm_parse(p,n,&q))return false;
    if(command==SBP2_CMD_FREEZE_SNAPSHOT&&q.op!=FM_COUNT)return false;
    if(command!=SBP2_CMD_FREEZE_MAP&&command!=SBP2_CMD_FREEZE_SNAPSHOT)return false;
    *mutation=q.op!=FM_COUNT;return true;
}
#endif
