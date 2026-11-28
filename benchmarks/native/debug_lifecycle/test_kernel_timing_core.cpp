#include "kernel_timing_core.hpp"
#include <cassert>
#include <cstdio>
using namespace dhl;
struct ClockState{uint64_t ticks=0,calls=0;};
static uint64_t tick(void* c){auto&t=*static_cast<ClockState*>(c);t.calls++;return t.ticks;}
static bool early(Request&r,ClockState&t){Scope s(r,Stage::ReadCopy,344);t.ticks+=7;return false;}
int main(){
    ClockState t;Request r(tick,&t,true);
    {Scope s(r,Stage::DebugLock);t.ticks+=3;s.complete();}
    {Scope s(r,Stage::ReadCache,344);t.ticks+=5;s.complete();}
    assert(!early(r,t));t.ticks+=2;assert(r.finish(false)&&r.total==17&&!r.success);
    assert(r.stages[static_cast<unsigned>(Stage::ReadCopy)].failed==1);
    assert(r.stages[static_cast<unsigned>(Stage::ReadCopy)].attempted_bytes==344);
    assert(r.stages[static_cast<unsigned>(Stage::ReadCache)].ticks==5);
    auto calls=t.calls;Request off(tick,&t,false);
    {Scope s(off,Stage::ReadCache,8);s.complete();}
    assert(off.finish(true)&&t.calls==calls&&off.total==0);
    Request overlap(tick,&t,true);
    {Scope a(overlap,Stage::ReadCache);{Scope b(overlap,Stage::ReadCopy);b.complete();}a.complete();}
    assert(!overlap.finish(true));
    Request premature(tick,&t,true);
    {Scope a(premature,Stage::ReadCache);assert(!premature.finish(true));a.complete();}
    assert(!premature.finish(true));
    Request overflow(tick,&t,true);
    {Scope a(overflow,Stage::ReadCopy,UINT64_MAX);a.complete();}
    {Scope a(overflow,Stage::ReadCopy,1);a.complete();}
    assert(!overflow.finish(true));
    std::puts("kernel timing prototype: leaf timing, early return, disabled, overlap, premature finish, overflow passed");
}
