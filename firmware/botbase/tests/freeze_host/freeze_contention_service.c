/* Real TCP sockets + production line reader, ResponseSink, memory planner and
 * Freeze executors. Host pthread model, synthetic memory, no libnx/runtime.c. */
#define _POSIX_C_SOURCE 200809L
#include "response.h"
#include "memory_plan.h"
#include "legacy_tcp_reader.h"
#include "freeze.h"
#include "performance_metrics.h"
#include <assert.h>
#include <arpa/inet.h>
#include <errno.h>
#include <inttypes.h>
#include <netinet/tcp.h>
#include <pthread.h>
#include <signal.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <time.h>
#include <unistd.h>

#define BLOCKS 255u
#define BLOCK_SIZE 4096u
#define HEAP UINT64_C(0x100000)
#define TITLE UINT64_C(1)
static uint8_t frozen[BLOCKS*BLOCK_SIZE],expected_frozen[BLOCKS*BLOCK_SIZE],scratch[FREEZE_BATCH_CAP];
static unsigned blocks=BLOCKS,block_size=BLOCK_SIZE,groups=16;
static const char* layout="stress-contiguous";
static uint64_t slot_offset(unsigned i)
{
    if(!strcmp(layout,"acnh-gapped"))return (uint64_t)i*block_size*2;
    if(!strcmp(layout,"acnh-reversed"))return (uint64_t)(blocks-1-i)*block_size;
    return (uint64_t)i*block_size;
}
static pthread_mutex_t lock=PTHREAD_MUTEX_INITIALIZER;
static atomic_bool stopping,ready;
static bool batch,unlock;
static unsigned sink_delay_us;
static uint64_t cycles,write_calls,write_bytes,worker_wait_ns,worker_hold_ns,worker_max_wait_ns;
static uint64_t read_wait_ns,read_hold_ns,read_max_wait_ns,read_max_hold_ns,sink_ns;
typedef struct {int fd;bool first;} Sink;
static void delay_us(unsigned us)
{
    struct timespec t={.tv_sec=us/1000000u,.tv_nsec=(long)(us%1000000u)*1000};
    while(nanosleep(&t,&t)<0&&errno==EINTR){}
}
static bool write_frozen(void* ctx,uint64_t address,const uint8_t* data,size_t n)
{
    (void)ctx;
    assert(address>=HEAP && address-HEAP<=sizeof(frozen) && n<=sizeof(frozen)-(address-HEAP));
    memcpy(frozen+(size_t)(address-HEAP),data,n);
    write_calls++;write_bytes+=n;return true;
}
static void* worker(void* arg)
{
    (void)arg;
    while(!atomic_load(&stopping)){
        uint64_t start=perf_now();
        pthread_mutex_lock(&lock);
        uint64_t held=perf_now(),wait=held-start;
        worker_wait_ns+=wait;
        if(wait>worker_max_wait_ns)worker_max_wait_ns=wait;
        if(batch){
            FreezeBatchResult r=freeze_apply_batches(HEAP,TITLE,scratch,sizeof(scratch),write_frozen,NULL,NULL);
            assert(r.groups==groups&&r.blocks==blocks&&r.confirmed==blocks&&!r.uncertain&&!r.stopped);
        }else{
            FreezeCycleResult r=freeze_apply_cycle(HEAP,TITLE,write_frozen,NULL,NULL);
            assert(r.attempted==blocks&&r.succeeded==blocks);
        }
        cycles++;worker_hold_ns+=perf_now()-held;
        pthread_mutex_unlock(&lock);
        atomic_store(&ready,true);
        delay_us(1000);
    }
    return NULL;
}
static bool read_synthetic(void* ctx,uint64_t address,void* output,size_t n)
{
    (void)ctx;uint8_t* p=output;
    for(size_t i=0;i<n;i++)p[i]=(uint8_t)((address+i)*31u+7u);
    return true;
}
static bool send_sink(void* ctx,const void* data,size_t n)
{
    Sink* s=ctx;uint64_t start=perf_now();
    if(s->first){s->first=false;if(sink_delay_us)delay_us(sink_delay_us);}
    const uint8_t* p=data;
    while(n){
        ssize_t sent=send(s->fd,p,n,0);
        if(sent<0&&errno==EINTR)continue;
        if(sent<=0)return false;
        p+=sent;n-=(size_t)sent;
    }
    sink_ns+=perf_now()-start;return true;
}
static unsigned number(const char* s)
{
    char* end=NULL;unsigned long n=strtoul(s,&end,10);
    assert(end&&!*end&&n<=1000000);return (unsigned)n;
}
int main(int argc,char** argv)
{
    if(argc!=6&&argc!=7)return 2;
    if(argc==7)layout=argv[6];
    if(strcmp(layout,"stress-contiguous")){
        if(strcmp(layout,"acnh-layer1")&&strcmp(layout,"acnh-gapped")&&strcmp(layout,"acnh-reversed"))return 2;
        blocks=64;block_size=7u*6u*32u*32u*8u/blocks;
        groups=!strcmp(layout,"acnh-layer1")?6:64;
        assert(block_size==5376 && blocks*block_size==344064);
    }
    unsigned b=number(argv[1]),u=number(argv[2]),d=number(argv[3]),size=number(argv[4]),count=number(argv[5]);
    assert(b<=1&&u<=1&&(d==0||d==2000)&&(size==16384||size==65536||size==262144)&&count==40);
    batch=b!=0;unlock=u!=0;sink_delay_us=d;
    signal(SIGPIPE,SIG_IGN);
    initFreezes();assert(freezes);
    for(unsigned i=0;i<blocks;i++){
        uint64_t offset=slot_offset(i);
        assert(offset<=sizeof(frozen)&&block_size<=sizeof(frozen)-offset);
        uint8_t* p=malloc(block_size);assert(p);memset(p,(int)(i+1),block_size);
        memcpy(expected_frozen+offset,p,block_size);
        assert(addToFreezeMap(offset,p,block_size,TITLE)==(int)i);
    }
    FreezeBatchEstimate plan=freeze_estimate_batches(HEAP,TITLE,FREEZE_BATCH_CAP);
    assert(plan.eligible==blocks&&plan.groups==groups&&plan.bytes==(size_t)blocks*block_size);
    int listener=socket(AF_INET,SOCK_STREAM,0);assert(listener>=0);
    struct sockaddr_in addr={.sin_family=AF_INET,.sin_addr.s_addr=htonl(INADDR_LOOPBACK)};
    assert(!bind(listener,(struct sockaddr*)&addr,sizeof(addr))&&!listen(listener,1));
    socklen_t length=sizeof(addr);assert(!getsockname(listener,(struct sockaddr*)&addr,&length));
    printf("PORT %u\n",(unsigned)ntohs(addr.sin_port));fflush(stdout);
    int fd=accept(listener,NULL,NULL);assert(fd>=0);close(listener);
    int one=1;assert(!setsockopt(fd,IPPROTO_TCP,TCP_NODELAY,&one,sizeof(one)));
    response_set_tcp_coalesce(true);response_read_unlock_configure(unlock);
    pthread_t thread;uint64_t start=perf_now();
    assert(!pthread_create(&thread,NULL,worker,NULL));
    while(!atomic_load(&ready))delay_us(100);
    TcpReadBuffer tail={0};TcpReadStats stats={0};char line[BOTBASE_LINE_CAP],expected[256];
    uint64_t offsets[2]={UINT64_C(0x1000),UINT64_C(0x80000)},sizes[2]={size/2,size/2};
    snprintf(expected,sizeof(expected),"peekMainMulti 0x%016" PRIX64 " %" PRIu64 " 0x%016" PRIX64 " %" PRIu64,
             offsets[0],sizes[0],offsets[1],sizes[1]);
    for(unsigned i=0;i<count;i++){
        assert(botbase_tcp_read_line(fd,&tail,line,&stats));
        if(strcmp(line,expected)){fprintf(stderr,"Expected %s, got %s\n",expected,line);return 3;}
        Sink sink={.fd=fd,.first=true};
        response_bind((ResponseSink){.binary=false,.write=send_sink,.context=&sink});
        uint64_t wait_start=perf_now();
        pthread_mutex_lock(&lock);
        uint64_t hold_start=perf_now(),wait=hold_start-wait_start;
        response_defer_begin();
        uint8_t* p=memory_buffer_acquire(size);assert(p);
        assert(memory_plan_read(offsets,sizes,2,p,size,read_synthetic,NULL));
        bool deferred=response_defer_owned(p,size,false,memory_buffer_release);
        assert(deferred==unlock);
        if(!deferred){response_bytes(p,size,false);memory_buffer_release(p,size);}
        uint64_t hold=perf_now()-hold_start;
        read_wait_ns+=wait;read_hold_ns+=hold;
        if(wait>read_max_wait_ns)read_max_wait_ns=wait;
        if(hold>read_max_hold_ns)read_max_hold_ns=hold;
        pthread_mutex_unlock(&lock);
        response_defer_flush();assert(response_emitted()&&response_unbind());
        assert(memory_runtime_stats().live_response==0);
    }
    atomic_store(&stopping,true);assert(!pthread_join(thread,NULL));
    uint64_t elapsed=perf_now()-start;
    assert(cycles>0&&write_calls==cycles*(batch?groups:blocks)&&write_bytes==cycles*blocks*block_size);
    /* Includes every gap and unused byte; adjacent batching must not write extra. */
    assert(!memcmp(frozen,expected_frozen,sizeof(frozen)));
    assert(stats.lines==count);
    close(fd);freeFreezes();
    printf("REPORT {\"verified\":true,\"layout\":\"%s\",\"planned_batch_groups\":%u,\"commands\":%u,\"elapsed_ns\":%" PRIu64
           ",\"freeze_cycles\":%" PRIu64 ",\"freeze_write_callbacks\":%" PRIu64 ",\"freeze_bytes\":%" PRIu64
           ",\"worker_wait_ns\":%" PRIu64 ",\"worker_hold_ns\":%" PRIu64 ",\"worker_max_wait_ns\":%" PRIu64
           ",\"read_wait_ns\":%" PRIu64 ",\"read_hold_ns\":%" PRIu64 ",\"read_max_wait_ns\":%" PRIu64
           ",\"read_max_hold_ns\":%" PRIu64 ",\"sink_ns\":%" PRIu64 ",\"live_response_bytes\":%" PRIu64 "}\n",
           layout,groups,count,elapsed,cycles,write_calls,write_bytes,worker_wait_ns,worker_hold_ns,worker_max_wait_ns,
           read_wait_ns,read_hold_ns,read_max_wait_ns,read_max_hold_ns,sink_ns,memory_runtime_stats().live_response);
    return 0;
}
