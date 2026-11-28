#include "freeze_lock_profile.h"
#include <assert.h>
#include <stdio.h>
int main(void)
{
    const char* reads[]={"peek 0 1","peekMulti 0 1","peekAbsolute 0 1","peekAbsoluteMulti 0 1","peekMain 0 1","peekMainMulti 0 1","pointerPeek 1 0"," \r\n pointerPeekMulti 1 0\r\n"};
    for(size_t i=0;i<sizeof(reads)/sizeof(reads[0]);i++)assert(freeze_lock_is_read(reads[i]));
    const char* others[]={NULL,"","peekMainX 0 1","pointerPoke 0x00 0","pixelPeek","configure freezeProfileStats 1","pointerAll 0","peekMain\t0 1"};
    for(size_t i=0;i<sizeof(others)/sizeof(others[0]);i++)assert(!freeze_lock_is_read(others[i]));
    FreezeLockProfile p={0};
    freeze_lock_record(&p,true,12,50);freeze_lock_record(&p,true,5,70);
    freeze_lock_record(&p,false,100,200);
    assert(p.read.calls==2&&p.read.wait_ns==17&&p.read.hold_ns==120&&p.read.max_wait_ns==12&&p.read.max_hold_ns==70);
    assert(p.other.calls==1&&p.other.wait_ns==100&&p.other.hold_ns==200&&p.other.max_wait_ns==100&&p.other.max_hold_ns==200);
    puts("Freeze lock command classes and exact counters verified.");
}
