#include "memory_plan.h"
#include "wire.h"
#include <assert.h>
#include <string.h>
#include <stdio.h>
typedef struct { unsigned calls; bool reject_large; bool fail; } Reader;
static bool read_bytes(void* context,uint64_t address,void* output,size_t size)
{
    Reader* r=context; r->calls++;
    if(r->fail || (r->reject_large && size>4)) return false;
    for(size_t i=0;i<size;i++) ((uint8_t*)output)[i]=(uint8_t)(address+i);
    return true;
}
static bool read_pointer(void* context,uint64_t address,void* output,size_t size)
{
    Reader* r=context; r->calls++;
    if(r->fail || size!=8) return false;
    uint64_t value=address+0x100;
    memcpy(output,&value,8); return true;
}
int main(void)
{
    uint64_t offsets[]={10,14,18,40}, sizes[]={4,4,4,2};
    uint8_t out[14]; size_t total=0; Reader r={0};
    assert(memory_plan_size(offsets,sizes,4,sizeof(out),&total) && total==14);
    assert(memory_plan_read(offsets,sizes,4,out,sizeof(out),read_bytes,&r) && r.calls==2);
    for(size_t i=0;i<12;i++) assert(out[i]==10+i);
    assert(out[12]==40 && out[13]==41);
    r=(Reader){.reject_large=true};
    assert(memory_plan_read(offsets,sizes,4,out,sizeof(out),read_bytes,&r) && r.calls==5);
    r.fail=true; assert(!memory_plan_read(offsets,sizes,4,out,sizeof(out),read_bytes,&r));
    offsets[0]=UINT64_MAX; assert(!memory_plan_size(offsets,sizes,4,sizeof(out),&total));
    offsets[0]=10; assert(!memory_plan_size(offsets,sizes,4,13,&total));
    void* a=memory_buffer_acquire(16),*b=memory_buffer_acquire(16);
    assert(a && b && a!=b); memset(a,0xA5,16); memory_buffer_release(b,16); memory_buffer_release(a,16);
    b=memory_buffer_acquire(16); assert(a==b);
    for(size_t i=0;i<16;i++) assert(((uint8_t*)b)[i]==0);
    memory_buffer_release(b,16);
    assert(!memory_buffer_acquire(BOTBASE_RESPONSE_CAP+1));
    PointerPrefix prefix={0}; int64_t chain1[]={8,16,24}, chain2[]={8,16,32};
    uint64_t v1=0,v2=0,v3=0; r=(Reader){0};
    assert(memory_pointer_resolve(&prefix,true,0x1000,chain1,3,read_pointer,&r,&v1) && r.calls==3);
    assert(memory_pointer_resolve(&prefix,true,0x1000,chain2,3,read_pointer,&r,&v2) && r.calls==4);
    assert(memory_pointer_resolve(&prefix,false,0x1000,chain2,3,read_pointer,&r,&v3) && r.calls==7 && v2==v3 && v2!=v1);
    r.fail=true; assert(!memory_pointer_resolve(&prefix,false,0x1000,chain2,3,read_pointer,&r,&v3) && !prefix.count);
    puts("Memory plan, pool, read failure and request-local pointer prefix tests passed");
    return 0;
}
