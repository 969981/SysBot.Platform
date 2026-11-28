#include "freeze.h"
#include <assert.h>
#include <stdlib.h>
#include <stdio.h>
typedef struct {size_t calls,stop_after;uint64_t addresses[8];uint8_t bytes[8];} Fake;
static uint8_t* value(uint8_t x)
{
    uint8_t* p=malloc(1);
    assert(p);
    *p=x;
    return p;
}
static bool write_fake(void* context,uint64_t address,const uint8_t* data,size_t size)
{
    Fake* f=context;
    assert(size==1 && f->calls<8);
    size_t i=f->calls++;
    f->addresses[i]=address;f->bytes[i]=*data;
    return i!=1;
}
static bool stop_fake(void* context)
{
    Fake* f=context;
    return f->stop_after && f->calls>=f->stop_after;
}
int main(void)
{
    initFreezes();assert(freezes && getFreezeCount(false)==0);
    assert(addToFreezeMap(4,value(1),1,7)==0);
    assert(addToFreezeMap(2,value(2),1,7)==1);
    assert(addToFreezeMap(4,value(3),1,7)==0);
    assert(addToFreezeMap(8,value(4),1,9)==2);
    assert(addToFreezeMap(UINT64_MAX,value(5),1,7)==3);
    assert(addToFreezeMap(6,value(6),1,7)==4);
    assert(getFreezeCount(false)==5);
    Fake f={0};FreezeCycleResult r=freeze_apply_cycle(100,7,write_fake,stop_fake,&f);
    assert(r.attempted==3 && r.succeeded==2 && f.calls==3);
    assert(f.addresses[0]==104 && f.addresses[1]==102 && f.addresses[2]==106);
    assert(f.bytes[0]==3 && f.bytes[1]==2 && f.bytes[2]==6);
    f=(Fake){.stop_after=1};r=freeze_apply_cycle(100,7,write_fake,stop_fake,&f);
    assert(r.attempted==1 && r.succeeded==1);
    assert(removeFromFreezeMap(2)==1 && getFreezeCount(false)==4);
    assert(clearFreezes()==1 && getFreezeCount(false)==0 && clearFreezes()==0);
    for(size_t i=0;i<FREEZE_DIC_LENGTH;i++)assert(addToFreezeMap(i,value(1),1,7)==(int)i);
    assert(addToFreezeMap(1000,value(1),1,7)==-1);
    assert(getFreezeCount(false)==FREEZE_DIC_LENGTH);
    assert(clearFreezes()==1 && getFreezeCount(false)==0);
    freeFreezes();
    puts("Freeze map and ordered cycle tests passed");
    return 0;
}
