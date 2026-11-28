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

static u64 followMainPointerCore(s64* jumps, size_t count)
{
    if (!jumps || !count || count > 64) return 0;
    MetaData meta = getMetaData();
    uint64_t offset = meta.main_nso_base;
    if (!offset) return 0;
    if (!attach()) return 0;
    for (size_t i = 0; i < count; ++i)
    {
        uint64_t address;
        if (!botbase_add_offset(offset, jumps[i], &address) ||
            !address || address > UINT64_MAX - 7 ||
            R_FAILED(readMem((u8*)&offset, address, sizeof(offset))) || !offset)
        {
            offset = 0;
            break;
        }
    }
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
