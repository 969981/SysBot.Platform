#ifndef BOTBASE_FREEZE_LOCK_PROFILE_H
#define BOTBASE_FREEZE_LOCK_PROFILE_H
#include <stdbool.h>
#include <stdint.h>
#include <string.h>
typedef struct {uint64_t calls,wait_ns,hold_ns,max_wait_ns,max_hold_ns;} FreezeLockCounters;
typedef struct {FreezeLockCounters read,other;} FreezeLockProfile;
/* Match the same leading separators as parseArgs; only typed read commands.
 * Pointer address-only queries, screenshot and other dispatch are separate. */
static inline bool freeze_lock_is_read(const char* line)
{
    if(!line)return false;
    line+=strspn(line," \r\n");
    size_t n=strcspn(line," \r\n");
    const char* names[]={"peek","peekMulti","peekAbsolute","peekAbsoluteMulti","peekMain","peekMainMulti","pointerPeek","pointerPeekMulti"};
    for(size_t i=0;i<sizeof(names)/sizeof(names[0]);i++)
        if(strlen(names[i])==n&&!memcmp(line,names[i],n))return true;
    return false;
}
static inline void freeze_lock_record(FreezeLockProfile* p,bool read,uint64_t wait,uint64_t hold)
{
    FreezeLockCounters* c=read?&p->read:&p->other;
    c->calls++;c->wait_ns+=wait;c->hold_ns+=hold;
    if(wait>c->max_wait_ns)c->max_wait_ns=wait;
    if(hold>c->max_hold_ns)c->max_hold_ns=hold;
}
#endif
