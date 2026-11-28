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

/* Buffer the entire bounded read before emitting a response. A failed
 * later chunk must not produce an apparently successful partial HEX line. */
void peek(u64 offset, u64 size)
{
    if (size > BOTBASE_RESPONSE_CAP || (size && size - 1 > UINT64_MAX - offset)) { response_empty(); return; }
    if (!size) { response_empty(); return; }
    u8* out = malloc(size);
    if (!out) { response_empty(); return; }
    if (!attach()) { free(out); response_empty(); return; }
    Result rc = readMem(out, offset, size);
    detach();
    if (R_FAILED(rc)) response_empty();
    else response_bytes(out, size, false);
    free(out);
}

void peekInfinite(u64 offset, u64 size)
{
    if (size > BOTBASE_RESPONSE_CAP || (size && size - 1 > UINT64_MAX - offset)) { response_empty(); return; }
    if (!size) { response_empty(); return; }
    u8* out = malloc(size);
    if (!out) { response_empty(); return; }
    if (!attach()) { free(out); response_empty(); return; }
    bool ok = true;
    for (u64 pos = 0; pos < size;) {
        u64 n = size - pos > MAX_LINE_LENGTH ? MAX_LINE_LENGTH : size - pos;
        if (R_FAILED(readMem(out + pos, offset + pos, n))) { ok = false; break; }
        pos += n;
    }
    detach();
    if (ok) response_bytes(out, size, false);
    else response_empty();
    free(out);
}

void peekMulti(u64* offset, u64* size, u64 count)
{
    u64 total = 0;
    for (u64 i = 0; i < count; ++i) {
        if (size[i] > BOTBASE_RESPONSE_CAP - total ||
            (size[i] && size[i] - 1 > UINT64_MAX - offset[i])) { response_empty(); return; }
        total += size[i];
    }
    if (!total) { response_empty(); return; }
    u8* out = malloc(total);
    if (!out) { response_empty(); return; }
    if (!attach()) { free(out); response_empty(); return; }
    bool ok = true;
    u64 pos = 0;
    for (u64 i = 0; i < count; ++i) {
        if (size[i] && R_FAILED(readMem(out + pos, offset[i], size[i]))) { ok = false; break; }
        pos += size[i];
    }
    detach();
    if (ok) response_bytes(out, total, false);
    else response_empty();
    free(out);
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

