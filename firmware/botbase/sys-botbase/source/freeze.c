#include <string.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/socket.h>
#include <sys/errno.h>
#include <arpa/inet.h>
#include <unistd.h>
#include <switch.h>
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

int findAddrSlot(u64 addr)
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

int addToFreezeMap(u64 addr, u8* v_data, u64 v_size, u64 tid)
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

int removeFromFreezeMap(u64 addr)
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
u8 clearFreezes(void)
{
    u8 clearedOne = 0;
    for (int i = 0; i < FREEZE_DIC_LENGTH; i++)
    {
        if (freezes[i].state != 0)
        {
            removeFromFreezeMap(freezes[i].address);
            clearedOne = 1;
        }
    }
    return clearedOne;
}
