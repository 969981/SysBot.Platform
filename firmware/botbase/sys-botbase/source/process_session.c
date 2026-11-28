#include "process_session.h"
#include "runtime.h"
#include "performance_metrics.h"
bool process_session_current(const ProcessSession* s)
{
    return s && s->locked && s->handle && !atomic_load(&runtimeStopping) && readProcessCurrent(s->pid);
}
void process_session_end(ProcessSession* s)
{
    if(!s)return;
    if(s->handle){
        uint64_t start=perf_now();svcCloseHandle(s->handle);perf_record(PERF_DETACH,start,false);
        s->handle=0;
    }
    s->pid=0;
    if(s->locked){s->locked=false;mutexUnlock(&freezeMutex);}
}
bool process_session_begin(ProcessSession* s)
{
    if(!s || s->locked || s->handle)return false;
    mutexLock(&freezeMutex);s->locked=true;
    uint64_t start=perf_now();
    bool ok=!atomic_load(&runtimeStopping) && R_SUCCEEDED(pmdmntGetApplicationProcessId(&s->pid)) && s->pid;
    if(ok){
        Result rc=svcDebugActiveProcess(&s->handle,s->pid);
        if(R_FAILED(rc)){s->handle=0;ok=false;}
        else ok=process_session_current(s);
    }
    perf_record(PERF_ATTACH,start,!ok);
    if(!ok)process_session_end(s);
    return ok;
}
bool process_session_read(void* context,uint64_t address,void* out,size_t length)
{
    ProcessSession* s=context;
    if(!s || !s->locked || !s->handle || atomic_load(&runtimeStopping) || !out || !length || length-1>UINT64_MAX-address)return false;
    uint64_t start=perf_now();
    bool ok=R_SUCCEEDED(svcReadDebugProcessMemory(out,s->handle,address,length));
    perf_record(PERF_READ,start,!ok);return ok;
}
