#ifndef BOTBASE_MEMORY_PLAN_H
#define BOTBASE_MEMORY_PLAN_H
#include <stdbool.h>
#include <stdint.h>
#include <stddef.h>
#define MEMORY_POOL_CAP (64u * 1024u)
#define MEMORY_MERGE_CAP (64u * 1024u)
#define MEMORY_POINTER_DEPTH 64u
typedef bool (*MemoryReadFn)(void* context, uint64_t address, void* output, size_t length);
typedef struct { int64_t jumps[MEMORY_POINTER_DEPTH]; uint64_t values[MEMORY_POINTER_DEPTH]; size_t count; uint64_t root; } PointerPrefix;
bool memory_plan_size(const uint64_t* offsets, const uint64_t* sizes, size_t count, size_t cap, size_t* total);
bool memory_plan_read(const uint64_t* offsets, const uint64_t* sizes, size_t count, void* output, size_t capacity, MemoryReadFn read, void* context);
bool memory_pointer_resolve(PointerPrefix* cache, bool reuse, uint64_t root, const int64_t* jumps, size_t count, MemoryReadFn read, void* context, uint64_t* result);
void* memory_buffer_acquire(size_t size);
void memory_buffer_release(void* buffer, size_t size);
#endif
