#include "debug_lifecycle_bench.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>
typedef struct {uint64_t tick; unsigned attaches,closes,reads,pids,fail_read,change_pid; bool live,fail_close,fail_attach;} Mock;
static uint64_t now(void* v){return ((Mock*)v)->tick;}
static bool pid(void* v,uint64_t* p){Mock*m=v;m->tick+=3;*p=(++m->pids==m->change_pid)?2:1;return true;}
static bool attach(void*v,uint64_t p,uint32_t*h){Mock*m=v;assert(p==1&&!m->live);m->tick+=11;m->attaches++;if(m->fail_attach){*h=0;return false;}m->live=true;*h=7;return true;}
static bool read_mem(void*v,uint32_t h,uint64_t a,void*b,size_t n){Mock*m=v;assert(h==7&&a==0x1000&&m->live);m->tick+=5;memset(b,0x42,n);return ++m->reads!=m->fail_read;}
static bool close_handle(void*v,uint32_t h){Mock*m=v;assert(h==7&&m->live);m->tick+=7;m->closes++;m->live=false;return !m->fail_close;}
static DlOps ops(Mock*m){return(DlOps){m,now,pid,attach,read_mem,close_handle};}
static void show(const char*name,const DlReport*r){printf("%s: completed=%llu attach=%llu close=%llu read=%llu synthetic_ticks=%llu\n",name,(unsigned long long)r->completed,(unsigned long long)r->stage[DL_ATTACH].calls,(unsigned long long)r->stage[DL_CLOSE].calls,(unsigned long long)r->stage[DL_READ].calls,(unsigned long long)r->stage[DL_TOTAL].ticks);}
int main(void){
    unsigned char expected[32],scratch[32];memset(expected,0x42,sizeof expected);
    DlReport a,b;Mock m={0};DlOps o=ops(&m);
    assert(dl_run(&o,1,0x1000,expected,scratch,32,64,1,&a));
    assert(a.completed==64&&a.stage[DL_ATTACH].calls==64&&a.stage[DL_CLOSE].calls==64&&a.stage[DL_READ].ticks==320);
    assert(a.stage[DL_TOTAL].ticks==64*(3+11+3+3+5+3+7));
    m=(Mock){0};assert(dl_run(&o,1,0x1000,expected,scratch,32,64,16,&b));
    assert(b.completed==64&&b.stage[DL_ATTACH].calls==4&&b.stage[DL_CLOSE].calls==4&&b.stage[DL_READ].ticks==320);
    assert(b.stage[DL_TOTAL].ticks==4*(3+11+3+7)+64*(3+5+3));show("per_read",&a);show("batch16",&b);
    m=(Mock){.fail_attach=true};assert(!dl_run(&o,1,0x1000,expected,scratch,32,8,4,&b));assert(m.attaches==1&&m.closes==0&&m.reads==0&&b.stage[DL_ATTACH].failures==1);
    m=(Mock){.fail_read=2};assert(!dl_run(&o,1,0x1000,expected,scratch,32,8,4,&b));assert(m.closes==1&&m.reads==2&&b.completed==1&&!m.live);
    m=(Mock){.change_pid=3};assert(!dl_run(&o,1,0x1000,expected,scratch,32,8,4,&b));assert(m.reads==0&&m.closes==1&&!m.live);
    m=(Mock){.fail_close=true};assert(!dl_run(&o,1,0x1000,expected,scratch,32,8,4,&b));assert(m.attaches==1&&m.closes==1&&b.stage[DL_CLOSE].failures==1);
    m=(Mock){0};expected[0]=0;assert(!dl_run(&o,1,0x1000,expected,scratch,32,8,4,&b));assert(m.closes==1&&b.completed==0);
    m=(Mock){0};assert(!dl_run(&o,1,UINT64_MAX,expected,scratch,32,8,4,&b));assert(!m.attaches);
    assert(!dl_run(&o,1,0x1000,expected,expected,32,8,4,&b));
    expected[0]=0x42;m=(Mock){0};
    uint64_t storage[DL_STAGE_COUNT*32],work[32],cal[32];DlSamples samples={.storage=storage,.capacity=32};DlQuantiles q;DlCounter overhead;
    assert(dl_run_sampled(&o,1,0x1000,expected,scratch,32,8,4,&b,&samples));
    assert(samples.used[DL_ATTACH]==2&&samples.used[DL_VERIFY]==18&&samples.used[DL_READ]==8);
    assert(dl_quantiles(storage+DL_READ*32,8,work,32,&q)&&q.p50==5&&q.p95==5&&q.p99==5);
    assert(dl_calibrate(&o,32,cal,32,&overhead)&&overhead.calls==32&&overhead.ticks==0);
    uint64_t unsorted[]={100,1,9,7,5};
    assert(dl_quantiles(unsorted,5,work,32,&q)&&q.p50==7&&q.p95==100&&q.p99==100&&unsorted[0]==100);
    assert(!dl_quantiles(unsorted,5,unsorted,5,&q));
    m=(Mock){0};samples.capacity=2;assert(dl_run_sampled(&o,1,0x1000,expected,scratch,32,8,4,&b,&samples));
    assert(samples.used[DL_READ]==2&&b.stage[DL_READ].calls==8);
    puts("synthetic lifecycle and sample checks passed; hardware_verified=false");return 0;
}
