#include <switch.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <poll.h>
#include <unistd.h>
#include <errno.h>
#include <string.h>
#include <stdlib.h>
#include "runtime.h"
#include "util.h"
#include "sbp2_session.h"
#include "memory_plan.h"
#include "performance_metrics.h"

/* Largest supported request: 8+40*(8+65*8)=21128. Bound request RAM
 * independently of the negotiated response cap; no raw request heap growth. */
#define REQUEST_CAP (8u+SBP2_MAX_BATCH*(8u+SBP2_MAX_JUMPS*8u))
#define IO_CHUNK (16u*1024u)
static uint8_t request_body[REQUEST_CAP];
static uint32_t epoch_counter;
extern bool sbp2_device_read(void*,const Sbp2ReadPlan*,uint8_t*,size_t);

typedef struct { bool usb; int fd; } Channel;
static bool exact(Channel c,void* data,size_t size,bool write)
{
    uint8_t* p=data;
    uint64_t started=armGetSystemTick();
    while(size) {
        if(armTicksToNs(armGetSystemTick()-started)>5000000000ULL) return false;
        size_t n=size>IO_CHUNK?IO_CHUNK:size;
        if(c.usb) {
            size_t got=write?usbCommsWrite(p,n):usbCommsRead(p,n);
            if(!got || got>n) return false;
            p+=got;size-=got;
        } else {
            ssize_t got=write?send(c.fd,p,n,0):recv(c.fd,p,n,0);
            if(got<0 && errno==EINTR) continue;
            if(got<=0 || (size_t)got>n)return false;
            p+=got;size-=(size_t)got;
        }
    }
    return armTicksToNs(armGetSystemTick()-started)<=5000000000ULL;
}
static bool serve(Channel c)
{
    if(epoch_counter==UINT32_MAX)return false;
    Sbp2Session session;
    if(!sbp2_session_init(&session,++epoch_counter,SBP2_READ_CAPS|SBP2_META_CAPS,SBP2_MAX_PAYLOAD))return false;
    while(!atomic_load(&runtimeStopping)) {
        uint8_t header[SBP2_HEADER_SIZE];
        if(!c.usb) {
            struct pollfd p={.fd=c.fd,.events=POLLIN};
            int ready=poll(&p,1,-1);
            if(ready<0 && errno==EINTR)continue;
            if(ready<=0 || !(p.revents&POLLIN))break;
            if(!exact(c,header,sizeof(header),false))break;
        } else {
            /* Idle zero read is not a partial header. Once any bytes arrive,
             * incomplete header/body is fatal until sysmodule restart. */
            size_t n=usbCommsRead(header,sizeof(header));
            if(n==0){runtime_sleep(1000000);continue;}
            if(n>sizeof(header) || !exact(c,header+n,sizeof(header)-n,false))break;
        }
        Sbp2Header req,res;
        if(!sbp2_decode(header,sizeof(header),&req) || req.flags || req.payload_length>sizeof(request_body))break;
        if(!exact(c,request_body,req.payload_length,false))break;
        size_t capacity=16;
        if(req.command==SBP2_CMD_GET_DEVICE_IDENTITY)capacity=SBP2_IDENTITY_SIZE;
        if(req.command==SBP2_CMD_GET_PERFORMANCE_METRICS)capacity=SBP2_METRICS_SIZE;
        Sbp2ReadPlan plan;
        if(session.active && req.session_epoch==session.epoch &&
           sbp2_read_plan(req.command,request_body,req.payload_length,session.max_payload,&plan))
            capacity=plan.bytes>16?plan.bytes:16;
        uint8_t fallback[16];
        uint8_t* out=memory_buffer_acquire(capacity);
        bool leased=out!=NULL;
        if(!leased){out=fallback;capacity=sizeof(fallback);}
        uint64_t start=perf_now();
        bool ok=sbp2_dispatch(&session,&req,request_body,req.payload_length,&res,out,capacity,sbp2_device_read,NULL);
        if(req.command!=SBP2_CMD_GET_PERFORMANCE_METRICS)perf_record(PERF_DISPATCH,start,!ok || res.status!=0);
        if(ok) {
            start=perf_now();
            ok=sbp2_encode(&res,header,sizeof(header)) && exact(c,header,sizeof(header),true)
                && exact(c,out,res.payload_length,true);
            perf_record(PERF_SINK,start,!ok);
        }
        if(leased)memory_buffer_release(out,capacity);
        if(!ok || session.closed)break;
    }
    sbp2_session_close(&session);return false;
}
void sbp2MainLoop(bool usb_mode)
{
    flashLed();
    if(usb_mode) {
        serve((Channel){true,-1});
        /* USB has no reliable transport-generation event in usbComms. No
         * scanning for a new Hello in an ambiguous stream. Reboot sysmodule. */
        while(!atomic_load(&runtimeStopping))runtime_sleep(1000000000ULL);
        return;
    }
    int listener=setupServerSocket();
    while(!atomic_load(&runtimeStopping)) {
        int fd=accept(listener,NULL,NULL);
        if(fd<0){runtime_sleep(1000000);continue;}
        struct timeval timeout={.tv_sec=5,.tv_usec=0};
        if(setsockopt(fd,SOL_SOCKET,SO_RCVTIMEO,&timeout,sizeof(timeout))==0 &&
           setsockopt(fd,SOL_SOCKET,SO_SNDTIMEO,&timeout,sizeof(timeout))==0)
            serve((Channel){false,fd});
        close(fd);
    }
    close(listener);
}
