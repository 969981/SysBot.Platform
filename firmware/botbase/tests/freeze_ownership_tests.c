#include <assert.h>
#include <stdio.h>
#include <string.h>
#include "../sys-botbase/source/freeze_ownership.h"
int main(void){
    FreezeOwnership s;FreezeNonce boot={1,2},owner={4,5},other={6,7};
    assert(fo_init(&s,boot,3,FO_MODE_ACTIVE));
    uint8_t request[56]={1};fo_put64(request+8,1);fo_put64(request+16,2);fo_put64(request+24,3);
    fo_put64(request+32,1);fo_put64(request+40,4);fo_put64(request+48,5);
    FreezeRequest r;assert(fo_parse(request,sizeof(request),&r));
    assert(!fo_parse(request,55,&r));request[4]=1;assert(!fo_parse(request,56,&r));request[4]=0;assert(fo_parse(request,56,&r));
    FreezeAck a=fo_execute(&s,&r);assert(a.result==FO_APPLIED&&a.evidence==FO_OWNED&&a.generation==2);
    uint8_t ack[56],expected[56]={1,0,0,0,3};fo_put64(expected+8,1);fo_put64(expected+16,2);fo_put64(expected+24,3);fo_put64(expected+32,2);fo_put64(expected+40,4);fo_put64(expected+48,5);
    fo_encode_ack(&a,ack);assert(!memcmp(ack,expected,56));
    /* Lost acquire ACK: old generation cannot be replayed, owner can observe across connections. */
    assert(!fo_legacy_allowed(&s));assert(fo_execute(&s,&r).result==FO_STALE);
    r.op=FO_OBSERVE;r.generation=0;a=fo_execute(&s,&r);assert(a.result==FO_OBSERVED&&a.evidence==FO_OWNED&&a.generation==2);
    r.token=other;a=fo_execute(&s,&r);assert(a.evidence==FO_OTHER);
    r.op=FO_RELEASE;r.generation=2;a=fo_execute(&s,&r);assert(a.result==FO_CONFLICT&&s.generation==2);
    r.token=owner;r.boot=(FreezeNonce){9,9};a=fo_execute(&s,&r);assert(a.result==FO_IDENTITY_MISMATCH&&a.evidence==FO_UNKNOWN);
    r.boot=boot;r.process=99;assert(fo_execute(&s,&r).result==FO_IDENTITY_MISMATCH);r.process=3;
    a=fo_execute(&s,&r);assert(a.result==FO_APPLIED&&a.evidence==FO_ACTIVE&&a.generation==3);
    /* Lost release ACK: no repeat mutation, query confirms active. */
    assert(fo_execute(&s,&r).result==FO_STALE);r.op=FO_OBSERVE;r.generation=0;assert(fo_execute(&s,&r).evidence==FO_ACTIVE);
    assert(fo_legacy_allowed(&s));
    assert(fo_init(&s,boot,3,FO_MODE_EXTERNAL_PAUSE));r.op=FO_ACQUIRE;r.generation=1;assert(fo_execute(&s,&r).result==FO_CONFLICT);
    assert(fo_init(&s,boot,3,FO_MODE_IDLE));assert(fo_execute(&s,&r).result==FO_INELIGIBLE);
    assert(fo_init(&s,boot,3,FO_MODE_ACTIVE));assert(fo_execute(&s,&r).result==FO_APPLIED);
    fo_quarantine(&s);r.op=FO_RELEASE;r.generation=2;assert(fo_execute(&s,&r).result==FO_FAULT&&!fo_legacy_allowed(&s));
    assert(fo_init(&s,boot,3,FO_MODE_ACTIVE));s.generation=UINT64_MAX;r.op=FO_ACQUIRE;r.generation=UINT64_MAX;
    assert(fo_execute(&s,&r).result==FO_FAULT&&s.mode==FO_MODE_QUARANTINE);
    puts("freeze ownership: wire, lost ACK, stale generation, foreign token, identity, idle and quarantine passed");
    return 0;
}
