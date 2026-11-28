#include "device_common.h"
#include "debug_lifecycle_report.h"
#include "focused_mode.h"
#include <stdatomic.h>
#include <inttypes.h>
extern bool dhl_initialized(void);
static uint8_t expected[DHL_BYTES],scratch[DHL_BYTES],parallel_scratch[2][DHL_BYTES];
static uint64_t raw[DL_STAGE_COUNT*DL_SAMPLE_CAP],work[DL_SAMPLE_CAP],cal[DL_SAMPLE_CAP];
static uint64_t now(void* c){(void)c;return armGetSystemTick();}
static bool fixture_pid(void* c,uint64_t* p){(void)c;u64 v=0;Result rc=pmdmntGetProcessId(&v,DHL_FIXTURE_ID);*p=v;return R_SUCCEEDED(rc);}
static bool ready(uint64_t nonce,uint64_t* pid,uint64_t* address){
    FILE*f=fopen(DHL_READY,"r");if(!f)return false;
    unsigned long long n=0,p=0,a=0;char extra;
    int fields=fscanf(f,"DHL1 %llx %llx %llx %c",&n,&p,&a,&extra);fclose(f);
    if(fields!=3||n!=nonce||!p||!a||(a&4095)||a>UINT64_MAX-DHL_BYTES||!dhl_current(p))return false;
    *pid=p;*address=a;return true;
}
static bool copy_control(FILE*f,size_t bytes){
    uint64_t sum=0,min=UINT64_MAX,max=0;
    for(unsigned i=0;i<256;i++){
        memset(scratch,0,bytes);
        uint64_t a=armGetSystemTick();
        /* Prevent compiler moving the copy across clock reads. */
        atomic_signal_fence(memory_order_seq_cst);
        memcpy(scratch,expected,bytes);
        atomic_signal_fence(memory_order_seq_cst);
        uint64_t dt=armGetSystemTick()-a;
        if(memcmp(scratch,expected,bytes))return false;
        sum+=dt;if(dt<min)min=dt;if(dt>max)max=dt;
    }
    return fprintf(f,"{\"schema\":\"DHL-memcpy-control\",\"hardware_verified\":false,\"size\":%zu,\"calls\":256,\"ticks\":%" PRIu64 ",\"min\":%" PRIu64 ",\"max\":%" PRIu64 "}\n",bytes,sum,min,max)>=0;
}
typedef struct {
    Handle handle;uint64_t address;size_t size,reads,index;
    atomic_bool* go;atomic_bool* stop;atomic_uint* waiting;
    size_t completed;uint64_t ticks;int core;bool ok;
} Worker;
static void worker(void* ptr){
    Worker*w=ptr;w->core=svcGetCurrentProcessorNumber();
    atomic_fetch_add(w->waiting,1);
    while(!atomic_load(w->go)&&!atomic_load(w->stop))svcSleepThread(100000);
    w->ok=!atomic_load(w->stop);
    for(size_t i=0;i<w->reads&&w->ok&&!atomic_load(w->stop);i++){
        uint64_t a=armGetSystemTick();
        Result rc=svcReadDebugProcessMemory(parallel_scratch[w->index],w->handle,w->address,w->size);
        w->ticks+=armGetSystemTick()-a;
        if(R_FAILED(rc)||memcmp(parallel_scratch[w->index],expected,w->size)){w->ok=false;atomic_store(w->stop,true);break;}
        w->completed++;
    }
}
static bool parallel_trial(FILE*f,uint64_t pid,uint64_t address,size_t bytes,unsigned n){
    if(!dhl_current(pid))return false;
    Handle handle=0;if(R_FAILED(svcDebugActiveProcess(&handle,pid))||!handle)return false;
    atomic_bool go=false,stop=false;atomic_uint waiting=0;
    Worker ws[2]={0};Thread ts[2]={0};bool created[2]={0},started[2]={0};bool ok=dhl_current(pid);
    for(unsigned i=0;i<n&&ok;i++){
        ws[i]=(Worker){.handle=handle,.address=address,.size=bytes,.reads=256/n,.index=i,.go=&go,.stop=&stop,.waiting=&waiting};
        Result rc=threadCreate(&ts[i],worker,&ws[i],NULL,0x10000,0x2A,(int)(3-i));
        created[i]=R_SUCCEEDED(rc);ok=created[i];
        if(ok){rc=threadStart(&ts[i]);started[i]=R_SUCCEEDED(rc);ok=started[i];}
    }
    for(unsigned i=0;ok&&atomic_load(&waiting)!=n&&i<5000;i++)svcSleepThread(1000000);
    ok=ok&&atomic_load(&waiting)==n;
    if(!ok)atomic_store(&stop,true);
    uint64_t start=armGetSystemTick();atomic_store(&go,true);
    for(unsigned i=0;i<n;i++)if(started[i]&&R_FAILED(threadWaitForExit(&ts[i]))){
        /* Never close shared debug handle while a worker might still be running. */
        fflush(f);svcExitProcess();
    }
    uint64_t elapsed=armGetSystemTick()-start;
    for(unsigned i=0;i<n;i++){
        if(created[i]&&R_FAILED(threadClose(&ts[i])))ok=false;
        if(!ws[i].ok||ws[i].completed!=256/n||ws[i].core!=(int)(3-i))ok=false;
    }
    ok=ok&&dhl_current(pid)&&!atomic_load(&stop);
    if(R_FAILED(svcCloseHandle(handle)))ok=false;
    if(fprintf(f,"{\"schema\":\"DHL-parallel\",\"hardware_verified\":false,\"size\":%zu,\"workers\":%u,\"completed\":%zu,\"wall_ticks\":%" PRIu64 ",\"worker_svc_ticks\":[%" PRIu64 ",%" PRIu64 "],\"cores\":[%d,%d],\"success\":%s}\n",bytes,n,ws[0].completed+ws[1].completed,elapsed,ws[0].ticks,ws[1].ticks,ws[0].core,n==2?ws[1].core:-1,ok?"true":"false")<0)return false;
    return ok;
}
int main(void){
    if(!dhl_initialized())return 1;
    mkdir(DHL_DIR,0777);
    /* Require a one-shot local arm file; never auto-run on subsequent boots. */
    if(rename(DHL_DIR "/arm.txt",DHL_DIR "/arm.used"))return 1;
    unlink(DHL_READY);unlink(DHL_REQUEST);unlink(DHL_REPORT ".tmp");
    /* Prevent an old successful report being mistaken for this armed run. */
    if(access(DHL_REPORT,F_OK)==0&&rename(DHL_REPORT,DHL_REPORT ".previous"))return 1;
    size_t focus_size=0,focus_batch=0;
    char arm[64];FILE* af=fopen(DHL_DIR "/arm.used","rb");
    if(!af)return 1;
    size_t n=fread(arm,1,sizeof arm,af);
    bool arm_ok=!ferror(af)&&feof(af)&&dhl_mode(arm,n,&focus_size,&focus_batch);
    if(fclose(af)||!arm_ok)return 1;
    uint64_t nonce=armGetSystemTick();if(!nonce)return 1;
    FILE*f=fopen(DHL_REQUEST ".tmp","w");if(!f)return 1;
    int wrote=fprintf(f,"%016" PRIx64 "\n",nonce);int closed=fclose(f);
    if(wrote<0||closed||rename(DHL_REQUEST ".tmp",DHL_REQUEST))return 1;
    uint64_t pid=0,address=0;bool ok=false;
    for(unsigned i=0;i<120;i++){if(ready(nonce,&pid,&address)){ok=true;break;}svcSleepThread(1000000000LL);}
    if(!ok){unlink(DHL_REQUEST);return 1;}
    dhl_fill(expected,nonce);
    f=fopen(DHL_REPORT ".tmp","w");if(!f){unlink(DHL_REQUEST);return 1;}
    if(focus_size){
        if(fprintf(f,"{\"schema\":\"DHL-focused-header-v1\",\"hardware_verified\":false,\"tick_hz\":%" PRIu64 ",\"hos_version\":%u,\"size\":%zu,\"batch\":%zu,\"reads\":%u}\n",(uint64_t)armGetSystemTickFreq(),(unsigned)hosversionGet(),focus_size,focus_batch,DHL_FOCUSED_READS)<0){fclose(f);unlink(DHL_REQUEST);return 1;}
    }else{
        if(fprintf(f,"{\"schema\":\"DHL-device-header\",\"hardware_verified\":false,\"tick_hz\":%" PRIu64 ",\"hos_version\":%u}\n",(uint64_t)armGetSystemTickFreq(),(unsigned)hosversionGet())<0){fclose(f);unlink(DHL_REQUEST);return 1;}
    }
    DlOps ops=dl_switch_ops();ops.pid=fixture_pid;ops.now=now;
    DlSamples s={.storage=raw,.capacity=DL_SAMPLE_CAP};DlReport report;DlCounter calibration;
    ok=dl_calibrate(&ops,128,cal,DL_SAMPLE_CAP,&calibration);
    const size_t sizes[]={8,344,448,4096,16384,65536},batches[]={4,16,64};
    uint64_t start=armGetSystemTick();
    if(focus_size&&ok){
        /* No read warmup: each eligible request must fit the fixed collector.
         * Fresh research boot required; only one serial 64-read trial. */
        ok=dl_run_sampled(&ops,pid,address,expected,scratch,focus_size,DHL_FOCUSED_READS,focus_batch,&report,&s);
        bool reported=dl_json_report(f,focus_size,DHL_FOCUSED_READS,focus_batch,ok,&report,&s,&calibration,cal,work,DL_SAMPLE_CAP);
        ok=ok&&reported;
    }
    for(size_t i=0;!focus_size&&i<6&&ok;i++){
        ok=copy_control(f,sizes[i]);
        for(size_t j=0;j<3&&ok;j++){
            size_t order[]={1,batches[j],batches[j],1};
            for(size_t k=0;k<4&&ok;k++){
                if(armTicksToNs(armGetSystemTick()-start)>600000000000ULL){ok=false;break;}
                ok=dl_run(&ops,pid,address,expected,scratch,sizes[i],8,order[k],&report);
                if(!ok)break;
                ok=dl_run_sampled(&ops,pid,address,expected,scratch,sizes[i],256,order[k],&report,&s);
                bool reported=dl_json_report(f,sizes[i],256,order[k],ok,&report,&s,&calibration,cal,work,DL_SAMPLE_CAP);
                ok=ok&&reported;
                if(fflush(f))ok=false;
            }
        }
        /* Same number of reads, shared handle, separate buffers, ABBA ordering. */
        const unsigned order[]={1,2,2,1};
        for(unsigned k=0;k<4&&ok;k++)ok=parallel_trial(f,pid,address,sizes[i],order[k]);
    }
    if(fprintf(f,"{\"schema\":\"DHL-device-footer\",\"success\":%s}\n",ok?"true":"false")<0)ok=false;
    if(fclose(f))ok=false;
    if(ok&&rename(DHL_REPORT ".tmp",DHL_REPORT))ok=false;
    unlink(DHL_REQUEST);
    return ok?0:1;
}
