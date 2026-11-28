#include "performance_metrics.h"
#include "memory_plan.h"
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

static bool legacy_pointer_read(void* context,uint64_t address,void* output,size_t size)
{
    (void)context;
    return R_SUCCEEDED(readMem(output,address,size));
}
static u64 followMainPointerCore(s64* jumps, size_t count)
{
    if (!jumps || !count || count > 64) return 0;
    MetaData meta = getMetaData();
    uint64_t offset = meta.main_nso_base;
    if (!offset) return 0;
    if (!attach()) return 0;
    PointerPrefix prefix={0};
    uint64_t result=0;
    if(!memory_pointer_resolve(&prefix,false,offset,jumps,count,legacy_pointer_read,NULL,&result))
        result=0;
    offset=result;
    detach();
    return offset;
}

u64 followMainPointer(s64* jumps, size_t count)
{
    uint64_t start=perf_now();
    u64 result=followMainPointerCore(jumps,count);
    perf_record(PERF_POINTER,start,result==0);
    return result;
}
