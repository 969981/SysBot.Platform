/* Host bridge: production Worker, ProcessSession, request scheduler and
 * SBP2 session/backend. The transport edge and libnx services are simulated.
 * One client at a time; no actual Switch memory, entropy or device connection. */
#define _POSIX_C_SOURCE 200809L
#include "runtime.h"
#include "freeze.h"
#include "freeze_worker_ownership.h"
#include "freeze_wire_admission.h"
#include "freeze_identity.h"
#include "request_runtime.h"
#include "request_scheduler.h"
#include "memory_plan.h"
#include "performance_metrics.h"
#include <assert.h>
#include <pthread.h>
#include <stdio.h>
#include <string.h>
#include <time.h>

#define MAP_BYTES 344064u
#define MAP_OFFSET 16u
FreezeThreadState freeze_thr_state=Idle;
Mutex freezeMutex;
atomic_bool runtimeStopping=false;
u64 freezeRate=3;
bool debugResultCodes=false;
static pthread_mutex_t worker_lock=PTHREAD_MUTEX_INITIALIZER;
static pthread_t worker;
static DeviceSession device;
static RequestScheduler scheduler;
static bool started,opened,corrupt;
static uint32_t epoch,drop_command,drop_op;
static uint64_t writes,reads,attaches,detaches,commits,acquires,releases,dropped,backend_calls;
static uint8_t image[MAP_BYTES+32u];
static uint64_t pid=1,title=7;

