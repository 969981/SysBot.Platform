#include "sbp2_write.h"
#include <assert.h>
#include <stdio.h>
static uint8_t identity[72],mem[16];
static unsigned calls,fail_at;
static bool live=true,bad_read;
static bool id(void* c,uint8_t* out,size_t n){(void)c;memcpy(out,identity,n);return live;}
static bool current(void* c){(void)c;return live;}
static bool apply(void* c,uint64_t a,const uint8_t* in,size_t n){(void)c;calls++;assert(a>=16&&a+n<=32);memcpy(mem+a-16,in,n);return calls!=fail_at;}
static bool readback(void* c,uint64_t a,void* out,size_t n){(void)c;memcpy(out,mem+a-16,n);if(bad_read)((uint8_t*)out)[0]^=1;return true;}
static bool backend(void* c,const Sbp2ReadPlan* p,uint8_t* out,size_t n){
    Sbp2WritePlan w;assert(sbp2_write_plan(p->command,p->payload,p->payload_length,SBP2_MAX_PAYLOAD,&w));return sbp2_write_execute(&w,out,n,c,id,current,apply,readback);
}
int main(void){
    uint8_t body[106]={0},out[16];
    identity[0]=1;identity[8]=2;identity[24]=3;identity[32]=4;memcpy(body,identity,72);
    body[72]=1;body[76]=2;body[80]=16;body[88]=1;body[92]=0xaa;body[93]=18;body[101]=1;body[105]=0xbb;
    Sbp2WritePlan p;
    assert(sbp2_write_plan(SBP2_CMD_WRITE_BATCH,body,sizeof(body),1024,&p));
    assert(!sbp2_write_plan(SBP2_CMD_WRITE_MEMORY,body,sizeof(body),1024,&p));
    body[93]=16;assert(!sbp2_write_plan(SBP2_CMD_WRITE_BATCH,body,sizeof(body),1024,&p));body[93]=18;
    assert(!sbp2_write_plan(SBP2_CMD_WRITE_BATCH,body,sizeof(body)-1,1024,&p));
    assert(sbp2_write_plan(SBP2_CMD_WRITE_BATCH,body,sizeof(body),1024,&p));
    identity[0]=9;assert(sbp2_write_execute(&p,out,16,NULL,id,current,apply,readback)&&out[0]==WRITE_IDENTITY_REJECTED&&calls==0);identity[0]=1;
    fail_at=2;assert(sbp2_write_execute(&p,out,16,NULL,id,current,apply,readback)&&out[0]==WRITE_STOPPED&&out[8]==WRITE_VERIFIED&&out[12]==WRITE_UNCERTAIN);
    calls=0;fail_at=0;bad_read=true;assert(sbp2_write_execute(&p,out,16,NULL,id,current,apply,readback)&&out[8]==WRITE_VERIFY_FAILED&&!out[12]&&calls==1);
    bad_read=false;calls=0;
    Sbp2Session s;assert(sbp2_session_init(&s,42,SBP2_META_CAPS|SBP2_WRITE_CAPS,1024));
    uint8_t hello[]={0x60,1,0,0,0,4,0,0};
    Sbp2Header h={.command=SBP2_CMD_HELLO,.request_id=1,.payload_length=8},r;
    assert(sbp2_dispatch(&s,&h,hello,8,&r,out,16,backend,NULL)&&out[0]==0x60);
    h=(Sbp2Header){.command=SBP2_CMD_WRITE_BATCH,.request_id=2,.session_epoch=42,.payload_length=sizeof(body)};
    assert(sbp2_dispatch(&s,&h,body,sizeof(body),&r,out,16,backend,NULL)&&r.status==0&&out[8]==WRITE_VERIFIED&&out[12]==WRITE_VERIFIED&&calls==2);
    assert(sbp2_dispatch(&s,&h,body,sizeof(body),&r,out,16,backend,NULL)&&r.status==SBP2_STATUS_INVALID_SESSION&&calls==2);
    puts("Write preflight, identity, partial ACK, readback and replay rejection passed");return 0;
}
