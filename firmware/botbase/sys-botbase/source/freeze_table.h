#ifndef BOTBASE_FREEZE_TABLE_H
#define BOTBASE_FREEZE_TABLE_H
#include <stdint.h>
#define FREEZE_DIC_LENGTH 255
/* Shared portable layout: legacy worker and V2 candidate use the same table. */
typedef struct {
    char state;
    uint64_t address;
    uint8_t* vData;
    uint64_t size;
    uint64_t titleId;
} FreezeBlock;
#endif
