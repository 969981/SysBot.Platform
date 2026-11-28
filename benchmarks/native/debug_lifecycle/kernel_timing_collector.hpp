#pragma once
#include "kernel_timing_core.hpp"

namespace dhl {
/* One-shot, bounded, concurrent append-only collector. Readers are offline or
 * quiescent; acquire ready before observing an immutable slot. No reset. */
template<unsigned N> struct Collector {
    static_assert(N>0);
    struct Slot {
        uint32_t ready=0;
        uint32_t success=0;
        uint64_t total=0;
        Count stages[static_cast<unsigned>(Stage::Count)]{};
    };
    uint32_t reserved=0;
    uint32_t overflow=0;
    Slot slots[N]{};
    bool publish(const Request& r){
        if(!r.enabled||!r.finished||r.invalid)return false;
        uint32_t i=__atomic_load_n(&reserved,__ATOMIC_RELAXED);
        do {
            if(i>=N){__atomic_store_n(&overflow,1u,__ATOMIC_RELAXED);return false;}
        } while(!__atomic_compare_exchange_n(&reserved,&i,i+1,true,__ATOMIC_RELAXED,__ATOMIC_RELAXED));
        Slot& s=slots[i];
        s.total=r.total;s.success=r.success?1u:0u;
        for(unsigned j=0;j<static_cast<unsigned>(Stage::Count);j++)s.stages[j]=r.stages[j];
        __atomic_store_n(&s.ready,1u,__ATOMIC_RELEASE);
        return true;
    }
};
}
