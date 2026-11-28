#include "legacy_read_plan.h"
#include "wire.h"
#include <assert.h>
#include <string.h>
#include <stdio.h>
typedef struct { unsigned calls; bool fail_large; bool fail_all; } Fixture;
static bool read(void* ctx,uint64_t address,void* dest,size_t n)
{
    Fixture* f=ctx; ++f->calls;
    if(f->fail_all || (f->fail_large && n>4)) return false;
    for(size_t i=0;i<n;++i) ((uint8_t*)dest)[i]=(uint8_t)(address+i);
    return true;
}
static bool pointer(void* ctx,uint64_t address,void* dest,size_t n)
{
    Fixture* f=ctx; ++f->calls;
    if(n!=8) return false;
    uint64_t v=address+16;
    memcpy(dest,&v,8); return true;
}
int main(void)
{
    uint64_t offsets[]={8,12,8,100},sizes[]={4,4,4,0};
    uint8_t exact[12],merged[12];
    Fixture f={0};
    assert(legacy_read_ordered(offsets,sizes,4,exact,sizeof(exact),false,read,&f) && f.calls==3);
    f.calls=0;
    assert(legacy_read_ordered(offsets,sizes,4,merged,sizeof(merged),true,read,&f) && f.calls==2);
    assert(!memcmp(exact,merged,sizeof(exact)));
    f.calls=0; f.fail_large=true;
    assert(legacy_read_ordered(offsets,sizes,4,merged,sizeof(merged),true,read,&f) && f.calls==4);
    assert(!memcmp(exact,merged,sizeof(exact)));
    f.fail_all=true;
    assert(!legacy_read_ordered(offsets,sizes,4,merged,sizeof(merged),true,read,&f));
    size_t total=0; offsets[0]=UINT64_MAX;
    assert(!legacy_read_size(offsets,sizes,4,BOTBASE_RESPONSE_CAP,&total));
    f.calls=0; int64_t jumps[]={0,-8}; uint64_t result=0;
    assert(legacy_pointer_resolve(32,jumps,2,pointer,&f,&result) && result==56 && f.calls==2);
    assert(!legacy_pointer_resolve(1,(int64_t[]){-2},1,pointer,&f,&result));
    assert(!legacy_pointer_resolve(UINT64_MAX,(int64_t[]){0},1,pointer,&f,&result));
    puts("legacy ordered reads, merge fallback and pointer bounds passed");
}
