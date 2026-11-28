#ifndef DEBUG_LIFECYCLE_BENCH_H
#define DEBUG_LIFECYCLE_BENCH_H
#include <stdint.h>
#include <stddef.h>
#include <stdbool.h>
typedef enum { DL_PID, DL_ATTACH, DL_VERIFY, DL_READ, DL_CLOSE, DL_TOTAL, DL_STAGE_COUNT } DlStage;
typedef struct { uint64_t calls, ticks, min, max, failures; } DlCounter;
typedef struct { DlCounter stage[DL_STAGE_COUNT]; uint64_t bytes, completed; } DlReport;
typedef struct {
    void* ctx;
    uint64_t (*now)(void*);
    bool (*pid)(void*,uint64_t*);
    bool (*attach)(void*,uint64_t,uint32_t*);
    bool (*read)(void*,uint32_t,uint64_t,void*,size_t);
    bool (*close)(void*,uint32_t);
} DlOps;
/* Caller provides an exclusive, authorized stable fixture. Scratch must be disjoint
 * from expected. No allocation, writes, auto retry, or persistent handle. */
bool dl_run(const DlOps*,uint64_t expected_pid,uint64_t address,const void* expected,
            void* scratch,size_t bytes,size_t reads,size_t batch,DlReport*);
/* Optional caller-owned sample storage, no allocation in measured operations.
 * Capacity is per stage, storage holds DL_STAGE_COUNT * capacity uint64_t values. */
#define DL_SAMPLE_CAP 1024u
typedef struct { uint64_t* storage; size_t capacity; size_t used[DL_STAGE_COUNT]; } DlSamples;
typedef struct { uint64_t p50,p95,p99; } DlQuantiles;
bool dl_run_sampled(const DlOps*,uint64_t expected_pid,uint64_t address,const void* expected,
            void* scratch,size_t bytes,size_t reads,size_t batch,DlReport*,DlSamples*);
bool dl_calibrate(const DlOps*,size_t count,uint64_t* values,size_t capacity,DlCounter*);
bool dl_quantiles(const uint64_t* values,size_t n,uint64_t* workspace,size_t capacity,DlQuantiles*);
#ifdef __SWITCH__
DlOps dl_switch_ops(void);
#endif
#endif
