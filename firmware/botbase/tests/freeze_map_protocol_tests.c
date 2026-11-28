#include <assert.h>
#include <stdio.h>
#include "../sys-botbase/source/freeze_map_protocol.h"
int main(void){
    uint8_t b[52]={1,0,0,0,4};
    fo_put64(b+8,1);fo_put64(b+16,2);fo_put64(b+24,3);fo_put64(b+32,4);fo_put64(b+40,8);
    FreezeMapRequest r;assert(fm_parse(b,52,&r)&&r.op==FM_PUT&&r.size==4&&r.offset==8);
    assert(!fm_parse(b,51,&r));assert(!fm_parse(b,53,&r));
    fo_put64(b+40,UINT64_MAX);assert(!fm_parse(b,52,&r));
    fo_put64(b+40,8);fo_put64(b+32,0);assert(!fm_parse(b,52,&r));
    b[0]=FM_COUNT;b[4]=0;fo_put64(b+40,0);assert(fm_parse(b,48,&r));
    b[0]=FM_CLEAR;assert(!fm_parse(b,48,&r));fo_put64(b+32,4);assert(fm_parse(b,48,&r));
    assert(fm_range(8,4,12)&&!fm_range(8,5,12)&&!fm_range(UINT64_MAX,1,12));
    assert(fm_overlap(8,4,11,2)&&!fm_overlap(8,4,12,2));
    assert(fm_budget(255,65536,4096,4096)&&!fm_budget(255,65532,0,4)&&!fm_budget(1,65536,0,1));
    FreezeMapAck a={FM_APPLIED,FO_ACTIVE,{1,2},3,5,1,4};uint8_t ack[48];fm_encode_ack(&a,ack);
    assert(fo_get32(ack)==FM_APPLIED&&fo_get64(ack+32)==5&&fo_get32(ack+40)==1&&fo_get32(ack+44)==4);
    puts("freeze map: strict wire, range, overlap, budget and ACK vectors passed");return 0;
}
