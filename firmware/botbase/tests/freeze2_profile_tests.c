#include "../sys-botbase/source/freeze2_profile.h"
#include "../sys-botbase/source/sbp2_screen.h"
#include <assert.h>
#include <stdio.h>
int main(void){
    Freeze2Profile p=f2_profile("-write-freeze2",false,false);assert(p.enabled&&!p.hid&&!p.screen&&!p.rearm);
    p=f2_profile("-write-hid-freeze2-screen-rearm",true,false);assert(p.enabled&&p.hid&&p.screen&&p.rearm);
    assert(!f2_profile("-write-freeze2-rearm",false,false).enabled);
    assert(!f2_profile("-write-freeze2-screen",true,true).enabled);
    assert(!f2_profile("-write-freeze2-screen-junk",true,false).enabled);
    assert(!f2_profile("-write-freeze",true,false).enabled);
    assert(F2_RESPONSE_LIMIT<SBP2_SCREEN_CAP&&F2_SCREEN_RESPONSE_LIMIT>=SBP2_SCREEN_CAP);
    unsigned n=0;assert(!f2_rearm_next(&n,false,false));assert(!f2_rearm_next(&n,true,true));
    for(unsigned i=0;i<F2_REARM_LIMIT;i++)assert(f2_rearm_next(&n,true,false));
    assert(!f2_rearm_next(&n,true,false)&&n==3);
    puts("freeze2 profiles: explicit screen/rearm, no dual, bounded attempts passed");
}
