#include <switch.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <poll.h>
#include <unistd.h>
#include <errno.h>
#include <string.h>
#include <stdlib.h>
#include "runtime.h"
#include "transport.h"
#include "util.h"
#include "request_scheduler.h"
#include "freeze2_profile.h"
#include "sbp2_write.h"
#include "controller_session.h"
#include "sbp2_screen.h"
#include "freeze_dispatch.h"
#include <fcntl.h>
#include <arpa/inet.h>
#include <netinet/tcp.h>
#include "memory_plan.h"
#include "performance_metrics.h"

/* Largest supported request: 8+40*(8+65*8)=21128. Bound request RAM
 * independently of the negotiated response cap; no raw request heap growth. */
#define USB_IO_CHUNK (16u*1024u)
#define TCP_IO_CHUNK (64u*1024u)
static atomic_uint_least32_t epoch_counter;
static RequestScheduler scheduler;
static Mutex scheduler_mutex;
static CondVar scheduler_changed;
static bool dual_enabled,write_enabled,hid_enabled,freeze_enabled,freeze2_enabled,freeze2_screen_enabled,freeze2_rearm_enabled;
static Mutex controller_mutex;
static ControllerSession controller;
static uint64_t active_sessions,total_sessions,controller_start_tick;
static uint64_t controller_now_ns(void){return armTicksToNs(armGetSystemTick()-controller_start_tick);}
extern bool binary_controller_apply(void*,const ControllerState*);
extern void binary_controller_shutdown(void);
extern bool sbp2_device_read(void*,const Sbp2ReadPlan*,uint8_t*,size_t);

