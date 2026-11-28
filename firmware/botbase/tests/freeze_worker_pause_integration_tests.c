/* Actual worker_freeze.c + ProcessSession + domain_freeze + response core.
 * Deterministic scheduler: fake libnx and runtime_sleep boundary, no console.
 * Commands run under the same borrowed mutex after a worker iteration. */
#include "runtime.h"
#include "freeze.h"
#include "freeze_worker_ownership.h"
#include "process_session.h"
#include "response.h"
#include "performance_metrics.h"
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

FreezeThreadState freeze_thr_state=Idle;
Mutex freezeMutex;
atomic_bool runtimeStopping=false;
u64 freezeRate=3;
bool debugResultCodes=false;
static u64 pid=1,title=7;
static unsigned phase,writes,attaches,detaches,commands,sink_calls;
static bool fail_write,ownership_case;
static FreezeNonce boot={11,22},owner={33,44},other={55,66};
static uint64_t held_generation;
static u8 image[2];
uint64_t armGetSystemTick(void){return perf_now();}
uint64_t armTicksToNs(uint64_t tick){return tick;}
void mutexLock(Mutex* m){assert(!*m);*m=1;}
void mutexUnlock(Mutex* m){assert(*m);*m=0;}
Result pmdmntGetApplicationProcessId(u64* out){*out=pid;return pid?0:1;}
u64 getTitleId(u64 p){return p==pid?title:0;}
bool readProcessCurrent(u64 p){return p==pid&&pid!=0;}
Result svcDebugActiveProcess(Handle* h,u64 p){assert(freezeMutex&&p==pid&&pid);*h=(Handle)p;attaches++;return 0;}
Result svcCloseHandle(Handle h){assert(freezeMutex&&h);detaches++;return 0;}
Result svcReadDebugProcessMemory(void* p,Handle h,u64 a,u64 n){(void)p;(void)h;(void)a;(void)n;assert(!"unexpected read");return 1;}
u64 getHeapBase(Handle h){assert(freezeMutex&&h==pid);return 0x1000;}
Result svcWriteDebugProcessMemory(Handle h,const void* p,u64 a,u64 n)
{
    assert(freezeMutex&&h==pid&&a>=0x1000&&a-0x1000<=sizeof(image)&&n<=sizeof(image)-(a-0x1000));
    writes++;memcpy(image+(a-0x1000),p,fail_write?1:n);return fail_write?1:0;
}
MetaData getMetaData(void){assert(freezeMutex);return (MetaData){.main_nso_base=0x2000,.heap_base=0x1000,.titleID=title};}
u64 parseStringToInt(char* a){return strtoull(a,NULL,0);}
u8* parseStringToByteBuffer(char* a,u64* size){*size=1;u8* p=malloc(1);assert(p);*p=(u8)strtoul(a,NULL,0);return p;}
int command_freeze(int,char**);
int command_freezeClear(int,char**);
int command_freezePause(int,char**);
int command_freezeUnpause(int,char**);
static bool sink(void* c,const void* p,size_t n){(void)c;(void)p;(void)n;sink_calls++;return true;}
static void invoke(int (*fn)(int,char**),int argc,char** argv)
{
    assert(freezeMutex);
    response_bind((ResponseSink){.write=sink});
    fn(argc,argv);freeze_worker_after_dispatch();
    assert(!response_emitted()&&response_unbind()&&sink_calls==0);commands++;
}
static void pause_cmd(void){char* a[]={"freezePause"};invoke(command_freezePause,1,a);}
static void resume_cmd(void){char* a[]={"freezeUnpause"};invoke(command_freezeUnpause,1,a);}
static void clear_cmd(void){char* a[]={"freezeClear"};invoke(command_freezeClear,1,a);}
static void refill(void)
{
    char* a[]={"freeze","0","0xA1"},*b[]={"freeze","1","0xB2"};
    invoke(command_freeze,3,a);invoke(command_freeze,3,b);assert(getFreezeCount(false)==2);
}
static FreezeAck request(FreezeOperation op,uint64_t generation,FreezeNonce token)
{
    FreezeRequest q={op,boot,99,generation,token};FreezeAck ack;
    assert(freeze_worker_ownership_execute(&q,&ack));return ack;
}
static void ownership_step(u64 ns)
{
    assert(freezeMutex);
    FreezeAck a;
    switch(phase++){
    case 0:
        assert(ns==30000000000ULL&&writes==0&&freeze_thr_state==Active);
        break;
    case 1:
        assert(writes==2&&freeze_thr_state==Active);
        a=request(FO_OBSERVE,0,owner);assert(a.evidence==FO_ACTIVE);
        a=request(FO_ACQUIRE,a.generation,owner);assert(a.result==FO_APPLIED&&a.evidence==FO_OWNED);
        held_generation=a.generation;
        assert(freeze_thr_state==Pause);
        break;
    case 2:
        assert(writes==2&&freeze_thr_state==Pause);
        assert(request(FO_ACQUIRE,held_generation-1,owner).result==FO_STALE);
        assert(request(FO_OBSERVE,0,owner).evidence==FO_OWNED);
        assert(request(FO_RELEASE,held_generation,other).result==FO_CONFLICT);
        resume_cmd();clear_cmd();pause_cmd();refill();
        freeze_worker_pause_configure(true);freeze_worker_configure(true);
        assert(getFreezeCount(false)==2&&freeze_thr_state==Pause);
        assert(request(FO_OBSERVE,0,owner).generation==held_generation);
        break;
    case 3:
        assert(writes==2&&freeze_thr_state==Pause);
        a=request(FO_RELEASE,held_generation,owner);assert(a.result==FO_APPLIED&&a.evidence==FO_ACTIVE);
        assert(request(FO_RELEASE,held_generation,owner).result==FO_STALE);
        assert(request(FO_OBSERVE,0,owner).evidence==FO_ACTIVE);
        break;
    case 4:
        assert(writes==4&&freeze_thr_state==Active);
        a=request(FO_OBSERVE,0,owner);a=request(FO_ACQUIRE,a.generation,owner);
        assert(a.result==FO_APPLIED&&a.evidence==FO_OWNED);held_generation=a.generation;
        pid=0;break;
    case 5:
        assert(writes==4&&freeze_thr_state==Pause);
        pid=1;
        assert(request(FO_RELEASE,held_generation,owner).result==FO_FAULT);
        resume_cmd();clear_cmd();freeze_worker_pause_abandon_empty();
        assert(freeze_thr_state==Pause&&getFreezeCount(false)==2);
        assert(!freeze_worker_ownership_bind(boot,100,pid,title));
        atomic_store(&runtimeStopping,true);break;
    default:assert(!"unexpected ownership iteration");
    }
}
void runtime_sleep(u64 ns)
{
    assert(!freezeMutex&&attaches==detaches);
    mutexLock(&freezeMutex);
    if(ownership_case){ownership_step(ns);mutexUnlock(&freezeMutex);return;}
    switch(phase++){
    case 0:
        assert(ns==100000000&&writes==0&&freeze_thr_state==Pause);
        refill();clear_cmd();refill();freeze_worker_pause_configure(false);
        assert(freeze_thr_state==Pause);
        break;
    case 1:
        assert(writes==0&&attaches==0&&freeze_thr_state==Pause);
        pid=0; /* transient absence during loading */
        break;
    case 2:
        assert(writes==0&&freeze_thr_state==Pause);
        pid=1;pause_cmd();resume_cmd(); /* repeat pause cannot renew identity */
        assert(freeze_thr_state==Pause);
        pid=2;resume_cmd();assert(freeze_thr_state==Pause);
        freeze_worker_pause_abandon_empty();assert(freeze_thr_state==Pause);
        clear_cmd();assert(freeze_thr_state==Pause&&getFreezeCount(false)==0);
        freeze_worker_pause_abandon_empty();assert(freeze_thr_state==Idle);
        pause_cmd();refill();resume_cmd();assert(freeze_thr_state==Active);
        break;
    case 3:
        assert(ns==30000000000ULL&&writes==0&&freeze_thr_state==Active);
        break;
    case 4:
        assert(ns==3000000&&writes==2&&image[0]==0xA1&&image[1]==0xB2);
        freeze_worker_configure(true);fail_write=true;break;
    case 5:
        assert(writes==3&&freeze_thr_state==Pause&&!freeze_worker_can_resume());
        resume_cmd();assert(freeze_thr_state==Pause);
        pause_cmd();clear_cmd();assert(freeze_thr_state==Pause&&freeze_worker_can_resume());
        refill();fail_write=false;break;
    case 6:
        assert(writes==3&&freeze_thr_state==Pause);
        resume_cmd();assert(freeze_thr_state==Active);break;
    case 7:
        assert(writes==5&&image[0]==0xA1&&image[1]==0xB2);
        pause_cmd();title=8;resume_cmd();assert(freeze_thr_state==Pause);
        break;
    case 8:
        assert(writes==5&&freeze_thr_state==Pause);
        clear_cmd();freeze_worker_pause_abandon_empty();assert(freeze_thr_state==Idle);
        atomic_store(&runtimeStopping,true);break;
    default:assert(!"unexpected iteration");
    }
    mutexUnlock(&freezeMutex);
}
int main(void)
{
    initFreezes();assert(freezes);freeze_worker_reset();
    mutexLock(&freezeMutex);
    pause_cmd();assert(freeze_thr_state==Idle); /* original empty-map behavior */
    freeze_worker_pause_configure(true);pause_cmd();assert(freeze_thr_state==Pause);
    mutexUnlock(&freezeMutex);
    freeze_worker(NULL);
    assert(phase==9&&writes==5&&attaches==3&&detaches==3&&sink_calls==0);
    assert(getFreezeCount(false)==0&&freeze_thr_state==Idle);
    unsigned sticky_commands=commands;
    freeze_worker_reset();freeFreezes();
    initFreezes();assert(freezes);freeze_thr_state=Idle;atomic_store(&runtimeStopping,false);
    phase=writes=attaches=detaches=commands=0;pid=1;title=7;fail_write=false;ownership_case=true;
    mutexLock(&freezeMutex);
    assert(freeze_worker_ownership_bind(boot,99,pid,title));
    refill();
    mutexUnlock(&freezeMutex);
    freeze_worker(NULL);
    assert(phase==6&&writes==4&&attaches==2&&detaches==2&&sink_calls==0);
    assert(freeze_thr_state==Pause&&getFreezeCount(false)==2);
    freeze_worker_reset();freeFreezes();
    printf("{\"environment\":\"actual_freeze_worker_mock_libnx_deterministic_scheduler\",\"hardware_verified\":false,\"sticky_iterations\":9,\"sticky_write_attempts\":5,\"sticky_attach_detach_pairs\":3,\"sticky_no_ack_commands\":%u,\"ownership_iterations\":%u,\"ownership_write_attempts\":%u,\"ownership_attach_detach_pairs\":%u,\"ownership_no_ack_commands\":%u,\"sticky_pause_identity_and_fault_verified\":true,\"ownership_fence_verified\":true,\"live_wire_registered\":false}\n",sticky_commands,phase,writes,attaches,commands);
}
