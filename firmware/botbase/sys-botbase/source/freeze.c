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

void freeze_reindex_live(void)
{
    active_count=slot_limit=0;
    if(!freezes)return;
    for(size_t i=0;i<FREEZE_DIC_LENGTH;i++)
        if(freezes[i].state){active_count++;slot_limit=i+1;}
}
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
/* Share the exact slot-order grouping policy with the experimental executor. */
static size_t batch_end(size_t first,uint64_t heap,uint64_t title,size_t cap,size_t* length)
{
    const FreezeBlock* b=&freezes[first];
    uint64_t start=heap+b->address;
    *length=(size_t)b->size;
    size_t end=first+1;
    while(end<slot_limit && *length<=cap && *length<=UINT64_MAX-start){
        const FreezeBlock* next=&freezes[end];
        if(!eligible(next,heap,title) || next->size>cap-*length ||
           heap+next->address!=start+*length)break;
        *length+=(size_t)next->size;
        end++;
    }
    return end;
}
FreezeBatchEstimate freeze_estimate_batches(uint64_t heap,uint64_t title,size_t cap)
{
    FreezeBatchEstimate r={0};
    if(!freezes || !heap || !title || !cap || cap>FREEZE_BATCH_CAP)return r;
    for(size_t i=0;i<slot_limit;){
        if(!eligible(&freezes[i],heap,title)){i++;continue;}
        size_t n=0,end=batch_end(i,heap,title,cap,&n);
        if(n>SIZE_MAX-r.bytes)return (FreezeBatchEstimate){0};
        r.groups++;r.eligible+=end-i;r.bytes+=n;i=end;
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

FreezeBatchResult freeze_apply_batches(uint64_t heap,uint64_t title,uint8_t* scratch,size_t cap,FreezeWriteFn write,FreezeStopFn stop,void* context)
{
    FreezeBatchResult r={0};
    if(!freezes || !heap || !title || !scratch || !cap || cap>FREEZE_BATCH_CAP || !write)return r;
    for(size_t i=0;i<slot_limit;){
        if(stop && stop(context)){r.stopped=true;break;}
        const FreezeBlock* b=&freezes[i];
        if(!eligible(b,heap,title)){i++;continue;}
        size_t n=0,end=batch_end(i,heap,title,cap,&n);
        const uint8_t* data=b->vData;
        if(end>i+1){
            size_t pos=0;
            for(size_t j=i;j<end;j++){
                memcpy(scratch+pos,freezes[j].vData,(size_t)freezes[j].size);
                pos+=(size_t)freezes[j].size;
            }
            data=scratch;
        }
        if(stop && stop(context)){r.stopped=true;break;}
        if(n>SIZE_MAX-r.bytes){r.stopped=true;break;}
        r.groups++;r.blocks+=end-i;r.bytes+=n;
        if(write(context,heap+b->address,data,n))r.confirmed+=end-i;
        else{
            /* A failed kernel write may have modified a prefix. Do not
             * replay the group or issue further writes in this cycle. */
            r.uncertain+=end-i;r.stopped=true;break;
        }
        i=end;
    }
    return r;
}
