#include "process_session.h"
#include "sbp2_write.h"
#include "sbp2_session.h"
#include "runtime.h"
#include "memory_plan.h"
#include "performance_metrics.h"
#include <switch.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include "commands.h"
#include "wire.h"
#include "response.h"
#include "util.h"



void poke(u64 offset, u64 size, u8* val)
{
    if (!val || !size || size > BOTBASE_RESPONSE_CAP || size - 1 > UINT64_MAX - offset) return;
    if (!attach()) return;
    writeMem(offset, size, val);
    detach();
}

void writeMem(u64 offset, u64 size, u8* val)
{
    if (!debughandle) return;
    Result rc = svcWriteDebugProcessMemory(debughandle, val, offset, size);
    if (R_FAILED(rc) && debugResultCodes)
        printf("svcWriteDebugProcessMemory: %d\n", rc);
}

/* Serialize ownership through the existing dispatcher/freeze mutex. A complete
 * response is staged before sending, and the observed PID is checked again. */
static bool read_adapter(void* context, uint64_t address, void* output, size_t size)
{
    (void)context;
    return R_SUCCEEDED(readMem(output,address,size));
}
static bool read_chunks(u8* out, u64 offset, u64 size, bool split)
{
    for(u64 pos=0;pos<size;) {
        u64 n=split && size-pos>MAX_LINE_LENGTH ? MAX_LINE_LENGTH : size-pos;
        if(!read_adapter(NULL,offset+pos,out+pos,n)) return false;
        pos+=n;
    }
    return true;
}
static u64 resolve_base(ReadBase base,u64 pid)
{
    if(base==READ_MAIN) return getMainNsoBase(pid);
    if(base==READ_HEAP) {
        if(!getMainNsoBase(pid)) return 0;
        return getHeapBase(debughandle);
    }
    return 0;
}
static void finish_read(u8* out,size_t size,u64 pid,bool ok)
{
    ok=ok && readProcessCurrent(pid);
    detach();
    if(ok) response_bytes(out,size,false); else response_empty();
    memory_buffer_release(out,size);
}
static void peek_impl(ReadBase base,u64 offset,u64 size,bool split)
{
    if(!size || size>BOTBASE_RESPONSE_CAP || size-1>UINT64_MAX-offset) { response_empty(); return; }
    u8* out=memory_buffer_acquire(size);
    if(!out) { response_empty(); return; }
    u64 pid=0;
    if(!attachReadProcess(&pid)) { memory_buffer_release(out,size); response_empty(); return; }
    bool ok=true;
    if(base!=READ_ABSOLUTE) {
        u64 root=resolve_base(base,pid);
        if(!root || offset>UINT64_MAX-root || size-1>UINT64_MAX-(root+offset)) ok=false;
        else offset+=root;
    }
    if(ok) ok=read_chunks(out,offset,size,split);
    finish_read(out,size,pid,ok);
}
void peek(u64 offset,u64 size) { peek_impl(READ_ABSOLUTE,offset,size,false); }
void peekInfinite(u64 offset,u64 size) { peek_impl(READ_ABSOLUTE,offset,size,true); }
void peekRelative(ReadBase base,u64 offset,u64 size) { peek_impl(base,offset,size,true); }

void peekRelativeMulti(ReadBase base,u64* offsets,u64* sizes,u64 count)
{
    size_t total=0;
    if(!memory_plan_size(offsets,sizes,count,BOTBASE_RESPONSE_CAP,&total)) { response_empty(); return; }
    u8* out=memory_buffer_acquire(total);
    if(!out) { response_empty(); return; }
    u64 pid=0;
    if(!attachReadProcess(&pid)) { memory_buffer_release(out,total); response_empty(); return; }
    bool ok=true;
    if(base!=READ_ABSOLUTE) {
        u64 root=resolve_base(base,pid);
        if(!root) ok=false;
        for(size_t i=0;ok && i<count;i++) {
            if(offsets[i]>UINT64_MAX-root || (sizes[i] && sizes[i]-1>UINT64_MAX-(root+offsets[i]))) ok=false;
            else offsets[i]+=root;
        }
    }
    if(ok) ok=memory_plan_read(offsets,sizes,count,out,total,read_adapter,NULL);
    finish_read(out,total,pid,ok);
}
void peekMulti(u64* offsets,u64* sizes,u64 count) { peekRelativeMulti(READ_ABSOLUTE,offsets,sizes,count); }

void peekPointerBatch(const PointerReadRequest* requests,size_t count,bool reusePrefix)
{
    if(!requests || !count || count>40) { response_empty(); return; }
    u64 offsets[40]={0}, sizes[40];
    size_t total=0;
    for(size_t i=0;i<count;i++) {
        if(!requests[i].count || requests[i].count>64) { response_empty(); return; }
        sizes[i]=requests[i].size;
    }
    if(!memory_plan_size(offsets,sizes,count,BOTBASE_RESPONSE_CAP,&total)) { response_empty(); return; }
    u8* out=memory_buffer_acquire(total);
    if(!out) { response_empty(); return; }
    u64 pid=0;
    if(!attachReadProcess(&pid)) { memory_buffer_release(out,total); response_empty(); return; }
    u64 root=getMainNsoBase(pid);
    bool ok=root!=0;
    PointerPrefix prefix={0};
    for(size_t i=0;ok && i<count;i++) {
        uint64_t start=perf_now(), value=0;
        ok=memory_pointer_resolve(&prefix,reusePrefix,root,requests[i].jumps,requests[i].count,read_adapter,NULL,&value)
            && botbase_add_offset(value,requests[i].finalJump,&offsets[i]) && offsets[i]!=0;
        perf_record(PERF_POINTER,start,!ok);
    }
    if(ok) ok=memory_plan_read(offsets,sizes,count,out,total,read_adapter,NULL);
    finish_read(out,total,pid,ok);
}

