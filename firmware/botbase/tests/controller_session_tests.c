#include "controller_session.h"
#include <assert.h>
#include <stdio.h>
static ControllerState actual;
static bool fail;
static unsigned calls;
static bool apply(void* ctx,const ControllerState* state){(void)ctx;calls++;if(fail)return false;actual=*state;return true;}
static bool wait_ms(void* ctx,uint32_t ms){(void)ctx;return ms==20;}
int main(void)
{
    ControllerSession c={0};ControllerState v={.buttons=1,.lx=123};ControllerOperation op;ControllerState parsed;
    uint8_t p[24]={1,0,0,0,1};
    assert(controller_parse(p,sizeof(p),&op,&parsed)&&op==HID_SET_STATE&&parsed.buttons==1);
    p[6]=1;assert(!controller_parse(p,sizeof(p),&op,&parsed));p[6]=0;
    assert(controller_execute(&c,1,0,HID_SET_STATE,&v,apply,NULL)==HID_NOT_OWNER&&calls==0);
    assert(controller_execute(&c,1,0,HID_ACQUIRE,&v,apply,NULL)==HID_APPLIED);
    assert(controller_execute(&c,2,1,HID_ACQUIRE,&v,apply,NULL)==HID_BUSY&&calls==1);
    assert(controller_execute(&c,1,2,HID_SET_STATE,&v,apply,NULL)==HID_APPLIED&&actual.buttons==1);
    controller_disconnect(&c,2,apply,NULL);assert(actual.buttons==1);
    controller_expire(&c,CONTROLLER_LEASE_NS+2,apply,NULL);assert(!c.owner&&!actual.buttons&&!actual.lx);
    assert(controller_execute(&c,1,CONTROLLER_LEASE_NS+3,HID_SET_STATE,&v,apply,NULL)==HID_NOT_OWNER);
    assert(controller_execute(&c,2,CONTROLLER_LEASE_NS+4,HID_ACQUIRE,&v,apply,NULL)==HID_APPLIED);
    fail=true;assert(controller_execute(&c,2,CONTROLLER_LEASE_NS+5,HID_SET_STATE,&v,apply,NULL)==HID_DEVICE_FAULT&&c.faulted&&!c.owner);
    fail=false;assert(controller_execute(&c,3,CONTROLLER_LEASE_NS+6,HID_ACQUIRE,&v,apply,NULL)==HID_DEVICE_FAULT);
    ControllerSession seq={0};ControllerStep steps[HID_SEQUENCE_MAX];uint32_t count;
    uint8_t sequence[52]={2,0,0,0,20,0,0,0,1};sequence[28]=20;
    assert(controller_sequence_parse(sequence,sizeof(sequence),steps,&count)&&count==2);
    sequence[4]=0;assert(!controller_sequence_parse(sequence,sizeof(sequence),steps,&count));sequence[4]=20;
    assert(controller_sequence_parse(sequence,sizeof(sequence),steps,&count));
    assert(controller_execute(&seq,4,0,HID_ACQUIRE,&v,apply,NULL)==HID_APPLIED);
    assert(controller_sequence(&seq,5,1,steps,count,apply,wait_ms,NULL)==HID_BUSY);
    assert(controller_sequence(&seq,4,1,steps,count,apply,wait_ms,NULL)==HID_APPLIED&&!seq.owner&&!actual.buttons);
    puts("Controller lease, ownership, expiry and fault quarantine passed");return 0;
}
