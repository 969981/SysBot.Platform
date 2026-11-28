#include <stdio.h>
#include "legacy_read_context.h"
#include "legacy_read_plan.h"
#include "commands.h"
#include "read_buffer.h"
#include "response.h"
#include "util.h"
#include "wire.h"
/* Every memory command owns one PID/DebugHandle under the dispatch freezeMutex.
 * No address derived in one process may be applied via a second attach. */
typedef struct { u64 pid; Handle handle; u64 main_base; } ProcessAccessContext;
static bool current(const ProcessAccessContext* c)
{
    u64 pid=0;
    return c->pid && c->handle && debughandle==c->handle &&
        R_SUCCEEDED(pmdmntGetApplicationProcessId(&pid)) && pid==c->pid;
}
static bool begin(ProcessAccessContext* c)
{
    detach();
    if(R_FAILED(pmdmntGetApplicationProcessId(&c->pid)) || !c->pid) return false;
    if(R_FAILED(svcDebugActiveProcess(&c->handle,c->pid)) || !c->handle) return false;
    debughandle=c->handle;
    if(!current(c)) { detach(); return false; }
    return true;
}
static u64 main_base(ProcessAccessContext* c)
{
    if(c->main_base) return c->main_base;
    LoaderModuleInfo modules[2]={0};
    s32 count=0;
    if(!current(c) || R_FAILED(ldrDmntGetProcessModuleInfo(c->pid,modules,2,&count)) || count<1 || count>2) return 0;
    return c->main_base=modules[count==2?1:0].base_address;
}
static bool address_base(ProcessAccessContext* c,LegacyReadBase base,u64* value)
{
    *value=0;
    if(!current(c)) return false;
    if(base==LEGACY_ABSOLUTE) return true;
    u64 main=main_base(c);
    if(!main) return false;
    *value=base==LEGACY_MAIN?main:getHeapBase(c->handle);
    return *value!=0;
}
static bool range(u64 root,u64 offset,u64 size,u64* address)
{
    if(offset>UINT64_MAX-root) return false;
    *address=root+offset;
    return !size || size-1<=UINT64_MAX-*address;
}
static bool read_adapter(void* ctx,uint64_t address,void* output,size_t size)
{
    ProcessAccessContext* c=ctx;
    return current(c) && size && size-1<=UINT64_MAX-address &&
        R_SUCCEEDED(svcReadDebugProcessMemory(output,c->handle,address,size));
}
static void finish(ProcessAccessContext* c,u8* out,size_t size,bool ok)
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
    ProcessAccessContext c={0};
    if(!begin(&c)) { read_buffer_release(out,size); response_empty(); return; }
    u64 root=0,address=0;
    bool ok=address_base(&c,base,&root) && range(root,offset,size,&address);
    for(u64 pos=0;ok && pos<size;) {
        u64 n=split && size-pos>MAX_LINE_LENGTH?MAX_LINE_LENGTH:size-pos;
        ok=read_adapter(&c,address+pos,out+pos,n);
        pos+=n;
    }
    finish(&c,out,size,ok);
}
void legacy_fast_multi(LegacyReadBase base,u64* offsets,u64* sizes,size_t count)
{
    size_t total=0;
    if(!legacy_read_size(offsets,sizes,count,BOTBASE_RESPONSE_CAP,&total)) { response_empty(); return; }
    u8* out=read_buffer_acquire(total);
    if(!out) { response_empty(); return; }
    ProcessAccessContext c={0};
    if(!begin(&c)) { read_buffer_release(out,total); response_empty(); return; }
    u64 root=0;
    bool ok=address_base(&c,base,&root);
    for(size_t i=0;ok && i<count;++i) ok=range(root,offsets[i],sizes[i],&offsets[i]);
    if(ok) ok=legacy_read_ordered(offsets,sizes,count,out,total,BOTBASE_MERGE_READS!=0,read_adapter,&c);
    finish(&c,out,total,ok);
}
static bool resolve(ProcessAccessContext* c,const LegacyPointerRead* request,u64* address)
{
    uint64_t value=0;
    return legacy_pointer_resolve(main_base(c),request->jumps,request->count,read_adapter,c,&value)
        && botbase_add_offset(value,request->finalJump,address)
        && range(0,*address,request->size,address);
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
    ProcessAccessContext c={0};
    if(!begin(&c)) { read_buffer_release(out,total); response_empty(); return; }
    bool ok=true;
    // Both preserve resolve-all/read-all order. Fast Core caches the main base;
    // Merge additionally coalesces adjacent payloads.
    if(BOTBASE_FAST_READS) {
        for(size_t i=0;ok && i<count;++i) ok=resolve(&c,&requests[i],&offsets[i]);
        if(ok) ok=legacy_read_ordered(offsets,sizes,count,out,total,BOTBASE_MERGE_READS!=0,read_adapter,&c);
    } else {
        // Preserve the legacy resolve-all then read-all ordering, including
        // zero-length chains. Per-chain base lookup is intentionally uncached.
        for(size_t i=0;ok && i<count;++i) {
            c.main_base=0;
            ok=resolve(&c,&requests[i],&offsets[i]);
        }
        if(ok) ok=legacy_read_ordered(offsets,sizes,count,out,total,false,read_adapter,&c);
    }
    finish(&c,out,total,ok);
}
static void write_checked(ProcessAccessContext* c,u64 address,u64 size,const u8* data)
{
    if(!data || !size || size>BOTBASE_RESPONSE_CAP || size-1>UINT64_MAX-address || !current(c)) return;
    Result rc=svcWriteDebugProcessMemory(c->handle,data,address,size);
    if(R_FAILED(rc) && debugResultCodes) printf("svcWriteDebugProcessMemory: %d\n",rc);
    // No ACK and no retry: preserve legacy wire semantics.
}
void legacy_safe_poke(LegacyReadBase base,u64 offset,u64 size,const u8* data)
{
    if(!data || !size || size>BOTBASE_RESPONSE_CAP) return;
    ProcessAccessContext c={0};
    if(!begin(&c)) return;
    u64 root=0,address=0;
    if(address_base(&c,base,&root) && range(root,offset,size,&address)) write_checked(&c,address,size,data);
    detach();
}
void legacy_safe_pointer_poke(const LegacyPointerRead* request,const u8* data)
{
    if(!request || !data || !request->size || request->size>BOTBASE_RESPONSE_CAP) return;
    ProcessAccessContext c={0};
    if(!begin(&c)) return;
    u64 address=0;
    if(resolve(&c,request,&address)) write_checked(&c,address,request->size,data);
    detach();
}
void legacy_safe_pointer_query(const s64* jumps,size_t count,s64 finalJump,bool addFinal,bool relative)
{
    ProcessAccessContext c={0};
    uint64_t value=0;
    bool empty=false;
    if(begin(&c)) {
        if(legacy_pointer_resolve(main_base(&c),jumps,count,read_adapter,&c,&value)) {
            if(addFinal && !botbase_add_offset(value,finalJump,&value)) { value=0; empty=relative; }
            else if(relative) {
                u64 heap=getHeapBase(c.handle);
                if(!heap || value<heap) empty=true;
                else value-=heap;
            }
        } else value=0;
        if(!current(&c)) { value=0; empty=relative; }
        detach();
    }
    if(empty) response_empty(); else response_hex64(value);
}
