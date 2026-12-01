#include "freeze_pause_policy.h"
#include <assert.h>
#include <stdio.h>
/* Policy tests: no libnx or game scene observations. */
int main(void)
{
    FreezePausePolicy p={0};
    freeze_pause_explicit(&p);
    assert(!freeze_pause_held(&p)); /* compatibility default */
    assert(freeze_pause_configure(&p,true,false)&&!freeze_pause_held(&p));
    freeze_pause_explicit(&p);freeze_pause_explicit(&p);
    assert(freeze_pause_held(&p));
    assert(!freeze_pause_configure(&p,false,true)&&freeze_pause_held(&p));
    assert(!freeze_pause_resume(&p,true)&&freeze_pause_held(&p)); /* batch fault */
    assert(freeze_pause_configure(&p,true,true)&&freeze_pause_held(&p));
    assert(freeze_pause_resume(&p,false)&&!freeze_pause_held(&p)); /* explicit only */
    assert(freeze_pause_configure(&p,false,false)&&!p.enabled&&!p.latched);
    assert(freeze_pause_configure(&p,true,true)&&freeze_pause_held(&p)); /* already paused */
    assert(freeze_pause_resume(&p,false));
    assert(freeze_pause_configure(&p,false,false));
    puts("Freeze sticky pause policy: default compatibility, explicit hold, fault rejection and disable guard verified.");
}
