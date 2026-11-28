#include "debug_lifecycle_report.h"
#include <inttypes.h>
static const char* const names[DL_STAGE_COUNT]={"pid","attach","verify","read","close","total"};
static void counter(FILE* f,const DlCounter* c,const uint64_t* values,size_t n,uint64_t* work,size_t cap){
    bool complete=n==c->calls;
    DlQuantiles q;
    bool quantiles=complete&&dl_quantiles(values,n,work,cap,&q);
    fprintf(f,"{\"calls\":%" PRIu64 ",\"ticks\":%" PRIu64 ",\"min\":%" PRIu64 ",\"max\":%" PRIu64 ",\"failures\":%" PRIu64 ",\"sample_count\":%zu,\"truncated\":%s,\"quantiles\":",c->calls,c->ticks,c->min,c->max,c->failures,n,complete?"false":"true");
    if(quantiles)fprintf(f,"{\"p50\":%" PRIu64 ",\"p95\":%" PRIu64 ",\"p99\":%" PRIu64 "}",q.p50,q.p95,q.p99);
    else fputs("null",f);
    fputs(",\"samples\":[",f);
    for(size_t i=0;i<n;i++)fprintf(f,"%s%" PRIu64,i?",":"",values[i]);
    fputs("]}",f);
}
bool dl_json_report(FILE* f,size_t bytes,size_t reads,size_t batch,bool success,
                    const DlReport* r,const DlSamples* s,const DlCounter* calibration,
                    const uint64_t* cal,uint64_t* work,size_t cap){
    if(!f||!r||!s||!s->storage||!s->capacity||s->capacity>DL_SAMPLE_CAP||
       !calibration||!cal||calibration->calls>DL_SAMPLE_CAP||!work||cap<DL_SAMPLE_CAP)return false;
    for(size_t i=0;i<DL_STAGE_COUNT;i++)if(s->used[i]>s->capacity||s->used[i]>r->stage[i].calls)return false;
    fprintf(f,"{\"schema\":\"DHL2-research\",\"unit\":\"raw_ticks\",\"hardware_verified\":false,\"success\":%s,\"read_size\":%zu,\"requested_reads\":%zu,\"batch\":%zu,\"completed\":%" PRIu64 ",\"verified_bytes\":%" PRIu64 ",\"calibration\":",success?"true":"false",bytes,reads,batch,r->completed,r->bytes);
    counter(f,calibration,cal,(size_t)calibration->calls,work,cap);
    fputs(",\"stages\":{",f);
    for(size_t i=0;i<DL_STAGE_COUNT;i++){
        fprintf(f,"%s\"%s\":",i?",":"",names[i]);
        counter(f,&r->stage[i],s->storage+i*s->capacity,s->used[i],work,cap);
    }
    fputs("}}\n",f);return !ferror(f);
}
