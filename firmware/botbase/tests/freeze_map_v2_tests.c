#include "../sys-botbase/source/freeze_map_v2.h"
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static F2Manifest manifest(const FreezeOwnership* o,const uint8_t* data,uint32_t size){
    return (F2Manifest){o->boot,{5,6},o->process,o->generation,4096,size,~f2_crc_update(UINT32_MAX,data,size)};
}
static void upload(F2Stage* s,F2Manifest m,FreezeOwnership* o,const uint8_t* data){
    for(uint32_t i=0;i<(m.total+F2_CHUNK-1)/F2_CHUNK;i++){
        uint32_t pos=i*F2_CHUNK,size=m.total-pos;if(size>F2_CHUNK)size=F2_CHUNK;
        F2Request q={F2_STAGE,m,i,size,data+pos};
        assert(f2_stage(s,&q,o,77)==F2_OK);
        assert(f2_stage(s,&q,o,77)==F2_INVALID);
    }
}
int main(void){
    assert(~f2_crc_update(UINT32_MAX,(const uint8_t*)"123456789",9)==0xCBF43926u);
    FreezeOwnership owner;assert(fo_init(&owner,(FreezeNonce){1,2},3,FO_MODE_ACTIVE));
    F2Stage s={0};uint32_t total=43008u*8u;
    uint8_t* data=malloc(total);assert(data);for(uint32_t i=0;i<total;i++)data[i]=(uint8_t)(i*13u);
    F2Manifest m=manifest(&owner,data,total);
    FreezeBlock* live=calloc(FREEZE_DIC_LENGTH,sizeof(*live));assert(live);
    live[0]=(FreezeBlock){1,1,malloc(1),1,77};assert(live[0].vData);live[0].vData[0]=99;
    FreezeBlock* original=live;
    F2Manifest wrong=m;wrong.total=F2_MAX_BYTES+1;
    assert(f2_begin(&s,&wrong,&owner,77,1000000)==F2_INVALID);
    assert(f2_begin(&s,&m,&owner,77,4096)==F2_INVALID);
    assert(f2_begin(&s,&m,&owner,77,1000000)==F2_OK);
    assert(f2_begin(&s,&m,&owner,77,1000000)==F2_BUSY);
    assert(f2_commit(&s,&m,&owner,77,1000000,&live)==F2_INCOMPLETE);
    assert(f2_verify(&s,&m,&owner,77)==F2_INCOMPLETE);
    F2Request out_of_order={F2_STAGE,m,1,F2_CHUNK,data};
    assert(f2_stage(&s,&out_of_order,&owner,77)==F2_INVALID);
    upload(&s,m,&owner,data);assert(s.count==84&&s.received==total);
    assert(live==original&&live[0].vData[0]==99&&owner.generation==1);
    wrong=m;wrong.token.lo++;
    assert(f2_verify(&s,&wrong,&owner,77)==F2_BUSY);
    assert(f2_verify(&s,&m,&owner,78)==F2_IDENTITY);
    assert(f2_verify(&s,&m,&owner,77)==F2_OK);
    s.candidate[1].vData[0]^=1;
    assert(f2_commit(&s,&m,&owner,77,1000000,&live)==F2_INTEGRITY);
    s.candidate[1].vData[0]^=1;
    owner.mode=FO_MODE_OWNED;
    assert(f2_commit(&s,&m,&owner,77,1000000,&live)==F2_FENCED);
    owner.mode=FO_MODE_ACTIVE;
    assert(f2_commit(&s,&m,&owner,77,4096,&live)==F2_INVALID);
    assert(f2_commit(&s,&m,&owner,77,1000000,&live)==F2_OK);
    assert(live!=original&&owner.generation==2&&s.candidate==NULL);
    for(unsigned i=0;i<84;i++)assert(live[i].address==4096u+i*F2_CHUNK&&memcmp(live[i].vData,data+i*F2_CHUNK,live[i].size)==0);
    assert(f2_commit(&s,&m,&owner,77,1000000,&live)==F2_STALE);
    m=manifest(&owner,data,5);
    assert(f2_begin(&s,&m,&owner,77,1000000)==F2_OK);upload(&s,m,&owner,data);
    owner.generation++;
    assert(f2_verify(&s,&m,&owner,77)==F2_STALE);
    assert(f2_abort(&s,&m,&owner)==F2_OK&&s.candidate==NULL&&owner.generation==3);
    uint8_t wire[F2_HEADER+5]={0};fo_put32(wire,F2_STAGE);fo_put32(wire+4,5);
    fo_put64(wire+8,1);fo_put64(wire+16,2);fo_put64(wire+24,3);fo_put64(wire+32,3);
    fo_put64(wire+40,5);fo_put64(wire+48,6);fo_put64(wire+56,4096);fo_put32(wire+64,5);
    fo_put32(wire+68,~f2_crc_update(UINT32_MAX,data,5));memcpy(wire+F2_HEADER,data,5);
    F2Request req;assert(f2_parse(wire,sizeof(wire),&req)&&req.size==5);
    wire[76]=1;assert(!f2_parse(wire,sizeof(wire),&req));wire[76]=0;
    wire[72]=1;assert(!f2_parse(wire,sizeof(wire),&req));
    f2_free_table(live);free(data);
    puts("freeze map v2: full ACNH field, isolated staging, atomic swap, integrity, identity, generation, abort passed");
}