typedef struct { bool usb; int fd; } Channel;
extern bool sbp2_capture_jpeg(uint8_t*,size_t);
static bool sequence_wait(void* ignored,uint32_t ms)
{
    (void)ignored;runtime_sleep((uint64_t)ms*1000000u);return !atomic_load(&runtimeStopping);
}
static bool runtime_backend(void* context,const Sbp2ReadPlan* plan,uint8_t* out,size_t n)
{
    DeviceSession* device=context;
    if(plan->command==SBP2_CMD_GET_RUNTIME_METRICS){
        if(n!=SBP2_RUNTIME_METRICS_SIZE)return false;
        MemoryRuntimeStats m=memory_runtime_stats();
        mutexLock(&scheduler_mutex);
        uint64_t values[]={m.live_response,m.peak_response,m.live_heap_response,m.peak_heap_response,
            m.live_heap_request,m.peak_heap_request,m.allocation_failures,scheduler.count,scheduler.outstanding,
            scheduler.reserved,scheduler.peak_outstanding,scheduler.peak_reserved,scheduler.admitted,
            scheduler.completed,scheduler.cancelled,scheduler.running?1u:0u,active_sessions,total_sessions};
        mutexUnlock(&scheduler_mutex);
        for(size_t i=0;i<sizeof(values)/sizeof(values[0]);i++)
            for(unsigned j=0;j<8;j++)out[8*i+j]=(uint8_t)(values[i]>>(8*j));
        return true;
    }
    if(plan->command==SBP2_CMD_GET_FREEZE_METRICS){
        if(!freeze2_enabled)return false;
        mutexLock(&freezeMutex);bool ok=runtime_freeze_metrics_locked(out,n);mutexUnlock(&freezeMutex);return ok;
    }
    if(plan->command==SBP2_CMD_CAPTURE_SCREENSHOT)return sbp2_capture_jpeg(out,n);
    if(freeze_command_size(plan->command)){
        if(!freeze_enabled||!device||n!=freeze_command_size(plan->command)||
           (plan->command==SBP2_CMD_FREEZE_MAP_V2&&!freeze2_enabled))return false;
        mutexLock(&freezeMutex);
        bool ok=runtime_freeze_dispatch_locked(plan->command,plan->payload,plan->payload_length,out,n);
        mutexUnlock(&freezeMutex);return ok;
    }
    if(plan->command==SBP2_CMD_HID_SEQUENCE){
        ControllerStep steps[HID_SEQUENCE_MAX];uint32_t count;
        if(!hid_enabled||!device||n!=4||!controller_sequence_parse(plan->payload,plan->payload_length,steps,&count))return false;
        mutexLock(&controller_mutex);
        ControllerResult result=controller_sequence(&controller,device->protocol.epoch,controller_now_ns(),steps,count,binary_controller_apply,sequence_wait,NULL);
        mutexUnlock(&controller_mutex);
        sw_put32(out,(uint32_t)result);return true;
    }
    if(plan->command==SBP2_CMD_HID_CONTROL){
        ControllerOperation op;ControllerState value;
        if(!hid_enabled||!device||n!=4||!controller_parse(plan->payload,plan->payload_length,&op,&value))return false;
        mutexLock(&controller_mutex);
        ControllerResult result=controller_execute(&controller,device->protocol.epoch,controller_now_ns(),op,&value,binary_controller_apply,NULL);
        mutexUnlock(&controller_mutex);
        sw_put32(out,(uint32_t)result);return true;
    }
    return sbp2_device_read(NULL,plan,out,n);
}
static bool exact(Channel c,void* data,size_t size,bool write)
{
    uint8_t* p=data;
    uint64_t started=armGetSystemTick();
    while(size) {
        if(atomic_load(&runtimeStopping) || armTicksToNs(armGetSystemTick()-started)>5000000000ULL) return false;
        size_t cap=c.usb?USB_IO_CHUNK:TCP_IO_CHUNK;
        size_t n=size>cap?cap:size;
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
    uint32_t epoch;
    DeviceSession device;
    if(!device_epoch_next(&epoch_counter,&epoch) ||
       !device_session_open(&device,c.usb?DEVICE_USB:DEVICE_TCP,epoch,SBP2_READ_CAPS|SBP2_META_CAPS|(dual_enabled?SBP2_CAP_DUAL_TRANSPORT:0)|(write_enabled?SBP2_WRITE_CAPS:0)|SBP2_CAP_RUNTIME_METRICS|SBP2_CAP_SCREENSHOT|(freeze_enabled?SBP2_CAP_FREEZE_OWNERSHIP:0)|(freeze2_enabled?SBP2_CAP_FREEZE_MAP_V2:0)|(hid_enabled?(SBP2_CAP_HID_CONTROL|SBP2_CAP_HID_SEQUENCE):0),freeze2_enabled?(freeze2_screen_enabled?F2_SCREEN_RESPONSE_LIMIT:F2_RESPONSE_LIMIT):SBP2_MAX_PAYLOAD))return false;
    mutexLock(&scheduler_mutex);active_sessions++;total_sessions++;mutexUnlock(&scheduler_mutex);
    while(!atomic_load(&runtimeStopping)) {
        uint8_t header[SBP2_HEADER_SIZE];
        if(!c.usb) {
            struct pollfd p={.fd=c.fd,.events=POLLIN};
            int ready=poll(&p,1,30000); /* Reclaim idle client slots. */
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
        Sbp2Header header_value;
        RequestContext request={0};
        if(!sbp2_decode(header,sizeof(header),&header_value) ||
           !request_begin(&request,&device,&header_value))break;
        if(!exact(c,request.payload,request.length,false) || !request_received(&request,request.length)){
            request_release(&request);break;
        }
        RequestTicket ticket={0};
        mutexLock(&scheduler_mutex);
        bool admitted=scheduler_submit(&scheduler,&ticket,request_response_capacity(&request));
        bool taken=false;
        uint64_t queued=armGetSystemTick();
        while(admitted && !atomic_load(&runtimeStopping)){
            uint64_t elapsed=armTicksToNs(armGetSystemTick()-queued);
            if(elapsed>=5000000000ULL)break;
            taken=scheduler_take(&scheduler,&ticket);
            if(taken)break;
            uint64_t remaining=5000000000ULL-elapsed;
            /* Bounded periodic shutdown check, otherwise wake on ownership changes. */
            (void)condvarWaitTimeout(&scheduler_changed,&scheduler_mutex,remaining>250000000ULL?250000000ULL:remaining);
        }
        if(!taken && admitted){scheduler_release(&scheduler,&ticket);condvarWakeAll(&scheduler_changed);}
        mutexUnlock(&scheduler_mutex);
        if(!taken){request_release(&request);break;}
        uint64_t start=perf_now();
        bool ok=request_execute(&request,runtime_backend,&device);
        mutexLock(&scheduler_mutex);scheduler_complete(&scheduler,&ticket);condvarWakeAll(&scheduler_changed);mutexUnlock(&scheduler_mutex);
        ResponseContext* response=&request.response;
        if(header_value.command!=SBP2_CMD_GET_PERFORMANCE_METRICS)perf_record(PERF_DISPATCH,start,!ok || response->header.status!=0);
        if(ok) {
            start=perf_now();
            ok=sbp2_encode(&response->header,header,sizeof(header)) && exact(c,header,sizeof(header),true)
                && exact(c,response->bytes,response->header.payload_length,true);
            perf_record(PERF_SINK,start,!ok);
        }
        request_release(&request);
        mutexLock(&scheduler_mutex);scheduler_release(&scheduler,&ticket);condvarWakeAll(&scheduler_changed);mutexUnlock(&scheduler_mutex);
        if(!ok || device.protocol.closed)break;
    }
    if(hid_enabled){mutexLock(&controller_mutex);controller_disconnect(&controller,epoch,binary_controller_apply,NULL);mutexUnlock(&controller_mutex);}
    mutexLock(&scheduler_mutex);active_sessions--;mutexUnlock(&scheduler_mutex);
    device_session_close(&device);return false;
}
/* Two fixed TCP client workers share a nonblocking listener. Every accepted
 * socket belongs to one worker for its entire session. USB has its own worker.
 * No transport thread owns the execution mutex while receiving/sending. */
#define BINARY_THREAD_STACK 0x10000
static int binary_listener=-1;
static int open_listener(void)
{
    int fd=socket(AF_INET,SOCK_STREAM,0),yes=1;
    if(fd<0)return -1;
    struct sockaddr_in addr={.sin_family=AF_INET,.sin_port=htons(6000),.sin_addr.s_addr=INADDR_ANY};
    if(setsockopt(fd,SOL_SOCKET,SO_REUSEADDR,&yes,sizeof(yes)) ||
       fcntl(fd,F_SETFL,O_NONBLOCK)<0 || bind(fd,(struct sockaddr*)&addr,sizeof(addr)) || listen(fd,3)){
        close(fd);return -1;
    }
    return fd;
}
static void tcp_worker(void* ignored)
{
    (void)ignored;
    while(!atomic_load(&runtimeStopping)){
        struct pollfd p={.fd=binary_listener,.events=POLLIN};
        int ready=poll(&p,1,250);
        if(ready<0){runtime_sleep(1000000);continue;}
        if(ready==0 || !(p.revents&POLLIN))continue;
        int fd=accept(binary_listener,NULL,NULL);
        if(fd<0)continue;
        int yes=1;
        /* Optional latency tuning; framing and timeouts remain mandatory. */
        (void)setsockopt(fd,IPPROTO_TCP,TCP_NODELAY,&yes,sizeof(yes));
        struct timeval timeout={.tv_sec=5,.tv_usec=0};
        if(fcntl(fd,F_SETFL,0)>=0 && setsockopt(fd,SOL_SOCKET,SO_RCVTIMEO,&timeout,sizeof(timeout))==0 &&
           setsockopt(fd,SOL_SOCKET,SO_SNDTIMEO,&timeout,sizeof(timeout))==0)
            serve((Channel){false,fd});
        close(fd);
    }
}
static void usb_worker(void* ignored)
{
    (void)ignored;
    unsigned attempts=0;
    do{
        serve((Channel){true,-1});
        /* Never loop on the same byte stream. Fully release the previous
         * request, scheduler ticket and HID owner before endpoint teardown.
         * New serve allocates a fresh epoch and requires Hello. */
        if(!f2_rearm_next(&attempts,freeze2_rearm_enabled,atomic_load(&runtimeStopping)))break;
        if(!botbase_usb_rearm())break;
    }while(!atomic_load(&runtimeStopping));
}
void sbp2MainLoop(bool usb_mode,bool dual_mode,bool writes,bool hid,bool freeze,bool freeze2,bool freeze2_screen,bool freeze2_rearm)
{
    dual_enabled=dual_mode;write_enabled=writes;hid_enabled=hid;freeze_enabled=writes&&freeze;freeze2_enabled=freeze_enabled&&freeze2&&!dual_mode;
    freeze2_screen_enabled=freeze2_enabled&&freeze2_screen;freeze2_rearm_enabled=freeze2_enabled&&usb_mode&&freeze2_rearm;
    mutexInit(&controller_mutex);controller_start_tick=armGetSystemTick();
    mutexInit(&scheduler_mutex);condvarInit(&scheduler_changed);
    if(!usb_mode || dual_mode){
        binary_listener=open_listener();
        if(binary_listener<0)return;
    }
    Thread workers[3];
    bool created[3]={0},started[3]={0};
    size_t count=dual_mode?3:(usb_mode||freeze2_enabled)?1:2;
    bool ok=true;
    for(size_t i=0;i<count;i++){
        bool use_usb=usb_mode && (!dual_mode || i==2);
        Result rc=threadCreate(&workers[i],use_usb?usb_worker:tcp_worker,NULL,NULL,BINARY_THREAD_STACK,0x2C,-2);
        if(R_FAILED(rc)){ok=false;break;}
        created[i]=true;
    }
    if(ok)for(size_t i=0;i<count;i++){
        Result rc=threadStart(&workers[i]);
        if(R_FAILED(rc)){ok=false;break;}
        started[i]=true;
    }
    if(ok){
        flashLed();
        while(!atomic_load(&runtimeStopping)){
            if(hid_enabled){mutexLock(&controller_mutex);controller_expire(&controller,controller_now_ns(),binary_controller_apply,NULL);mutexUnlock(&controller_mutex);}
            runtime_sleep(100000000ULL);
        }
    }
    atomic_store(&runtimeStopping,true);
    if(hid_enabled){mutexLock(&controller_mutex);if(controller.owner)(void)controller_clear(&controller,binary_controller_apply,NULL);controller.faulted=true;mutexUnlock(&controller_mutex);}
    for(size_t i=0;i<count;i++){
        if(started[i])threadWaitForExit(&workers[i]);
        if(created[i])threadClose(&workers[i]);
    }
    if(hid_enabled)binary_controller_shutdown();
    if(binary_listener>=0){close(binary_listener);binary_listener=-1;}
}
