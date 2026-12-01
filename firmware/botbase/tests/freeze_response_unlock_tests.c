/* Production response ownership + freeze executor, host pthread lock model.
 * Does not execute libnx runtime or physical transport. */
#define _POSIX_C_SOURCE 200809L
#include "response.h"
#include "memory_plan.h"
#include "freeze.h"
#include <assert.h>
#include <pthread.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
static pthread_mutex_t lock=PTHREAD_MUTEX_INITIALIZER,gate=PTHREAD_MUTEX_INITIALIZER;
static pthread_cond_t changed=PTHREAD_COND_INITIALIZER;
static bool sink_entered,worker_attempted,worker_done;
static unsigned releases;
static atomic_uint writes;
static uint8_t output[16385];
static size_t used;
static bool sink_fail,binary,coalesce,slow;
static void release(void* p,size_t n){releases++;memory_buffer_release(p,n);}
static bool sink(void* ctx,const void* p,size_t n)
{
    (void)ctx;
    if(slow && !sink_entered){
        pthread_mutex_lock(&gate);sink_entered=true;pthread_cond_broadcast(&changed);
        while(!worker_attempted)pthread_cond_wait(&changed,&gate);
        pthread_mutex_unlock(&gate);
        struct timespec delay={.tv_sec=0,.tv_nsec=2000000};nanosleep(&delay,NULL);
    }
    if(sink_fail)return false;
    assert(n<=sizeof(output)-used);if(n)memcpy(output+used,p,n);used+=n;return true;
}
static bool freeze_write(void* ctx,uint64_t address,const uint8_t* p,size_t n)
{(void)ctx;assert(address==0x1000&&n==1&&p[0]==0x11);atomic_fetch_add(&writes,1);return true;}
static void* worker(void* arg)
{
    (void)arg;pthread_mutex_lock(&gate);
    while(!sink_entered)pthread_cond_wait(&changed,&gate);
    worker_attempted=true;pthread_cond_broadcast(&changed);pthread_mutex_unlock(&gate);
    pthread_mutex_lock(&lock);
    FreezeCycleResult result=freeze_apply_cycle(0x1000,1,freeze_write,NULL,NULL);
    assert(result.attempted==1&&result.succeeded==1);
    pthread_mutex_unlock(&lock);
    pthread_mutex_lock(&gate);worker_done=true;pthread_cond_broadcast(&changed);pthread_mutex_unlock(&gate);
    return NULL;
}
static void reset(bool enabled)
{
    used=releases=0;sink_fail=false;slow=false;sink_entered=worker_attempted=worker_done=false;
    response_set_tcp_coalesce(coalesce);response_read_unlock_configure(enabled);
    response_bind((ResponseSink){.binary=binary,.write=sink});response_defer_begin();
}
static uint8_t* data(size_t n)
{
    uint8_t* p=memory_buffer_acquire(n);assert(p);
    for(size_t i=0;i<n;i++)p[i]=(uint8_t)i;
    return p;
}
int main(void)
{
    initFreezes();uint8_t* v=malloc(1);assert(v);*v=0x11;assert(addToFreezeMap(0,v,1,1)==0);
    for(unsigned mode=0;mode<2;mode++)for(unsigned coal=0;coal<2;coal++){
        binary=mode!=0;coalesce=coal!=0;
        uint8_t expected[sizeof(output)];
        reset(false);uint8_t* p=data(8192);assert(!response_defer_owned(p,8192,false,release));
        response_bytes(p,8192,false);release(p,8192);assert(response_unbind());
        size_t n=used;memcpy(expected,output,n);
        reset(true);p=data(8192);assert(response_defer_owned(p,8192,false,release));
        assert(response_emitted()&&!response_failed()&&used==0&&releases==0);
        assert(memory_runtime_stats().live_response==8192);
        response_defer_flush();assert(response_unbind()&&releases==1&&used==n&&!memcmp(expected,output,n));
        assert(memory_runtime_stats().live_response==0);
        reset(true);p=data(8192);assert(response_defer_owned(p,8192,false,release));sink_fail=true;
        response_defer_flush();assert(response_failed()&&!response_unbind()&&releases==1&&used==0);
        assert(memory_runtime_stats().live_response==0);
        reset(true);p=data(1);assert(response_defer_owned(p,1,false,release));assert(!response_unbind()&&releases==1&&used==0);
        assert(memory_runtime_stats().live_response==0);
        reset(true);response_empty();response_defer_flush();assert(response_unbind()&&releases==0);
        reset(true);response_defer_flush();assert(response_unbind()&&used==0); /* no ACK mutation */
    }
    unsigned baseline_inside=0,unlocked_inside=0;
    binary=false;coalesce=true;
    for(unsigned mode=0;mode<2;mode++)for(unsigned i=0;i<30;i++){
        reset(mode!=0);slow=true;pthread_t thread;assert(!pthread_create(&thread,NULL,worker,NULL));
        pthread_mutex_lock(&lock);
        uint8_t* p=data(4096);
        unsigned before=atomic_load(&writes);
        if(!response_defer_owned(p,4096,false,release)){response_bytes(p,4096,false);release(p,4096);}
        if(mode==0 && atomic_load(&writes)!=before)baseline_inside++;
        pthread_mutex_unlock(&lock);
        response_defer_flush();
        if(mode!=0 && atomic_load(&writes)!=before)unlocked_inside++;
        assert(!pthread_join(thread,NULL)&&worker_done&&response_unbind()&&releases==1);
    }
    /* Deterministic blocked sink experiment: release the simulated freeze lock
     * before waiting for the worker. Timing-based counts above are observational. */
    assert(baseline_inside==0 && atomic_load(&writes)==60);
    freeFreezes();assert(memory_runtime_stats().live_response==0);
    printf("{\"environment\":\"host_pthread_lock_model_production_response_and_freeze_core\",\"hardware_verified\":false,\"rounds_per_mode\":30,\"baseline_worker_completed_while_sink_active\":%u,\"unlocked_worker_completed_by_flush_end\":%u,\"freeze_writes\":60,\"wire_and_ownership_verified\":true}\n",baseline_inside,unlocked_inside);
}
