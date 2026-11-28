/* Synthetic, read-only process. Links the exact portable firmware dispatcher.
 * stdin/stdout carry raw binary frames; TCP bridge is deliberately loopback-only. */
#include "request_runtime.h"
#include "memory_plan.h"
#include "performance_metrics.h"
#include "wire.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#define ROOT UINT64_C(0x10000000)
#define HEAP UINT64_C(0x20000000)
#define SPAN (4u*1024u*1024u)
static void put64(uint8_t* p,uint64_t n){for(unsigned i=0;i<8;i++)p[i]=(uint8_t)(n>>(i*8));}
static bool synthetic(void* ctx,uint64_t address,void* dest,size_t n)
{
    (void)ctx;
    if(!n || n>SPAN || !((address>=ROOT && address-ROOT<=SPAN-n)||(address>=HEAP && address-HEAP<=SPAN-n)))return false;
    uint64_t start=perf_now();
    uint8_t* out=dest;
    for(size_t i=0;i<n;i++)out[i]=(uint8_t)(address+i);
    /* Two deterministic pointer slots; apply overlays to any overlapping read. */
    const uint64_t slots[]={ROOT+16,ROOT+0x1000+16},values[]={ROOT+0x1000,HEAP+0x1000};
    for(size_t j=0;j<2;j++)for(unsigned i=0;i<8;i++)
        if(slots[j]+i>=address && slots[j]+i-address<n)out[slots[j]+i-address]=(uint8_t)(values[j]>>(8*i));
    perf_record(PERF_READ,start,false);
    return true;
}
static bool backend(void* ctx,const Sbp2ReadPlan* p,uint8_t* out,size_t n)
{
    (void)ctx;
    if(p->command==SBP2_CMD_GET_PERFORMANCE_METRICS)return perf_binary(out,n);
    if(p->command==SBP2_CMD_GET_DEVICE_IDENTITY){
        if(n!=72)return false;
        memset(out,0,n);put64(out,42);put64(out+8,UINT64_C(0x0100000000000001));put64(out+16,7);
        put64(out+24,ROOT);put64(out+32,HEAP);
        const uint8_t build[]={1,35,69,103,137,171,205,239};memcpy(out+40,build,8);return true;
    }
    if(!p->count || p->count>SBP2_MAX_BATCH)return false;
    uint64_t offsets[SBP2_MAX_BATCH],sizes[SBP2_MAX_BATCH];PointerPrefix prefix={0};
    for(uint32_t i=0;i<p->count;i++){
        if(p->command==SBP2_CMD_READ_POINTER || p->command==SBP2_CMD_READ_POINTER_BATCH){
            Sbp2Pointer ptr;uint64_t value;
            if(!sbp2_plan_pointer(p,i,&ptr)||!memory_pointer_resolve(&prefix,p->flags==1,ROOT,ptr.jumps,ptr.count-1,synthetic,NULL,&value)
               ||!botbase_add_offset(value,ptr.jumps[ptr.count-1],&offsets[i]))return false;
            sizes[i]=ptr.length;
        }else{
            Sbp2Range range;uint64_t base=p->base==0?ROOT:p->base==1?HEAP:0;
            if(!sbp2_plan_range(p,i,&range)||range.offset>UINT64_MAX-base)return false;
            offsets[i]=base+range.offset;sizes[i]=range.length;
        }
    }
    return memory_plan_read(offsets,sizes,p->count,out,n,synthetic,NULL);
}
int main(int argc,char** argv)
{
    if(argc!=2)return 2;
    char* end=NULL;unsigned long epoch=strtoul(argv[1],&end,10);
    if(!epoch || epoch>UINT32_MAX || !end || *end)return 2;
    DeviceSession device;
    if(!device_session_open(&device,DEVICE_SIMULATOR,(uint32_t)epoch,SBP2_READ_CAPS|SBP2_META_CAPS,SBP2_MAX_PAYLOAD))return 2;
    uint8_t header[32];
    while(fread(header,1,sizeof(header),stdin)==sizeof(header)){
        Sbp2Header req;
        RequestContext request={0};
        if(!sbp2_decode(header,sizeof(header),&req)||!request_begin(&request,&device,&req))return 3;
        if((request.length && fread(request.payload,1,request.length,stdin)!=request.length)||!request_received(&request,request.length)){
            request_release(&request);return 3;
        }
        uint64_t start=perf_now();
        bool ok=request_execute(&request,backend,NULL);
        ResponseContext* res=&request.response;
        if(req.command!=SBP2_CMD_GET_PERFORMANCE_METRICS)perf_record(PERF_DISPATCH,start,!ok||res->header.status!=0);
        if(ok)ok=sbp2_encode(&res->header,header,sizeof(header))&&fwrite(header,1,sizeof(header),stdout)==sizeof(header)
            &&fwrite(res->bytes,1,res->header.payload_length,stdout)==res->header.payload_length&&!fflush(stdout);
        request_release(&request);
        if(!ok)return 3;
        if(device.protocol.closed)break;
    }
    device_session_close(&device);return 0;
}
