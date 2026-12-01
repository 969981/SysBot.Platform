/* Host bridge: production Worker, ProcessSession, request scheduler and
 * SBP2 session/backend. The transport edge and libnx services are simulated.
 * One client at a time; no actual Switch memory, entropy or device connection. */
#define _POSIX_C_SOURCE 200809L
#include "runtime.h"
#include "freeze.h"
#include "freeze_worker_ownership.h"
#include "freeze_wire_admission.h"
#include "freeze_identity.h"
#include "controller_session.h"
#include "sbp2_screen.h"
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
static unsigned airport_case,scene_reads,screens,anchors,motions,hid_applies;
static unsigned dodo_case,online_reads,code_reads,orville_case;
static unsigned visitor_case,visitor_phase,visitor_reads;
static unsigned snapshot_case,snapshot_phase,field_reads,inventory_reads;
static unsigned fixture_changes;
static unsigned arrival_case,arrival_reads,nid_reads;
static void arrival_name(uint8_t* out,const char* name){
    size_t n=strlen(name);assert(n<=10);
    for(size_t i=0;i<n;i++)out[i*2]=(uint8_t)name[i];
}
static void visitor_name(uint8_t* out,unsigned slot,const char* name){
    size_t n=strlen(name);assert(slot<8&&n<=10);
    for(size_t i=0;i<n;i++)out[slot*28+i*2]=(uint8_t)name[i];
}
static ControllerSession controller;
static uint8_t jpeg_loading[SBP2_JPEG_CAP],jpeg_normal[SBP2_JPEG_CAP];
static size_t jpeg_loading_size,jpeg_normal_size;
static bool neutral=true,inside=false,loading=false;
static bool apply_controller(void* ctx,const ControllerState* state){
    (void)ctx;hid_applies++;
    neutral=!(state->buttons||state->lx||state->ly||state->rx||state->ry);return true;
}
static bool wait_controller(void* ctx,uint32_t ms){(void)ctx;(void)ms;return true;}
static bool airport_backend(const Sbp2ReadPlan* p,uint8_t* out,size_t n){
    if(!airport_case)return false;
    switch(p->command){
        case SBP2_CMD_GET_DEVICE_IDENTITY:
            assert(n==72);memset(out,0,n);fo_put64(out,pid);fo_put64(out+8,title);
            fo_put64(out+16,1);fo_put64(out+24,0x2000);fo_put64(out+32,0x1000);memset(out+40,0xAB,32);return true;
        case SBP2_CMD_READ_HEAP:{
            Sbp2Range q;if(!dodo_case||!sbp2_plan_range(p,0,&q)||q.length!=n)return false;
            /* Synthetic drop region offsets; never actual game reads. */
            if(snapshot_case>=4&&q.offset==MAP_OFFSET&&n==MAP_BYTES){
                field_reads++;memcpy(out,image+MAP_OFFSET,n);return true;
            }
            if(snapshot_case&&q.offset==UINT64_C(0x100000)&&n==MAP_BYTES){
                field_reads++;memset(out,0,n);
                if(snapshot_phase==1){out[8]=42;out[16]=3;}
                if(snapshot_case==2&&field_reads%2==0)out[0]=9;
                return true;
            }
            if(snapshot_case&&q.offset==UINT64_C(0x200000)&&n==368){
                inventory_reads++;memset(out,0,n);fo_put32(out+160,20);fo_put32(out+344,20);
                memset(out+164,0xff,20);memset(out+348,0xff,20);
                if(snapshot_case==3){out[164]=1;out[348]=1;}
                return true;
            }
            /* Pinned upstream offsets, synthetic bytes; no physical game read. */
            if(q.offset==UINT64_C(0x949A748)&&n==1){
                online_reads++;out[0]=dodo_case==4?0:(dodo_case==5&&online_reads==3?0:1);return true;
            }
            if(q.offset==UINT64_C(0xAC1B164)&&n==5){
                code_reads++;memcpy(out,dodo_case==3&&code_reads==2?"B2345":"A2345",5);return true;
            }
            return false;
        }
        case SBP2_CMD_READ_POINTER:{
            Sbp2Pointer q;assert(sbp2_plan_pointer(p,0,&q)&&q.count==2&&q.length==n);
            memset(out,0,n);
            if(visitor_case&&q.jumps[0]==512&&q.jumps[1]==0&&n==216){
                visitor_reads++;visitor_name(out,2,"Host");
                if(visitor_phase==2||visitor_phase==3)visitor_name(out,0,"Guest");
                if(visitor_case==2&&visitor_phase==4){visitor_name(out,0,"Guest");visitor_name(out,1,"Other");}
                if(visitor_case==3&&visitor_reads%2==0)visitor_name(out,0,"Other");
                return true;
            }
            if(arrival_case&&q.jumps[0]==768&&q.jumps[1]==-32&&n==52){
                arrival_reads++;
                bool fresh=visitor_phase>=2&&arrival_case!=2;
                fo_put32(out,fresh?12u:2u);arrival_name(out+4,fresh?"NewTown":"OldTown");
                fo_put32(out+28,fresh?13u:3u);arrival_name(out+32,fresh&&arrival_case==3?"Other":"Guest");
                return true;
            }
            if(arrival_case&&q.jumps[0]==1024&&q.jumps[1]==0&&n==8){
                nid_reads++;fo_put64(out,(visitor_phase>=2&&arrival_case!=2)?14u:4u);return true;
            }
            assert(q.jumps[0]==256);
            if(q.jumps[1]==32&&n==4){
                scene_reads++;
                if(visitor_case){fo_put32(out,(visitor_phase==1||visitor_phase==3)?0xBE200000u:0xC0066666u);return true;}
                if(motions){assert(freeze_thr_state==Pause);loading=!inside;
                    /* First post-motion scene is loading; later observations stable. */
                    if(inside)loading=false;
                }
                fo_put32(out,loading?0xC906u:0xC0066666u);
                return true;
            }
            if(q.jumps[1]==0&&n==64){
                anchors++;out[0]=orville_case?(orville_case==2?1:2):((inside&&airport_case!=2)?2:1);out[60]=3;return true;
            }
            return false;
        }
        case SBP2_CMD_CAPTURE_SCREENSHOT:{
            assert(n==SBP2_SCREEN_CAP);screens++;
            bool second=orville_case?motions>0:loading;
            const uint8_t* jpeg=second?jpeg_loading:jpeg_normal;
            size_t size=second?jpeg_loading_size:jpeg_normal_size;
            assert(sbp2_jpeg_valid(jpeg,size)&&size<=n-4);
            fo_put32(out,(uint32_t)size);memcpy(out+4,jpeg,size);
            if(loading){inside=true;loading=false;}
            return true;
        }
        case SBP2_CMD_HID_CONTROL:{
            ControllerOperation op;ControllerState state;
            assert(n==4&&controller_parse(p->payload,p->payload_length,&op,&state));
            fo_put32(out,controller_execute(&controller,device.protocol.epoch,perf_now(),op,&state,apply_controller,NULL));return true;
        }
        case SBP2_CMD_HID_SEQUENCE:{
            ControllerStep steps[HID_SEQUENCE_MAX];uint32_t count;
            assert(n==4&&controller_sequence_parse(p->payload,p->payload_length,steps,&count));
            assert(motions==0);
            if(orville_case){assert(freeze_thr_state==Idle&&count==1&&steps[0].state.buttons==1&&steps[0].ms==80);}
            else assert(freeze_thr_state==Pause);
            ControllerResult result=controller_sequence(&controller,device.protocol.epoch,perf_now(),steps,count,apply_controller,wait_controller,NULL);
            if(result==HID_APPLIED)motions++;
            fo_put32(out,result);return true;
        }
        default:return false;
    }
}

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
    mutexLock(&freezeMutex);
    if(!freeze_wire_size(p->command)){bool ok=airport_backend(p,out,n);mutexUnlock(&freezeMutex);return ok;}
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
    jpeg_loading_size=jpeg_normal_size=0;dodo_case=online_reads=code_reads=orville_case=0;
    visitor_case=visitor_phase=visitor_reads=0;
    snapshot_case=snapshot_phase=field_reads=inventory_reads=fixture_changes=0;
    arrival_case=arrival_reads=nid_reads=0;
    airport_case=scene_reads=screens=anchors=motions=hid_applies=0;controller=(ControllerSession){0};neutral=true;inside=loading=false;
    initFreezes();assert(freezes);freeze_worker_reset();
    assert(!pthread_create(&worker,NULL,run_worker,NULL));started=true;return 1;
}
void bridge_airport(unsigned scenario){
    mutexLock(&freezeMutex);assert(started&&!opened&&scenario>=1&&scenario<=3);
    airport_case=scenario;title=UINT64_C(0x01006F8002326000);mutexUnlock(&freezeMutex);
}
void bridge_arrival(unsigned scenario){
    mutexLock(&freezeMutex);assert(started&&!opened&&airport_case&&scenario>=1&&scenario<=3);arrival_case=scenario;mutexUnlock(&freezeMutex);
}
void bridge_snapshot(unsigned scenario){
    mutexLock(&freezeMutex);assert(started&&!opened&&airport_case&&scenario>=1&&scenario<=5);snapshot_case=scenario;mutexUnlock(&freezeMutex);
}
/* Simulated game action only: modifies host fixture, not via game or SDK.
 * Worker must restore these exact bytes through its normal native write path. */
