#ifndef BOTBASE_FREEZE_PAUSE_POLICY_H
#define BOTBASE_FREEZE_PAUSE_POLICY_H
#include <stdbool.h>
/* Caller serializes every transition. No timer, automatic release, owner token,
 * or claim of scene identity. Default policy preserves legacy behavior. */
typedef struct {bool enabled,latched;} FreezePausePolicy;
static inline bool freeze_pause_configure(FreezePausePolicy* p,bool enable,bool currently_paused)
{
    if(!enable && p->latched)return false;
    p->enabled=enable;
    if(enable && currently_paused)p->latched=true;
    return true;
}
static inline void freeze_pause_explicit(FreezePausePolicy* p)
{
    if(p->enabled)p->latched=true;
}
static inline bool freeze_pause_resume(FreezePausePolicy* p,bool batch_fault)
{
    if(batch_fault)return false;
    p->latched=false;
    return true;
}
static inline bool freeze_pause_held(const FreezePausePolicy* p){return p->enabled&&p->latched;}
#endif
