#define _POSIX_C_SOURCE 200809L
#include "performance_metrics.h"
#include <stdatomic.h>
#include <inttypes.h>
#include <stdio.h>
#ifdef __SWITCH__
#include <switch.h>
#else
#include <time.h>
#endif

static _Atomic uint64_t counts[PERF_COUNT], elapsed[PERF_COUNT], failures;
uint64_t perf_now(void)
{
#ifdef __SWITCH__
    return armGetSystemTick();
#else
    struct timespec ts;
    if (clock_gettime(CLOCK_MONOTONIC, &ts)) return 0;
    return (uint64_t)ts.tv_sec * UINT64_C(1000000000) + (uint64_t)ts.tv_nsec;
#endif
}
void perf_record(PerfStage stage, uint64_t start, bool failed)
{
    if ((unsigned)stage >= PERF_COUNT) return;
    uint64_t duration = perf_now() - start;
#ifdef __SWITCH__
    duration = armTicksToNs(duration);
#endif
    atomic_fetch_add_explicit(&counts[stage], 1, memory_order_relaxed);
    atomic_fetch_add_explicit(&elapsed[stage], duration, memory_order_relaxed);
    if (failed) atomic_fetch_add_explicit(&failures, 1, memory_order_relaxed);
}
/* Bounded schema: M1 + seven count/ns pairs + failure events, 242 ASCII
 * characters plus NUL/LF. Atomic individual counters; not a global barrier. */
bool perf_format(char* out, size_t cap)
{
    if (!out || cap < 243) return false;
    out[0]='M'; out[1]='1';
    size_t pos=2;
    for (unsigned i=0;i<PERF_COUNT;i++) {
        int n=snprintf(out+pos,cap-pos,"%016" PRIx64 "%016" PRIx64,
            atomic_load_explicit(&counts[i],memory_order_relaxed),
            atomic_load_explicit(&elapsed[i],memory_order_relaxed));
        if(n!=32) return false;
        pos+=32;
    }
    return snprintf(out+pos,cap-pos,"%016" PRIx64,
        atomic_load_explicit(&failures,memory_order_relaxed))==16;
}

static void perf_put64(uint8_t* out,uint64_t n)
{
    for(unsigned i=0;i<8;i++)out[i]=(uint8_t)(n>>(8*i));
}
bool perf_binary(uint8_t* out,size_t size)
{
    if(!out || size!=120)return false;
    for(unsigned i=0;i<PERF_COUNT;i++) {
        perf_put64(out+16*i,atomic_load_explicit(&counts[i],memory_order_relaxed));
        perf_put64(out+16*i+8,atomic_load_explicit(&elapsed[i],memory_order_relaxed));
    }
    perf_put64(out+112,atomic_load_explicit(&failures,memory_order_relaxed));
    return true;
}
