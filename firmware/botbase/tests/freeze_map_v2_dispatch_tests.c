#include "../sys-botbase/source/freeze_map_v2_dispatch.h"
#include <assert.h>
#include <stdlib.h>
#include <stdio.h>
#include <string.h>
static void call(F2Transaction* t,FreezeOwnership* o,FreezeBlock** live,F2Manifest m,F2Op op,const uint8_t* data,uint32_t size,
                 bool identity,F2Result result,F2State state){
    uint8_t p[F2_HEADER+F2_CHUNK]={0},a[F2_ACK_SIZE];
    fo_put32(p,op);fo_put32(p+4,size);fo_put64(p+8,m.boot.lo);fo_put64(p+16,m.boot.hi);fo_put64(p+24,m.process);
    fo_put64(p+32,m.generation);fo_put64(p+40,m.token.lo);fo_put64(p+48,m.token.hi);fo_put64(p+56,m.offset);
    fo_put32(p+64,m.total);fo_put32(p+68,m.crc);if(size)memcpy(p+F2_HEADER,data,size);
    assert(f2_dispatch(t,p,F2_HEADER+size,a,sizeof(a),o,77,1000000,live,identity));
    assert(fo_get32(a)==(uint32_t)result&&fo_get32(a+4)==(uint32_t)state);
    assert(!fo_get64(a+88));assert(fo_get64(a+40)==m.token.lo);
    if(result!=F2_OK)assert(!fo_get64(a+72)&&!fo_get64(a+80));
    if(state==F2_STATE_COMMITTED)assert(fo_get64(a+80)==m.generation+1&&fo_get32(a+72)==m.total);
}
int main(void){
    FreezeOwnership o;assert(fo_init(&o,(FreezeNonce){1,2},3,FO_MODE_IDLE));
    F2Transaction t={0};FreezeBlock* live=calloc(FREEZE_DIC_LENGTH,sizeof(*live));assert(live);
    uint8_t data[]={1,2,3,4,5};F2Manifest m={o.boot,{5,6},o.process,o.generation,4096,5,~f2_crc_update(UINT32_MAX,data,5)};
    assert(f2_v1_mutation_allowed(&t));
    call(&t,&o,&live,m,F2_STATUS,NULL,0,true,F2_BUSY,F2_STATE_UNKNOWN);
    call(&t,&o,&live,m,F2_BEGIN,NULL,0,true,F2_OK,F2_STATE_STAGING);assert(!f2_v1_mutation_allowed(&t));
    call(&t,&o,&live,m,F2_STAGE,data,5,true,F2_OK,F2_STATE_STAGING);
    call(&t,&o,&live,m,F2_VERIFY,NULL,0,true,F2_OK,F2_STATE_VERIFIED);
    call(&t,&o,&live,m,F2_STATUS,NULL,0,true,F2_OK,F2_STATE_VERIFIED);
    call(&t,&o,&live,m,F2_COMMIT,NULL,0,true,F2_OK,F2_STATE_COMMITTED);
    /* Simulate losing Commit ACK and querying the same durable manifest. */
    call(&t,&o,&live,m,F2_STATUS,NULL,0,true,F2_OK,F2_STATE_COMMITTED);assert(o.generation==2&&!f2_v1_mutation_allowed(&t));
    call(&t,&o,&live,m,F2_COMMIT,NULL,0,true,F2_STALE,F2_STATE_UNKNOWN);assert(o.generation==2);
    call(&t,&o,&live,m,F2_STATUS,NULL,0,false,F2_IDENTITY,F2_STATE_UNKNOWN);
    live[0].vData[0]^=1;call(&t,&o,&live,m,F2_STATUS,NULL,0,true,F2_INTEGRITY,F2_STATE_UNKNOWN);live[0].vData[0]^=1;
    o.generation++;call(&t,&o,&live,m,F2_STATUS,NULL,0,true,F2_STALE,F2_STATE_UNKNOWN);
    F2Manifest next=m;next.generation=o.generation;next.token.lo++;
    call(&t,&o,&live,next,F2_BEGIN,NULL,0,true,F2_OK,F2_STATE_STAGING);
    call(&t,&o,&live,next,F2_ABORT,NULL,0,true,F2_OK,F2_STATE_ABORTED);assert(!f2_v1_mutation_allowed(&t));
    f2_transaction_dispose(&t);f2_free_table(live);
    puts("freeze map v2 dispatcher: status, lost commit ACK, no replay, corrupt/stale receipt, V1 exclusion passed");
}
