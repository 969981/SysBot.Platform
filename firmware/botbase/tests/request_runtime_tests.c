#include "request_runtime.h"
#include <assert.h>
#include <string.h>
#include <stdio.h>
static unsigned calls;
static bool backend(void* ctx,const Sbp2ReadPlan* plan,uint8_t* out,size_t n)
{
    (void)ctx;assert(n==plan->bytes);calls++;memset(out,0x5a,n);return true;
}
static void hello(DeviceSession* d,uint32_t id)
{
    RequestContext r={0};
    Sbp2Header h={.request_id=id,.command=SBP2_CMD_HELLO,.payload_length=8};
    const uint8_t bytes[]={15,0,0,0,0,0,32,0};
    assert(request_begin(&r,d,&h));
    memcpy(r.payload,bytes,8);assert(request_received(&r,8));assert(request_execute(&r,backend,NULL));
    assert(r.response.header.payload_length==16 && r.response.header.session_epoch==d->protocol.epoch);
    request_release(&r);assert(!d->busy && r.state==REQUEST_RELEASED);request_release(&r);
}
int main(void)
{
    atomic_uint_least32_t counter=ATOMIC_VAR_INIT(0);
    uint32_t a=0,b=0;assert(device_epoch_next(&counter,&a)&&device_epoch_next(&counter,&b)&&a!=b);
    atomic_store(&counter,UINT32_MAX);assert(!device_epoch_next(&counter,&a));
    DeviceSession tcp,usb;
    assert(device_session_open(&tcp,DEVICE_TCP,1,SBP2_READ_CAPS,SBP2_MAX_PAYLOAD));
    assert(device_session_open(&usb,DEVICE_USB,2,SBP2_READ_CAPS,SBP2_MAX_PAYLOAD));
    hello(&tcp,1);hello(&usb,1);
    Sbp2Header h={.request_id=2,.command=SBP2_CMD_READ_MAIN,.payload_length=12,.session_epoch=1};
    RequestContext r={0},s={0},blocked={0};
    assert(request_begin(&r,&tcp,&h));assert(!request_begin(&blocked,&tcp,&h));
    h.session_epoch=2;assert(request_begin(&s,&usb,&h));assert(r.payload!=s.payload);assert(r.payload==r.inline_payload && s.payload==s.inline_payload);
    const uint8_t body[]={0,1,0,0,0,0,0,0,32,0,0,0};
    memcpy(r.payload,body,12);memcpy(s.payload,body,12);
    assert(!request_received(&r,11));assert(request_received(&r,12));assert(request_received(&s,12));
    assert(request_execute(&r,backend,NULL)&&request_execute(&s,backend,NULL));
    assert(r.response.bytes!=s.response.bytes && r.response.leased && s.response.leased);
    assert(r.response.header.session_epoch==1 && s.response.header.session_epoch==2 && calls==2);
    assert(!request_execute(&r,backend,NULL));
    request_release(&r);assert(s.response.bytes[0]==0x5a && usb.busy);
    request_release(&s);assert(!tcp.busy&&!usb.busy);
    RequestContext partial={0};h.request_id=3;assert(request_begin(&partial,&usb,&h));
    request_release(&partial);assert(usb.protocol.closed && !usb.busy && !tcp.protocol.closed);
    RequestContext invalid={0};h.payload_length=SBP2_REQUEST_CAP+1;h.session_epoch=1;
    assert(!request_begin(&invalid,&tcp,&h));
    puts("Request runtime ownership, response lease isolation, epoch exhaustion and partial cancellation passed");
    return 0;
}
