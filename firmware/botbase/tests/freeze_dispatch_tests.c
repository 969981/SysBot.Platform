#include "sbp2_session.h"
#include "freeze_dispatch.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>
static unsigned calls;static bool fail;
static bool backend(void* context,const Sbp2ReadPlan* p,uint8_t* out,size_t n){
    (void)context;assert(n==p->bytes);calls++;memset(out,0,n);return !fail;
}
static void hello(Sbp2Session* s,uint32_t supported,uint32_t limit){
    assert(sbp2_session_init(s,42,supported,SBP2_MAX_PAYLOAD));
    uint8_t q[8]={0},out[16];fo_put32(q,SBP2_CAP_FREEZE_OWNERSHIP|SBP2_CAP_WRITE_ACK|SBP2_CAP_DEVICE_IDENTITY|SBP2_CAP_FREEZE_MAP_V2);fo_put32(q+4,limit);
    Sbp2Header h={.request_id=1,.command=SBP2_CMD_HELLO,.payload_length=8},a;
    assert(sbp2_dispatch(s,&h,q,8,&a,out,16,backend,NULL)&&a.status==0);
}
int main(void){
    Sbp2Session s;uint32_t caps=SBP2_CAP_FREEZE_OWNERSHIP|SBP2_CAP_WRITE_ACK|SBP2_CAP_DEVICE_IDENTITY;
    hello(&s,caps,65536);assert(!(s.capabilities&SBP2_CAP_FREEZE_OWNERSHIP));
    hello(&s,SBP2_CAP_FREEZE_OWNERSHIP,SBP2_MAX_PAYLOAD);assert(!(s.capabilities&SBP2_CAP_FREEZE_OWNERSHIP));
    hello(&s,caps,SBP2_MAX_PAYLOAD);assert(s.capabilities&SBP2_CAP_FREEZE_OWNERSHIP);
    static uint8_t out[FREEZE_SNAPSHOT_SIZE];uint8_t q[56]={0};
    fo_put64(q+8,1);fo_put64(q+16,2);fo_put64(q+24,3);
    Sbp2Header h={.request_id=2,.command=SBP2_CMD_FREEZE_SNAPSHOT,.payload_length=48,.session_epoch=42},a;
    assert(sbp2_dispatch(&s,&h,q,48,&a,out,sizeof(out),backend,NULL)&&a.status==0&&a.payload_length==FREEZE_SNAPSHOT_SIZE&&calls==1);
    h.request_id++;q[0]=FM_CLEAR;fo_put64(q+32,1);
    assert(sbp2_dispatch(&s,&h,q,48,&a,out,sizeof(out),backend,NULL)&&a.status==SBP2_STATUS_INVALID_ARGUMENT&&calls==1);
    h.request_id++;h.command=SBP2_CMD_FREEZE_MAP;fail=true;
    assert(sbp2_dispatch(&s,&h,q,48,&a,out,sizeof(out),backend,NULL)&&a.status==SBP2_STATUS_OUTCOME_UNKNOWN&&s.closed&&calls==2);
    fail=false;hello(&s,caps,SBP2_MAX_PAYLOAD);
    assert(!(s.capabilities&SBP2_CAP_FREEZE_MAP_V2));
    h.request_id=2;h.command=SBP2_CMD_FREEZE_MAP_V2;h.payload_length=48;
    assert(sbp2_dispatch(&s,&h,q,48,&a,out,sizeof(out),backend,NULL)&&a.status==SBP2_STATUS_UNSUPPORTED_COMMAND&&calls==2);
    hello(&s,caps|SBP2_CAP_FREEZE_MAP_V2,262144);
    assert(s.capabilities&SBP2_CAP_FREEZE_MAP_V2);
    uint8_t v2[F2_HEADER]={0};fo_put32(v2,F2_STATUS);fo_put64(v2+8,1);fo_put64(v2+24,3);fo_put64(v2+32,1);fo_put64(v2+40,5);fo_put32(v2+64,5);
    h.request_id=2;h.command=SBP2_CMD_FREEZE_MAP_V2;h.payload_length=F2_HEADER;
    assert(sbp2_dispatch(&s,&h,v2,sizeof(v2),&a,out,sizeof(out),backend,NULL)&&a.status==0&&a.payload_length==F2_ACK_SIZE&&calls==3);
    h.request_id++;v2[76]=1;
    assert(sbp2_dispatch(&s,&h,v2,sizeof(v2),&a,out,sizeof(out),backend,NULL)&&a.status==SBP2_STATUS_INVALID_ARGUMENT&&calls==3);
    puts("freeze dispatcher: opt-in, dependencies, snapshot capacity, malformed request, uncertain mutation passed");return 0;
}
