#define _POSIX_C_SOURCE 200809L
/* Host-only synthetic memory; never opens a device or socket. */
#include "request_scheduler.h"
#include "sbp2_write.h"
#include "memory_plan.h"
#include "performance_metrics.h"
#include <assert.h>
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <time.h>
#include <inttypes.h>
#define ROOT UINT64_C(0x10000000)
#define STORAGE 65536u
#define WARMUP 20u
#define SAMPLES 100u
typedef struct {
    uint8_t bytes[STORAGE],identity[72];
    unsigned pointer_reads,write_calls,verify_calls;
} Synthetic;
static void put64(uint8_t* p,uint64_t n){for(unsigned i=0;i<8;i++)p[i]=(uint8_t)(n>>(8*i));}
static void init(Synthetic* x)
{
    memset(x,0,sizeof(*x));
    put64(x->identity,42);put64(x->identity+8,1);put64(x->identity+24,ROOT);put64(x->identity+32,ROOT+0x10000);
    put64(x->bytes+16,ROOT+0x100);put64(x->bytes+0x110,ROOT+0x200);
    for(unsigned i=0;i<40;i++)put64(x->bytes+0x220+8*i,ROOT+0x1000+64*i);
}
static bool span(uint64_t addr,size_t n){return addr>=ROOT && n<=STORAGE && addr-ROOT<=STORAGE-n;}
static bool identity(void* ctx,uint8_t* p,size_t n){Synthetic* x=ctx;if(n!=72)return false;memcpy(p,x->identity,n);return true;}
static bool current(void* ctx){return ctx!=NULL;}
static bool apply(void* ctx,uint64_t addr,const uint8_t* p,size_t n)
{
    Synthetic* x=ctx;if(!span(addr,n))return false;x->write_calls++;memcpy(x->bytes+(addr-ROOT),p,n);return true;
}
static bool verify(void* ctx,uint64_t addr,void* p,size_t n)
{
    Synthetic* x=ctx;if(!span(addr,n))return false;x->verify_calls++;memcpy(p,x->bytes+(addr-ROOT),n);return true;
}
static bool pointer_read(void* ctx,uint64_t addr,void* p,size_t n)
{
    Synthetic* x=ctx;if(!span(addr,n))return false;x->pointer_reads++;memcpy(p,x->bytes+(addr-ROOT),n);return true;
}
static bool backend(void* ctx,const Sbp2ReadPlan* p,uint8_t* out,size_t n)
{
    Synthetic* x=ctx;
    if(p->command==SBP2_CMD_WRITE_MEMORY || p->command==SBP2_CMD_WRITE_BATCH){
        Sbp2WritePlan w;
        return sbp2_write_plan(p->command,p->payload,p->payload_length,SBP2_MAX_PAYLOAD,&w)&&
            sbp2_write_execute(&w,out,n,x,identity,current,apply,verify);
    }
    if(p->command==SBP2_CMD_READ_POINTER_BATCH){
        PointerPrefix prefix={0};size_t pos=0;
        for(uint32_t i=0;i<p->count;i++){
            Sbp2Pointer ptr;uint64_t address;
            if(!sbp2_plan_pointer(p,i,&ptr)||!memory_pointer_resolve(&prefix,p->flags==1,ROOT,ptr.jumps,ptr.count-1,pointer_read,x,&address))return false;
            if(ptr.jumps[ptr.count-1]!=0||!span(address,ptr.length)||ptr.length>n-pos)return false;
            memcpy(out+pos,x->bytes+(address-ROOT),ptr.length);pos+=ptr.length;
        }
        return pos==n;
    }
    if(p->command==SBP2_CMD_READ_MAIN && p->count==1){Sbp2Range range;if(!sbp2_plan_range(p,0,&range)||range.length!=n)return false;memset(out,(int)(range.offset&255),n);return true;}
    return false;
}
static void begin(RequestContext* r,DeviceSession* d,uint16_t cmd,uint32_t id,const uint8_t* body,size_t n)
{
    Sbp2Header h={.command=cmd,.request_id=id,.payload_length=(uint32_t)n,.session_epoch=cmd==SBP2_CMD_HELLO?0:d->protocol.epoch};
    assert(request_begin(r,d,&h));if(n)memcpy(r->payload,body,n);assert(request_received(r,n));
}
static void open(DeviceSession* d,DeviceChannel channel,uint32_t epoch,Synthetic* x)
{
    assert(device_session_open(d,channel,epoch,SBP2_READ_CAPS|SBP2_META_CAPS|SBP2_WRITE_CAPS,SBP2_MAX_PAYLOAD));
    uint8_t hello[8];sw_put32(hello,SBP2_READ_CAPS|SBP2_META_CAPS|SBP2_WRITE_CAPS);sw_put32(hello+4,SBP2_MAX_PAYLOAD);
    RequestContext r={0};begin(&r,d,SBP2_CMD_HELLO,1,hello,sizeof(hello));assert(request_execute(&r,backend,x));
    assert(r.response.header.status==0&&r.response.header.payload_length==16);request_release(&r);
}
static size_t write_body(uint8_t* body,Synthetic* x,unsigned count,unsigned size,bool check,unsigned region,unsigned pattern)
{
    memcpy(body,x->identity,72);sw_put32(body+72,check);sw_put32(body+76,count);
    size_t pos=80;
    for(unsigned i=0;i<count;i++){
        put64(body+pos,ROOT+region+i*size);sw_put32(body+pos+8,size);pos+=12;memset(body+pos,(int)((pattern+i)&255),size);pos+=size;
    }
    return pos;
}
static void check_ack(const RequestContext* r,unsigned count,bool check)
{
    const uint8_t* ack=r->response.bytes;
    assert(r->response.header.status==0&&r->response.header.payload_length==8+4*count&&sw_u32(ack)==0&&sw_u32(ack+4)==count);
    for(unsigned i=0;i<count;i++)assert(sw_u32(ack+8+4*i)==(check?WRITE_VERIFIED:WRITE_EXECUTED));
}
static int cmp(const void* a,const void* b){uint64_t x=*(const uint64_t*)a,y=*(const uint64_t*)b;return (x>y)-(x<y);}
static void timing(uint64_t* values,size_t count)
{
    qsort(values,count,sizeof(*values),cmp);double sum=0;
    for(size_t i=0;i<count;i++)sum+=(double)values[i];
    printf("\"samples\":%zu,\"mean_us\":%.6f,\"p50_us\":%.6f,\"p95_us\":%.6f,\"p99_us\":%.6f",count,sum/count/1000.0,values[(count*50+99)/100-1]/1000.0,values[(count*95+99)/100-1]/1000.0,values[(count*99+99)/100-1]/1000.0);
}
static void write_bench(Synthetic* x,unsigned count,unsigned size,bool check)
{
    DeviceSession d;open(&d,DEVICE_SIMULATOR,1,x);
    uint8_t body[SBP2_WRITE_MAX_REQUEST];uint64_t times[SAMPLES];
    unsigned before=x->write_calls,reads=x->verify_calls;
    for(unsigned i=0;i<WARMUP+SAMPLES;i++){
        size_t n=write_body(body,x,count,size,check,0x4000,i);
        RequestContext r={0};uint64_t start=perf_now();
        begin(&r,&d,count==1?SBP2_CMD_WRITE_MEMORY:SBP2_CMD_WRITE_BATCH,2+i,body,n);
        assert(request_execute(&r,backend,x));check_ack(&r,count,check);request_release(&r);
        if(i>=WARMUP)times[i-WARMUP]=perf_now()-start;
        for(unsigned j=0;j<count;j++)for(unsigned k=0;k<size;k++)assert(x->bytes[0x4000+j*size+k]==(uint8_t)(i+j));
    }
    unsigned writes=x->write_calls-before,verifies=x->verify_calls-reads;
    assert(writes==(WARMUP+SAMPLES)*count);
    assert(verifies==(check?(WARMUP+SAMPLES)*count*((size+255)/256):0));
    printf("{\"items\":%u,\"item_bytes\":%u,\"verify\":%s,\"write_calls_including_warmup\":%u,\"readback_calls_including_warmup\":%u,",count,size,check?"true":"false",writes,verifies);
    timing(times,SAMPLES);printf("}");
    device_session_close(&d);
}
static void pointer_bench(Synthetic* x,bool reuse)
{
    DeviceSession d;open(&d,DEVICE_SIMULATOR,2,x);
    uint8_t body[8+40*40];sw_put32(body,reuse);sw_put32(body+4,40);
    for(unsigned i=0;i<40;i++){
        uint8_t* p=body+8+40*i;sw_put32(p,16);sw_put32(p+4,4);
        put64(p+8,16);put64(p+16,16);put64(p+24,32+8*i);put64(p+32,0);
    }
    uint64_t times[SAMPLES];unsigned before=x->pointer_reads;
    for(unsigned i=0;i<WARMUP+SAMPLES;i++){
        RequestContext r={0};uint64_t start=perf_now();
        begin(&r,&d,SBP2_CMD_READ_POINTER_BATCH,i+2,body,sizeof(body));assert(request_execute(&r,backend,x));
        assert(r.response.header.status==0&&r.response.header.payload_length==640);
        for(unsigned j=0;j<40;j++)assert(!memcmp(r.response.bytes+16*j,x->bytes+0x1000+64*j,16));
        request_release(&r);if(i>=WARMUP)times[i-WARMUP]=perf_now()-start;
    }
    unsigned reads=x->pointer_reads-before;
    assert(reads==(WARMUP+SAMPLES)*(reuse?42u:120u));
    printf("{\"reuse\":%s,\"chains\":40,\"dereferences_per_batch\":%u,",reuse?"true":"false",reads/(WARMUP+SAMPLES));timing(times,SAMPLES);printf("}");
    device_session_close(&d);
}
static RequestScheduler scheduler;
static pthread_mutex_t lock=PTHREAD_MUTEX_INITIALIZER;
static pthread_cond_t changed=PTHREAD_COND_INITIALIZER;
static pthread_barrier_t ready;
typedef struct { unsigned index,iterations;Synthetic* x;uint64_t* waits;uint64_t writes,reads; } Worker;
static void* worker(void* arg)
{
    Worker* w=arg;DeviceSession d;open(&d,w->index==2?DEVICE_USB:DEVICE_TCP,w->index+10,w->x);
    pthread_barrier_wait(&ready);
    for(unsigned i=0;i<w->iterations;i++){
        uint8_t body[80+4*(12+64)];size_t n;
        bool write=i%8==7;unsigned size=0;
        if(write)n=write_body(body,w->x,4,64,true,0x8000+w->index*0x400,i);
        else{
            size=i%128==0?SBP2_MAX_PAYLOAD:i%16==0?1048576:i%4==0?65536:32;
            put64(body,w->index+1);sw_put32(body+8,size);n=12;
        }
        RequestContext r={0};begin(&r,&d,write?SBP2_CMD_WRITE_BATCH:SBP2_CMD_READ_MAIN,i+2,body,n);
        RequestTicket ticket={0};uint64_t start=perf_now();
        pthread_mutex_lock(&lock);assert(scheduler_submit(&scheduler,&ticket,request_response_capacity(&r)));
        while(!scheduler_take(&scheduler,&ticket))pthread_cond_wait(&changed,&lock);
        pthread_mutex_unlock(&lock);w->waits[i]=perf_now()-start;
        assert(request_execute(&r,backend,w->x));
        if(write){check_ack(&r,4,true);w->writes++;}
        pthread_mutex_lock(&lock);assert(scheduler_complete(&scheduler,&ticket));pthread_cond_broadcast(&changed);pthread_mutex_unlock(&lock);
        if(!write){
            assert(r.response.header.status==0&&r.response.header.payload_length==size);
            for(unsigned j=0;j<size;j++)assert(r.response.bytes[j]==w->index+1);
            w->reads++;
        }
        /* Hold occasional completed response leases to emulate slow sinks. */
        if(i%32==0){const struct timespec pause={.tv_nsec=100000};nanosleep(&pause,NULL);}
        request_release(&r);pthread_mutex_lock(&lock);assert(scheduler_release(&scheduler,&ticket));pthread_cond_broadcast(&changed);pthread_mutex_unlock(&lock);
    }
    device_session_close(&d);return NULL;
}
int main(int argc,char** argv)
{
    if(argc!=2)return 2;
    char* end=NULL;unsigned long value=strtoul(argv[1],&end,10);
    if(!end||*end||value<128||value>1000000)return 2;
    unsigned iterations=(unsigned)value;
    Synthetic x;init(&x);
    printf("{\"schema\":1,\"environment\":\"native_synthetic\",\"hardware_verified\":false,\"write_batch\":[");
    bool first=true;
    for(unsigned count=1;count<=40;count=count==1?4:count==4?40:41)
        for(unsigned v=0;v<2;v++){if(!first)printf(",");first=false;write_bench(&x,count,256,v!=0);}
    printf("],\"pointer_prefix\":[");pointer_bench(&x,false);printf(",");pointer_bench(&x,true);printf("],");
    uint64_t* waits=malloc((size_t)iterations*3*sizeof(*waits));assert(waits);
    Worker w[3];pthread_t threads[3];assert(!pthread_barrier_init(&ready,NULL,3));
    uint64_t start=perf_now();
    for(unsigned i=0;i<3;i++){w[i]=(Worker){.index=i,.iterations=iterations,.x=&x,.waits=waits+(size_t)i*iterations};assert(!pthread_create(&threads[i],NULL,worker,&w[i]));}
    for(unsigned i=0;i<3;i++)assert(!pthread_join(threads[i],NULL));
    uint64_t elapsed=perf_now()-start;pthread_barrier_destroy(&ready);
    MemoryRuntimeStats m=memory_runtime_stats();
    assert(!scheduler.outstanding&&!scheduler.reserved&&!scheduler.running&&!scheduler.count&&scheduler.completed==(uint64_t)iterations*3);
    assert(!m.live_response&&!m.live_heap_response&&!m.live_heap_request&&!m.allocation_failures);
    assert(scheduler.peak_reserved<=SCHEDULER_RESPONSE_BUDGET&&m.peak_response<=SCHEDULER_RESPONSE_BUDGET&&scheduler.peak_outstanding<=3);
    printf("\"concurrency\":{\"clients\":3,\"iterations_per_client\":%u,\"elapsed_seconds\":%.6f,\"admitted\":%"PRIu64",\"completed\":%"PRIu64",\"cancelled\":%"PRIu64",\"peak_outstanding\":%zu,\"peak_reserved_bytes\":%zu,\"workers\":[",iterations,elapsed/1e9,scheduler.admitted,scheduler.completed,scheduler.cancelled,scheduler.peak_outstanding,scheduler.peak_reserved);
    for(unsigned i=0;i<3;i++){if(i)printf(",");printf("{\"client\":%u,\"reads\":%"PRIu64",\"writes\":%"PRIu64",",i,w[i].reads,w[i].writes);timing(w[i].waits,iterations);printf("}");}
    printf("]},\"memory\":{\"peak_response_bytes\":%"PRIu64",\"peak_heap_response_bytes\":%"PRIu64",\"peak_heap_request_bytes\":%"PRIu64",\"live_response_bytes\":%"PRIu64",\"live_heap_response_bytes\":%"PRIu64",\"live_heap_request_bytes\":%"PRIu64",\"response_allocation_failures\":%"PRIu64"}}\n",m.peak_response,m.peak_heap_response,m.peak_heap_request,m.live_response,m.live_heap_response,m.live_heap_request,m.allocation_failures);
    free(waits);return 0;
}
