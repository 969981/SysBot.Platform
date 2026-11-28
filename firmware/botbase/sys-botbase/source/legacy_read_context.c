#include "legacy_read_context.h"
#include "legacy_read_plan.h"
#include "commands.h"
#include "read_buffer.h"
#include "response.h"
#include "util.h"
#include "wire.h"
/* Dispatcher and freeze worker already serialize debughandle ownership. */
typedef struct { u64 pid; u64 main_base; } LegacyReadContext;
static bool current(const LegacyReadContext* c)
{
    u64 pid=0;
    return c->pid && debughandle && R_SUCCEEDED(pmdmntGetApplicationProcessId(&pid)) && pid==c->pid;
}
static bool begin(LegacyReadContext* c)
{
    detach();
    if(R_FAILED(pmdmntGetApplicationProcessId(&c->pid)) || !c->pid) return false;
    Handle h=0;
    if(R_FAILED(svcDebugActiveProcess(&h,c->pid)) || !h) return false;
    debughandle=h;
    if(!current(c)) { detach(); return false; }
    return true;
}
static u64 main_base(LegacyReadContext* c)
{
    if(c->main_base) return c->main_base;
    LoaderModuleInfo modules[2]={0};
    s32 count=0;
    if(R_FAILED(ldrDmntGetProcessModuleInfo(c->pid,modules,2,&count)) || count<1 || count>2) return 0;
    return c->main_base=modules[count==2?1:0].base_address;
}
static bool address_base(LegacyReadContext* c,LegacyReadBase base,u64* value)
{
    *value=0;
    if(base==LEGACY_ABSOLUTE) return true;
    u64 main=main_base(c);
    if(!main) return false;
    *value=base==LEGACY_MAIN?main:getHeapBase(debughandle);
    return *value!=0;
}
static bool read_adapter(void* ctx,uint64_t address,void* output,size_t size)
{
    (void)ctx;
    return R_SUCCEEDED(readMem(output,address,size));
}
static void finish(LegacyReadContext* c,u8* out,size_t size,bool ok)
{
    ok=ok && current(c);
    detach();
    if(ok) response_bytes(out,size,false); else response_empty();
    read_buffer_release(out,size);
}
void legacy_fast_peek(LegacyReadBase base,u64 offset,u64 size,bool split)
{
    if(!size || size>BOTBASE_RESPONSE_CAP || size-1>UINT64_MAX-offset) { response_empty(); return; }
    u8* out=read_buffer_acquire(size);
    if(!out) { response_empty(); return; }
    LegacyReadContext c={0};
    if(!begin(&c)) { read_buffer_release(out,size); response_empty(); return; }
    u64 root=0;
    bool ok=address_base(&c,base,&root) && offset<=UINT64_MAX-root && size-1<=UINT64_MAX-(root+offset);
    if(ok) {
        offset+=root;
        for(u64 pos=0;pos<size;) {
            u64 n=split && size-pos>MAX_LINE_LENGTH?MAX_LINE_LENGTH:size-pos;
            if(!read_adapter(&c,offset+pos,out+pos,n)) { ok=false; break; }
            pos+=n;
        }
    }
    finish(&c,out,size,ok);
}
void legacy_fast_multi(LegacyReadBase base,u64* offsets,u64* sizes,size_t count)
{
    size_t total=0;
    if(!legacy_read_size(offsets,sizes,count,BOTBASE_RESPONSE_CAP,&total)) { response_empty(); return; }
    u8* out=read_buffer_acquire(total);
    if(!out) { response_empty(); return; }
    LegacyReadContext c={0};
    if(!begin(&c)) { read_buffer_release(out,total); response_empty(); return; }
    u64 root=0;
    bool ok=address_base(&c,base,&root);
    for(size_t i=0;ok && i<count;++i) {
        if(offsets[i]>UINT64_MAX-root || (sizes[i] && sizes[i]-1>UINT64_MAX-(root+offsets[i]))) ok=false;
        else offsets[i]+=root;
    }
    if(ok) ok=legacy_read_ordered(offsets,sizes,count,out,total,BOTBASE_MERGE_READS!=0,read_adapter,&c);
    finish(&c,out,total,ok);
}
void legacy_fast_pointer_batch(const LegacyPointerRead* requests,size_t count)
{
    if(!requests || !count || count>40) { response_empty(); return; }
    u64 offsets[40]={0},sizes[40];
    size_t total=0;
    for(size_t i=0;i<count;++i) {
        if(!requests[i].count || requests[i].count>64) { response_empty(); return; }
        sizes[i]=requests[i].size;
    }
    if(!legacy_read_size(offsets,sizes,count,BOTBASE_RESPONSE_CAP,&total)) { response_empty(); return; }
    u8* out=read_buffer_acquire(total);
    if(!out) { response_empty(); return; }
    LegacyReadContext c={0};
    if(!begin(&c)) { read_buffer_release(out,total); response_empty(); return; }
    u64 root=main_base(&c);
    bool ok=root!=0;
    for(size_t i=0;ok && i<count;++i) {
        uint64_t value=0;
        ok=legacy_pointer_resolve(root,requests[i].jumps,requests[i].count,read_adapter,&c,&value)
            && botbase_add_offset(value,requests[i].finalJump,&offsets[i]);
    }
    if(ok) ok=legacy_read_ordered(offsets,sizes,count,out,total,BOTBASE_MERGE_READS!=0,read_adapter,&c);
    finish(&c,out,total,ok);
}
