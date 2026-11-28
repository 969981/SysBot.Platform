#include "performance_metrics.h"
#include "memory_plan.h"
#include "process_session.h"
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



void reverseArray(u8* arr, int start, int end)
{
    int temp;
    while (start < end)
    {
        temp = arr[start];
        arr[start] = arr[end];
        arr[end] = temp;
        start++;
        end--;
    }
}

static bool resolve_pointer(ProcessSession* process,s64* jumps,size_t count,uint64_t* result)
{
    u64 root=getMainNsoBase(process->pid);
    PointerPrefix prefix={0};
    return memory_pointer_resolve(&prefix,false,root,jumps,count,process_session_read_checked,process,result);
}
static u64 followMainPointerCore(s64* jumps, size_t count)
{
    if(!jumps || !count || count>64)return 0;
    ProcessSession process={0};
    if(!process_session_begin_locked(&process))return 0;
    uint64_t result=0;
    if(!resolve_pointer(&process,jumps,count,&result) || !process_session_current(&process))result=0;
    process_session_end(&process);
    return result;
}
void pokeMainPointer(s64* jumps,size_t count,s64 finalJump,u64 size,u8* val)
{
    if(!jumps || !count || count>64 || !val || !size || size>BOTBASE_RESPONSE_CAP)return;
    ProcessSession process={0};
    if(!process_session_begin_locked(&process))return;
    uint64_t result=0,start=perf_now();
    bool ok=resolve_pointer(&process,jumps,count,&result) &&
        botbase_add_offset(result,finalJump,&result) && result!=0;
    perf_record(PERF_POINTER,start,!ok);
    if(ok)(void)process_session_write(&process,result,val,(size_t)size);
    process_session_end(&process);
}

u64 followMainPointer(s64* jumps, size_t count)
{
    uint64_t start=perf_now();
    u64 result=followMainPointerCore(jumps,count);
    perf_record(PERF_POINTER,start,result==0);
    return result;
}

/* Resolve pointer and relative heap in the same PID/handle session. */
void queryMainPointer(s64* jumps,size_t count,s64 finalJump,bool addFinal,bool relative)
{
    uint64_t result=0,start=perf_now();
    bool empty=false,ok=false;
    ProcessSession process={0};
    if(process_session_begin_locked(&process)){
        ok=resolve_pointer(&process,jumps,count,&result);
        if(ok && addFinal && !botbase_add_offset(result,finalJump,&result)){
            ok=false;empty=relative;
        }
        if(ok && relative){
            u64 heap=getHeapBase(process.handle);
            if(!heap || result<heap){ok=false;empty=true;}
            else result-=heap;
        }
        if(!process_session_current(&process)){ok=false;empty=relative;}
        process_session_end(&process);
    }
    perf_record(PERF_POINTER,start,!ok);
    if(empty)response_empty();else response_hex64(ok?result:0);
}
