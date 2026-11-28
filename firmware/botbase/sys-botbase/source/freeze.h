#include <switch.h>
#include "freeze_table.h"

extern FreezeBlock* freezes;

void initFreezes(void);
void freeFreezes(void);
int findAddrSlot(u64 addr);
int findNextEmptySlot();
int addToFreezeMap(u64 addr, u8* v_data, u64 v_size, u64 tid);
int removeFromFreezeMap(u64 addr);
int getFreezeCount(bool print);
u8 clearFreezes(void);
