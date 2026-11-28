#ifndef BOTBASE_FREEZE_H
#define BOTBASE_FREEZE_H
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#define FREEZE_DIC_LENGTH 255
#define FREEZE_BATCH_CAP (64u*1024u)

typedef struct {
    char state;
    uint64_t address;
    uint8_t* vData;
    uint64_t size;
    uint64_t titleId;
} FreezeBlock;

extern FreezeBlock* freezes;

void initFreezes(void);
void freeFreezes(void);
int findAddrSlot(uint64_t addr);
int findNextEmptySlot();
int addToFreezeMap(uint64_t addr, uint8_t* v_data, uint64_t v_size, uint64_t tid);
int removeFromFreezeMap(uint64_t addr);
int getFreezeCount(bool print);
uint8_t clearFreezes(void);

/* Caller serializes map access. Preserve original slot order, title filtering,
 * heap-relative addressing and continue-on-failed-write policy. */
typedef bool (*FreezeWriteFn)(void* context,uint64_t address,const uint8_t* data,size_t length);
typedef bool (*FreezeStopFn)(void* context);
typedef struct { size_t attempted, succeeded; } FreezeCycleResult;
typedef struct { size_t eligible, groups, bytes; } FreezeBatchEstimate;
/* Estimate only: never writes, reorders, or changes legacy failure semantics. */
FreezeBatchEstimate freeze_estimate_batches(uint64_t heap,uint64_t title,size_t cap);
FreezeCycleResult freeze_apply_cycle(uint64_t heap,uint64_t title,FreezeWriteFn write,FreezeStopFn stop,void* context);
/* Experimental executor, not used by the production worker. Scratch is
 * caller-owned and never exceeds FREEZE_BATCH_CAP. No retry of uncertain writes. */
typedef struct { size_t groups,blocks,confirmed,uncertain,bytes; bool stopped; } FreezeBatchResult;
FreezeBatchResult freeze_apply_batches(uint64_t heap,uint64_t title,uint8_t* scratch,size_t cap,FreezeWriteFn write,FreezeStopFn stop,void* context);
#endif
