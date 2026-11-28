#include <string.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/socket.h>
#include <sys/errno.h>
#include <arpa/inet.h>
#include <unistd.h>
#include "freeze.h"

FreezeBlock* freezes;
/* Protected by the caller's existing freezeMutex; all map mutations are here. */
static size_t active_count,slot_limit;

void initFreezes(void)
{
    freezes = calloc(FREEZE_DIC_LENGTH, sizeof(FreezeBlock));
    active_count=slot_limit=0;
}

void freeFreezes(void)
{
    if(freezes)clearFreezes();
    free(freezes);
    freezes = NULL;
    active_count=slot_limit=0;
}

int findAddrSlot(uint64_t addr)
{
    for (size_t i = 0; i < slot_limit; i++)
    {
        if (freezes[i].state && freezes[i].address == addr)
            return i;
    }

    return -1;
}

int findNextEmptySlot()
{
    if(!freezes || active_count==FREEZE_DIC_LENGTH)return -1;
    for (size_t i = 0; i < slot_limit; ++i) if (!freezes[i].state) return (int)i;
    if(slot_limit<FREEZE_DIC_LENGTH)return (int)slot_limit;
    return -1;
}

int addToFreezeMap(uint64_t addr, uint8_t* v_data, uint64_t v_size, uint64_t tid)
{
    if(!freezes || !v_data || !v_size){free(v_data);return -1;}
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
    active_count++;
    if((size_t)slot>=slot_limit)slot_limit=(size_t)slot+1;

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
    active_count--;
    while(slot_limit && !freezes[slot_limit-1].state)slot_limit--;
    return slot;
}

int getFreezeCount(bool print)
{
    int count = (int)active_count;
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
    for (size_t i = 0; i < slot_limit; i++)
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
    active_count=slot_limit=0;
    return clearedOne;
}

static bool eligible(const FreezeBlock* b,uint64_t heap,uint64_t title)
{
    return b->state && b->titleId==title && b->vData && b->size &&
        b->address<=UINT64_MAX-heap && b->size<=SIZE_MAX &&
        b->size-1<=UINT64_MAX-(heap+b->address);
}
FreezeBatchEstimate freeze_estimate_batches(uint64_t heap,uint64_t title,size_t cap)
{
    FreezeBatchEstimate r={0};
    if(!freezes || !heap || !title || !cap || cap>FREEZE_BATCH_CAP)return r;
    size_t span=0;
    uint64_t start=0;
    for(size_t i=0;i<slot_limit;i++){
        const FreezeBlock* b=&freezes[i];
        if(!eligible(b,heap,title)){span=0;continue;}
        size_t n=(size_t)b->size;
        uint64_t addr=heap+b->address;
        if(n>SIZE_MAX-r.bytes)return (FreezeBatchEstimate){0};
        r.eligible++;r.bytes+=n;
        if(!span || span>cap || n>cap-span || span>UINT64_MAX-start || addr!=start+span){
            r.groups++;start=addr;span=n;
        }else span+=n;
    }
    return r;
}

FreezeCycleResult freeze_apply_cycle(uint64_t heap,uint64_t title,FreezeWriteFn write,FreezeStopFn stop,void* context)
{
    FreezeCycleResult result={0};
    if(!freezes || !heap || !title || !write)return result;
    for(size_t i=0;i<slot_limit;i++){
        if(stop && stop(context))break;
        const FreezeBlock* b=&freezes[i];
        if(!eligible(b,heap,title))continue;
        result.attempted++;
        if(write(context,heap+b->address,b->vData,(size_t)b->size))result.succeeded++;
    }
    return result;
}