void bridge_fixture_drop(void){
    mutexLock(&freezeMutex);
    assert(started&&snapshot_case>=4&&getFreezeCount(false)==84&&fixture_changes==0);
    assert(image[MAP_OFFSET+8]==0&&image[MAP_OFFSET+16]==0);
    image[MAP_OFFSET+8]=42;image[MAP_OFFSET+16]=3;fixture_changes++;
    mutexUnlock(&freezeMutex);
}
void bridge_snapshot_phase(unsigned phase){
    mutexLock(&freezeMutex);assert(started&&snapshot_case&&phase<=2);snapshot_phase=phase;mutexUnlock(&freezeMutex);
}
void bridge_visitor(unsigned scenario){
    mutexLock(&freezeMutex);assert(started&&!opened&&airport_case&&scenario>=1&&scenario<=3);visitor_case=scenario;mutexUnlock(&freezeMutex);
}
void bridge_visitor_phase(unsigned phase){
    mutexLock(&freezeMutex);assert(started&&visitor_case&&phase<=4);visitor_phase=phase;mutexUnlock(&freezeMutex);
}
void bridge_orville(unsigned scenario){mutexLock(&freezeMutex);assert(started&&!opened&&airport_case&&scenario>=1&&scenario<=6);orville_case=scenario;mutexUnlock(&freezeMutex);}
void bridge_dodo(unsigned scenario){mutexLock(&freezeMutex);assert(started&&!opened&&airport_case&&scenario>=1&&scenario<=5);dodo_case=scenario;mutexUnlock(&freezeMutex);}
void bridge_jpegs(const uint8_t* normal,size_t normal_n,const uint8_t* loading_bytes,size_t loading_n){
    mutexLock(&freezeMutex);
    assert(started&&!opened&&airport_case&&sbp2_jpeg_valid(normal,normal_n)&&sbp2_jpeg_valid(loading_bytes,loading_n));
    memcpy(jpeg_normal,normal,normal_n);jpeg_normal_size=normal_n;
    memcpy(jpeg_loading,loading_bytes,loading_n);jpeg_loading_size=loading_n;
    mutexUnlock(&freezeMutex);
}
int bridge_open(int channel){
    if(!started||opened||(channel!=DEVICE_TCP&&channel!=DEVICE_USB)||epoch==UINT32_MAX)return 0;
    opened=device_session_open(&device,(DeviceChannel)channel,++epoch,SBP2_FREEZE_CAPS|SBP2_CAP_WRITE_ACK|SBP2_CAP_DEVICE_IDENTITY|(airport_case?(SBP2_CAP_READ_MEMORY|SBP2_CAP_READ_POINTER|SBP2_CAP_HID_CONTROL|SBP2_CAP_HID_SEQUENCE|SBP2_CAP_SCREENSHOT):0),SBP2_MAX_PAYLOAD);
    return opened;
}
void bridge_close(void){if(opened){mutexLock(&freezeMutex);controller_disconnect(&controller,device.protocol.epoch,apply_controller,NULL);mutexUnlock(&freezeMutex);device_session_close(&device);opened=false;}}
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
        case 12:v=scene_reads;break;case 13:v=screens;break;case 14:v=anchors;break;case 15:v=motions;break;case 16:v=hid_applies;break;case 17:v=neutral&&!controller.owner;break;case 18:v=online_reads;break;case 19:v=code_reads;break;case 20:v=visitor_reads;break;case 21:v=field_reads;break;case 22:v=inventory_reads;break;case 23:v=arrival_reads;break;case 24:v=nid_reads;break;
        case 25:v=1;for(size_t i=0;i<MAP_BYTES;i++)if(image[MAP_OFFSET+i]!=0){v=0;break;}break;
        case 26:v=fixture_changes;break;
        default:assert(!"bad stat");v=0;
    }
    mutexUnlock(&freezeMutex);return v;
}
void bridge_finish(void){
    assert(started);bridge_close();atomic_store(&runtimeStopping,true);assert(!pthread_join(worker,NULL));
    assert(attaches==detaches&&!scheduler.outstanding&&!memory_runtime_stats().live_response&&!memory_runtime_stats().live_heap_request);
    freeze_worker_reset();freeFreezes();started=false;
}
