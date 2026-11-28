#include <assert.h>
#include <stdio.h>
#include "../sys-botbase/source/freeze_runtime.h"
int main(void){
    FreezeRuntime r={0};FreezeNonce boot={1,2},token={3,4};FreezeMode desired;
    assert(fr_legacy_begin(&r)&&!fr_fenced(&r));
    assert(fr_enable(&r,boot,9,FO_MODE_ACTIVE));
    assert(!fr_enable(&r,boot,9,FO_MODE_ACTIVE));
    FreezeRequest q={FO_ACQUIRE,boot,9,1,token};
    assert(fr_legacy_begin(&r)); /* Map edit invalidates captured generation. */
    assert(fr_execute(&r,&q,true,FO_MODE_ACTIVE,&desired).result==FO_STALE);
    q.generation=2;
    assert(fr_execute(&r,&q,true,FO_MODE_ACTIVE,&desired).result==FO_APPLIED&&desired==FO_MODE_EXTERNAL_PAUSE);
    assert(!fr_legacy_begin(&r)&&fr_fenced(&r));
    q.op=FO_OBSERVE;q.generation=0;
    assert(fr_execute(&r,&q,true,FO_MODE_EXTERNAL_PAUSE,&desired).evidence==FO_OWNED);
    q.op=FO_RELEASE;q.generation=3;
    assert(fr_execute(&r,&q,true,FO_MODE_EXTERNAL_PAUSE,&desired).result==FO_APPLIED&&desired==FO_MODE_ACTIVE);
    assert(fr_legacy_begin(&r));fr_sync(&r,true,FO_MODE_IDLE);
    assert(r.ownership.mode==FO_MODE_IDLE&&r.ownership.generation==6);
    fr_sync(&r,true,FO_MODE_ACTIVE);assert(r.ownership.generation==7);
    q.op=FO_ACQUIRE;q.generation=7;
    assert(fr_execute(&r,&q,true,FO_MODE_ACTIVE,&desired).result==FO_APPLIED);
    fr_sync(&r,false,FO_MODE_EXTERNAL_PAUSE);
    assert(fr_fenced(&r)&&r.ownership.mode==FO_MODE_QUARANTINE);
    q.op=FO_RELEASE;q.generation=8;
    assert(fr_execute(&r,&q,true,FO_MODE_EXTERNAL_PAUSE,&desired).result==FO_FAULT&&desired==FO_MODE_EXTERNAL_PAUSE);
    assert(!fr_legacy_begin(&r));
    r=(FreezeRuntime){0};assert(fr_enable(&r,boot,9,FO_MODE_ACTIVE));
    q.op=FO_ACQUIRE;q.generation=1;assert(fr_execute(&r,&q,true,FO_MODE_ACTIVE,&desired).result==FO_APPLIED);
    fr_sync(&r,true,FO_MODE_ACTIVE);assert(r.ownership.mode==FO_MODE_QUARANTINE);
    puts("freeze runtime: legacy fencing, generation invalidation, worker mismatch and identity loss passed");
    return 0;
}
