#include "process_session.h"
#include "runtime.h"
#include "performance_metrics.h"
#include <stdio.h>
bool debug_handle_open(Handle* handle,u64 pid)
{
    if(!handle || *handle || !pid) return false;
    Result rc=svcDebugActiveProcess(handle,pid);
    if(R_FAILED(rc)){*handle=0;return false;}
    return *handle!=0;
}
void debug_handle_close(Handle* handle)
{
    if(!handle)return;
    Handle old=*handle;
    *handle=0;
    if(old)svcCloseHandle(old);
}
Result debug_handle_read(Handle handle,void* output,u64 address,u64 size)
{
    uint64_t start=perf_now();
    Result rc=svcReadDebugProcessMemory(output,handle,address,size);
    perf_record(PERF_READ,start,R_FAILED(rc));
    return rc;
}
Result debug_handle_write(Handle handle,const void* data,u64 address,u64 size)
{
    return svcWriteDebugProcessMemory(handle,data,address,size);
}
bool process_session_current(const ProcessSession* s)
{
    return s && s->locked && s->handle && !atomic_load(&runtimeStopping) && readProcessCurrent(s->pid);
}
void process_session_end(ProcessSession* s)
{
    if(!s)return;
    if(s->handle){
        uint64_t start=perf_now();debug_handle_close(&s->handle);perf_record(PERF_DETACH,start,false);
    }
    s->pid=0;
    if(s->locked){s->locked=false;if(s->owns_mutex)mutexUnlock(&freezeMutex);}
    s->owns_mutex=false;
}
static bool begin_session(ProcessSession* s,bool acquire_mutex)
{
    if(!s || s->locked || s->handle || s->owns_mutex)return false;
    if(acquire_mutex)mutexLock(&freezeMutex);
    s->locked=true;s->owns_mutex=acquire_mutex;
    uint64_t start=perf_now();
    bool ok=!atomic_load(&runtimeStopping) && R_SUCCEEDED(pmdmntGetApplicationProcessId(&s->pid)) && s->pid;
    if(ok)ok=debug_handle_open(&s->handle,s->pid)&&process_session_current(s);
    perf_record(PERF_ATTACH,start,!ok);
    if(!ok)process_session_end(s);
    return ok;
}
bool process_session_begin(ProcessSession* s){return begin_session(s,true);}
bool process_session_begin_locked(ProcessSession* s){return begin_session(s,false);}
bool process_session_read(void* context,uint64_t address,void* out,size_t length)
{
    ProcessSession* s=context;
    if(!s || !s->locked || !s->handle || atomic_load(&runtimeStopping) || !out || !length || length-1>UINT64_MAX-address)return false;
    return R_SUCCEEDED(debug_handle_read(s->handle,out,address,length));
}

/* Legacy RC3 policy: stop before the next native read if the active PID
 * changed. The handle is still request-local; binary paths retain their
 * separately validated read policy. */
bool process_session_read_checked(void* context,uint64_t address,void* out,size_t length)
{
    return process_session_current(context) && process_session_read(context,address,out,length);
}
static uint64_t profile_elapsed(uint64_t start)
{
    uint64_t elapsed=perf_now()-start;
#ifdef __SWITCH__
    return armTicksToNs(elapsed);
#else
    return elapsed;
#endif
}
bool process_session_write_profiled(ProcessSession* s,uint64_t address,const uint8_t* data,size_t length,ProcessWriteProfile* p)
{
    uint64_t start=p?perf_now():0;
    bool valid=data && length && length-1<=UINT64_MAX-address && process_session_current(s);
    if(p){
        p->guard_checks++;p->guard_ns+=profile_elapsed(start);
        if(!valid)p->guard_rejected++;
    }
    if(!valid)return false;
    if(p){p->svc_calls++;p->bytes_attempted+=length;start=perf_now();}
    Result rc=debug_handle_write(s->handle,data,address,length);
    if(p){
        p->svc_ns+=profile_elapsed(start);
        if(R_FAILED(rc))p->svc_failed++;
        else p->bytes_svc_success+=length;
    }
    if(R_FAILED(rc) && debugResultCodes)printf("svcWriteDebugProcessMemory: %d\n",rc);
    return R_SUCCEEDED(rc);
}
bool process_session_write(void* context,uint64_t address,const uint8_t* data,size_t length)
{
    return process_session_write_profiled(context,address,data,length,NULL);
}