void mutexLock(Mutex* m){assert(m==&freezeMutex);assert(!pthread_mutex_lock(&worker_lock));assert(!*m);*m=1;}
void mutexUnlock(Mutex* m){assert(m==&freezeMutex&&*m);*m=0;assert(!pthread_mutex_unlock(&worker_lock));}
uint64_t armGetSystemTick(void){return perf_now();}
uint64_t armTicksToNs(uint64_t ticks){return ticks;}
/* Compress all sleeps (including grace) to 1ms for functional tests only. */
void runtime_sleep(u64 ns){(void)ns;struct timespec t={0,1000000};nanosleep(&t,NULL);}
Result pmdmntGetApplicationProcessId(u64* out){*out=pid;return pid?0:1;}
u64 getTitleId(u64 p){return p==pid?title:0;}
bool readProcessCurrent(u64 p){return p==pid&&pid!=0;}
bool freeze_identity_generate(FreezeNonce* b,uint64_t* p){*b=(FreezeNonce){11,22};*p=99;return true;}
Result svcDebugActiveProcess(Handle* h,u64 p){assert(freezeMutex&&p==pid&&pid);*h=(Handle)p;attaches++;return 0;}
Result svcCloseHandle(Handle h){assert(freezeMutex&&h);detaches++;return 0;}
Result svcGetInfo(u64* out,u32 type,Handle h,u64 id){assert(freezeMutex&&type==InfoType_HeapRegionSize&&h==pid&&!id);*out=sizeof(image);return 0;}
u64 getHeapBase(Handle h){assert(freezeMutex&&h==pid);return 0x1000;}
Result svcReadDebugProcessMemory(void* p,Handle h,u64 a,u64 n){
    assert(freezeMutex&&h==pid&&a>=0x1000&&a-0x1000<=sizeof(image)&&n&&n<=sizeof(image)-(a-0x1000));
    reads++;memcpy(p,image+(a-0x1000),n);if(corrupt)((uint8_t*)p)[0]^=1;return 0;
}
Result svcWriteDebugProcessMemory(Handle h,const void* p,u64 a,u64 n){
    assert(freezeMutex&&h==pid&&a>=0x1000+MAP_OFFSET&&a-0x1000-MAP_OFFSET<=MAP_BYTES&&n&&n<=MAP_BYTES-(a-0x1000-MAP_OFFSET));
    writes++;memcpy(image+(a-0x1000),p,n);return 0;
}
static void* run_worker(void* arg){freeze_worker(arg);return NULL;}
static bool backend(void* ignored,const Sbp2ReadPlan* p,uint8_t* out,size_t n){
    (void)ignored;
    if(!freeze_wire_size(p->command))return false;
    mutexLock(&freezeMutex);
    backend_calls++;
    bool ok=freeze_worker_wire_dispatch(p->command,p->payload,p->payload_length,out,n);
    if(ok&&p->command==SBP2_CMD_FREEZE_MAP_V2&&fo_get32(p->payload)==F2_COMMIT&&fo_get32(out)==F2_OK)commits++;
    if(ok&&p->command==SBP2_CMD_FREEZE_OWNERSHIP&&fo_get32(out)==FO_APPLIED){
        if(fo_get32(p->payload)==FO_ACQUIRE)acquires++;
        if(fo_get32(p->payload)==FO_RELEASE)releases++;
    }
    mutexUnlock(&freezeMutex);
    return ok;
}
int bridge_init(void){
    if(started)return 0;
    freeze_thr_state=Idle;atomic_store(&runtimeStopping,false);
    memset(image,0,sizeof(image));writes=reads=attaches=detaches=commits=acquires=releases=dropped=backend_calls=0;
    scheduler=(RequestScheduler){0};epoch=drop_command=drop_op=0;corrupt=false;opened=false;pid=1;title=7;
    initFreezes();assert(freezes);freeze_worker_reset();
    assert(!pthread_create(&worker,NULL,run_worker,NULL));started=true;return 1;
}
int bridge_open(int channel){
    if(!started||opened||(channel!=DEVICE_TCP&&channel!=DEVICE_USB)||epoch==UINT32_MAX)return 0;
    opened=device_session_open(&device,(DeviceChannel)channel,++epoch,SBP2_FREEZE_CAPS|SBP2_CAP_WRITE_ACK|SBP2_CAP_DEVICE_IDENTITY,SBP2_MAX_PAYLOAD);
    return opened;
}
void bridge_close(void){if(opened){device_session_close(&device);opened=false;}}
void bridge_drop(uint32_t command,uint32_t op){mutexLock(&freezeMutex);drop_command=command;drop_op=op;mutexUnlock(&freezeMutex);}
void bridge_corrupt(void){mutexLock(&freezeMutex);corrupt=true;mutexUnlock(&freezeMutex);}
/* Returns complete reply length; zero is deliberate ACK loss; -1 fatal. */
int bridge_exchange(const uint8_t* packet,size_t n,uint8_t* reply,size_t capacity){
    if(!opened||!packet||!reply||capacity<128||n<SBP2_HEADER_SIZE)return -1;
    Sbp2Header h;
    if(!sbp2_decode(packet,SBP2_HEADER_SIZE,&h)||n!=SBP2_HEADER_SIZE+h.payload_length)return -1;
    RequestContext r={0};RequestTicket t={0};
    if(!request_begin(&r,&device,&h))return -1;
    if(r.length)memcpy(r.payload,packet+SBP2_HEADER_SIZE,r.length);
    assert(request_received(&r,r.length));
    assert(scheduler_submit(&scheduler,&t,request_response_capacity(&r))&&scheduler_take(&scheduler,&t));
    bool ok=request_execute(&r,backend,NULL);
    assert(scheduler_complete(&scheduler,&t));
    int result=-1;
    if(ok){
        size_t bytes=r.response.header.payload_length;
        assert(bytes<=capacity-SBP2_HEADER_SIZE&&sbp2_encode(&r.response.header,reply,SBP2_HEADER_SIZE));
        if(bytes)memcpy(reply+SBP2_HEADER_SIZE,r.response.bytes,bytes);
        result=(int)(SBP2_HEADER_SIZE+bytes);
        mutexLock(&freezeMutex);
        if(drop_command==h.command&&r.length>=4&&fo_get32(r.payload)==drop_op&&r.response.header.status==0){
            drop_command=0;dropped++;result=0;
        }
        mutexUnlock(&freezeMutex);
    }
    bool closed=device.protocol.closed;
    request_release(&r);assert(scheduler_release(&scheduler,&t)&&!scheduler.reserved&&!scheduler.outstanding);
    MemoryRuntimeStats m=memory_runtime_stats();assert(!m.live_response&&!m.live_heap_request);
    if(result<=0||closed)bridge_close();
    return result;
}
uint64_t bridge_stat(int field){
    mutexLock(&freezeMutex);
    uint64_t v;
    switch(field){
        case 0:v=writes;break;case 1:v=reads;break;case 2:v=attaches;break;case 3:v=detaches;break;
        case 4:v=commits;break;case 5:v=acquires;break;case 6:v=releases;break;case 7:v=dropped;break;
        case 8:v=backend_calls;break;case 9:v=freeze_thr_state;break;case 10:v=getFreezeCount(false);break;
        case 11:v=1;for(size_t i=0;i<sizeof(image);i++){uint8_t expected=i>=MAP_OFFSET&&i<MAP_OFFSET+MAP_BYTES?(uint8_t)((i-MAP_OFFSET)*13u+7u):0;if(image[i]!=expected){v=0;break;}}break;
        default:assert(!"bad stat");v=0;
    }
    mutexUnlock(&freezeMutex);return v;
}
void bridge_finish(void){
    assert(started);bridge_close();atomic_store(&runtimeStopping,true);assert(!pthread_join(worker,NULL));
    assert(attaches==detaches&&!scheduler.outstanding&&!memory_runtime_stats().live_response&&!memory_runtime_stats().live_heap_request);
    freeze_worker_reset();freeFreezes();started=false;
}
