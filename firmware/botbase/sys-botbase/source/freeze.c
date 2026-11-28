#include <string.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/socket.h>
#include <sys/errno.h>
#include <arpa/inet.h>
#include <unistd.h>
#include "freeze.h"

FreezeBlock* freezes;

void initFreezes(void)
{
    freezes = calloc(FREEZE_DIC_LENGTH, sizeof(FreezeBlock));
}

void freeFreezes(void)
{
    free(freezes);
    freezes = NULL;
}

int findAddrSlot(uint64_t addr)
{
    for (int i = 0; i < FREEZE_DIC_LENGTH; i++)
    {
        if (freezes[i].state && freezes[i].address == addr)
            return i;
    }

    return -1;
}

int findNextEmptySlot()
{
    for (int i = 0; i < FREEZE_DIC_LENGTH; ++i) if (!freezes[i].state) return i;
    return -1;
}

int addToFreezeMap(uint64_t addr, uint8_t* v_data, uint64_t v_size, uint64_t tid)
{
    // update slot if already exists
    int slot = findAddrSlot(addr);
    if (slot == -1)
        slot = findNextEmptySlot();
    else
        removeFromFreezeMap(addr);

    if (slot == -1) { free(v_data); return -1; }

    freezes[slot].address = addr;
    freezes[slot].vData = v_data;
    freezes[slot].size = v_size;
    freezes[slot].state = 1;
    freezes[slot].titleId = tid;

    return slot;
}

int removeFromFreezeMap(uint64_t addr)
{
    int slot = findAddrSlot(addr);
    if (slot == -1)
        return 0;
    freezes[slot].address = 0;
    freezes[slot].state = 0;
    free(freezes[slot].vData);
    freezes[slot].vData = NULL;
    return slot;
}

int getFreezeCount(bool print)
{
    int count = 0;
    for (int i = 0; i < FREEZE_DIC_LENGTH; i++)
    {
        if (freezes[i].state != 0)
            ++count;
    }
    if (print)
    {
        printf("%02X", count);
        printf("\n");
    }
    return count;
}

// returns 0 if there was nothing to clear
uint8_t clearFreezes(void)
{
    uint8_t clearedOne = 0;
    for (int i = 0; i < FREEZE_DIC_LENGTH; i++)
    {
        if (freezes[i].state != 0)
        {
            FreezeBlock* b=&freezes[i];
            b->address=0;
            b->state=0;
            free(b->vData);
            b->vData=NULL;
            clearedOne = 1;
        }
    }
    return clearedOne;
}

FreezeCycleResult freeze_apply_cycle(uint64_t heap,uint64_t title,FreezeWriteFn write,FreezeStopFn stop,void* context)
{
    FreezeCycleResult result={0};
    if(!freezes || !heap || !title || !write)return result;
    for(int i=0;i<FREEZE_DIC_LENGTH;i++){
        if(stop && stop(context))break;
        const FreezeBlock* b=&freezes[i];
        if(!b->state || b->titleId!=title || !b->vData || !b->size ||
           b->address>UINT64_MAX-heap || b->size>SIZE_MAX ||
           b->size-1>UINT64_MAX-(heap+b->address))continue;
        result.attempted++;
        if(write(context,heap+b->address,b->vData,(size_t)b->size))result.succeeded++;
    }
    return result;
}
