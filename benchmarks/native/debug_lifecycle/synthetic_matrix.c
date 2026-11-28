#include "debug_lifecycle_report.h"
#include <string.h>
#include <stdio.h>
#include <assert.h>
#include "focused_mode.h"
typedef struct {uint64_t ticks;bool live;} Mock;
static uint64_t now(void* v){return ((Mock*)v)->ticks++;}
static bool pid(void* v,uint64_t* p){((Mock*)v)->ticks+=3;*p=1;return true;}
static bool attach(void* v,uint64_t p,uint32_t*h){Mock*m=v;assert(!m->live&&p==1);m->ticks+=11;m->live=true;*h=7;return true;}
static bool read_mem(void* v,uint32_t h,uint64_t a,void*b,size_t n){Mock*m=v;assert(m->live&&h==7&&a==0x1000);m->ticks+=5+n/64;memset(b,0x42,n);return true;}
static bool close_handle(void* v,uint32_t h){Mock*m=v;assert(m->live&&h==7);m->ticks+=7;m->live=false;return true;}
static uint8_t expected[65536],scratch[65536];
static uint64_t raw[DL_STAGE_COUNT*DL_SAMPLE_CAP],work[DL_SAMPLE_CAP],cal[DL_SAMPLE_CAP];
int main(int argc,char** argv){
    const size_t sizes[]={8,344,448,4096,16384,65536},batches[]={4,16,64};
    memset(expected,0x42,sizeof expected);
    Mock m={0};DlOps o={&m,now,pid,attach,read_mem,close_handle};
    DlSamples s={.storage=raw,.capacity=DL_SAMPLE_CAP};DlCounter calibration;DlReport report;
    assert(dl_calibrate(&o,128,cal,DL_SAMPLE_CAP,&calibration));
    if(argc==2){
        size_t size=0,batch=0;
        assert(dhl_mode(argv[1],strlen(argv[1]),&size,&batch)&&size);
        printf("{\"schema\":\"DHL-focused-header-v1\",\"hardware_verified\":false,\"tick_hz\":1000000,\"hos_version\":1,\"size\":%zu,\"batch\":%zu,\"reads\":64}\n",size,batch);
        bool ok=dl_run_sampled(&o,1,0x1000,expected,scratch,size,DHL_FOCUSED_READS,batch,&report,&s);
        assert(ok&&dl_json_report(stdout,size,DHL_FOCUSED_READS,batch,ok,&report,&s,&calibration,cal,work,DL_SAMPLE_CAP));
        puts("{\"schema\":\"DHL-device-footer\",\"success\":true}");return 0;
    }
    for(size_t i=0;i<6;i++)for(size_t j=0;j<3;j++){
        size_t order[]={1,batches[j],batches[j],1};
        for(size_t k=0;k<4;k++){
            assert(dl_run(&o,1,0x1000,expected,scratch,sizes[i],8,order[k],&report));
            bool ok=dl_run_sampled(&o,1,0x1000,expected,scratch,sizes[i],256,order[k],&report,&s);
            assert(ok&&!m.live);
            assert(dl_json_report(stdout,sizes[i],256,order[k],ok,&report,&s,&calibration,cal,work,DL_SAMPLE_CAP));
        }
    }
    return 0;
}
