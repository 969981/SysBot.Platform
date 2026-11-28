#ifndef FREEZE_WORKER_METRICS_H
#define FREEZE_WORKER_METRICS_H
#include <stdint.h>
#include <stdbool.h>
#include <stddef.h>
#define FREEZE_METRICS_SIZE 144u
typedef struct {
    uint64_t cycles,failed,bytes,write_calls,verify_calls,total_ns,max_ns,last_ns;
    uint64_t active_bytes,staging_bytes,peak_payload,verified_generation,current_generation;
    uint64_t last_error,alloc_failures,active_count,staging_count,mode;
} FreezeWorkerMetrics;
void fwm_record(FreezeWorkerMetrics* m,uint64_t ns,uint64_t bytes,uint64_t writes,uint64_t reads,bool ok,uint64_t error,uint64_t verified);
void fwm_payload(FreezeWorkerMetrics* m,uint64_t active,uint64_t staging,uint64_t ac,uint64_t sc);
bool fwm_encode(const FreezeWorkerMetrics* m,uint8_t* out,size_t size);
#endif
