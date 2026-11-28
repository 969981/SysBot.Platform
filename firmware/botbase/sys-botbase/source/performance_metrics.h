#ifndef BOTBASE_PERFORMANCE_METRICS_H
#define BOTBASE_PERFORMANCE_METRICS_H
#include <stdint.h>
#include <stddef.h>
#include <stdbool.h>
typedef enum { PERF_DISPATCH, PERF_ATTACH, PERF_DETACH, PERF_READ, PERF_POINTER, PERF_ENCODE, PERF_SINK, PERF_COUNT } PerfStage;
uint64_t perf_now(void);
void perf_record(PerfStage stage, uint64_t start, bool failed);
bool perf_format(char* out, size_t capacity);
bool perf_binary(uint8_t* out,size_t size);
#endif