Result readMem(u8* out, u64 offset, u64 size)
{
    uint64_t start = perf_now();
    Result rc = svcReadDebugProcessMemory(out, debughandle, offset, size);
    perf_record(PERF_READ, start, R_FAILED(rc));
    if (R_FAILED(rc) && debugResultCodes)
        printf("svcReadDebugProcessMemory: %d\n", rc);
    return rc;
}


/* The binary transport owns output storage. Never bind a global ResponseSink
 * or allocate a second full-size response. Same planner and process checks. */
static bool write_current(void* context){return process_session_current(context);}
static bool write_apply(void* context,uint64_t address,const uint8_t* data,size_t n)
{
    ProcessSession* process=context;
    return process_session_current(process)&&R_SUCCEEDED(svcWriteDebugProcessMemory(process->handle,data,address,n));
}
static bool binary_write(const Sbp2ReadPlan* p,uint8_t* out,size_t length)
{
    Sbp2WritePlan plan;
    if(!sbp2_write_plan(p->command,p->payload,p->payload_length,SBP2_MAX_PAYLOAD,&plan)||length!=8u+4u*plan.count)return false;
    ProcessSession process={0};
    if(!process_session_begin(&process)){
        memset(out,0,length);sw_put32(out,WRITE_IDENTITY_REJECTED);sw_put32(out+4,plan.count);return true;
    }
    bool ok=sbp2_write_execute(&plan,out,length,&process,process_session_identity,write_current,write_apply,process_session_read);
    process_session_end(&process);return ok;
}
bool sbp2_device_read(void* context,const Sbp2ReadPlan* p,uint8_t* out,size_t length)
{
    (void)context;
    if(!p || !out || length!=p->bytes) return false;
    if(p->command==SBP2_CMD_WRITE_MEMORY || p->command==SBP2_CMD_WRITE_BATCH)return binary_write(p,out,length);
    if(p->command==SBP2_CMD_GET_PERFORMANCE_METRICS)return perf_binary(out,length);
    if(p->command==SBP2_CMD_GET_DEVICE_IDENTITY) {
        extern bool sbp2_device_identity(uint8_t*,size_t);
        return sbp2_device_identity(out,length);
    }
    if(!p->count || p->count>SBP2_MAX_BATCH) return false;
    ProcessSession process={0};
    bool ok=process_session_begin(&process);
    u64 pid=process.pid;
    u64 offsets[SBP2_MAX_BATCH]={0}, sizes[SBP2_MAX_BATCH]={0};
    if(ok && (p->command==SBP2_CMD_READ_POINTER || p->command==SBP2_CMD_READ_POINTER_BATCH)) {
        u64 root=getMainNsoBase(pid);
        PointerPrefix prefix={0};
        ok=root!=0;
        for(uint32_t i=0;ok && i<p->count;i++) {
            Sbp2Pointer pointer;
            uint64_t value=0,start=perf_now();
            ok=sbp2_plan_pointer(p,i,&pointer) &&
                memory_pointer_resolve(&prefix,p->flags==1,root,pointer.jumps,pointer.count-1,process_session_read,&process,&value) &&
                botbase_add_offset(value,pointer.jumps[pointer.count-1],&offsets[i]) && offsets[i]!=0;
            if(ok) sizes[i]=pointer.length;
            perf_record(PERF_POINTER,start,!ok);
        }
    } else if(ok) {
        u64 root=0;
        if(p->base!=2) {
            root=p->base==0?getMainNsoBase(pid):getHeapBase(process.handle);
            ok=root!=0;
        }
        for(uint32_t i=0;ok && i<p->count;i++) {
            Sbp2Range range;
            ok=sbp2_plan_range(p,i,&range) && range.offset<=UINT64_MAX-root;
            if(ok) { offsets[i]=root+range.offset; sizes[i]=range.length; }
        }
    }
    if(ok) {
        size_t total=0;
        ok=memory_plan_size(offsets,sizes,p->count,length,&total) && total==length;
        if(ok && p->command>=SBP2_CMD_READ_MAIN && p->command<=SBP2_CMD_READ_ABSOLUTE)
        {
            for(u64 pos=0;ok && pos<sizes[0];){
                u64 n=sizes[0]-pos>MAX_LINE_LENGTH?MAX_LINE_LENGTH:sizes[0]-pos;
                ok=process_session_read(&process,offsets[0]+pos,out+pos,n);pos+=n;
            }
        }
        else if(ok) ok=memory_plan_read(offsets,sizes,p->count,out,length,process_session_read,&process);
        ok=ok && process_session_current(&process);
    }
    process_session_end(&process);
    return ok;
}
