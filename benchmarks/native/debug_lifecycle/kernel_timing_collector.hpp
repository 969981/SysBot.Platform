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
        uint64_t calibration_min=0,calibration_max=0,calibration_sum=0;
        uint32_t calibration_count=0,padding=0;
        Count stages[static_cast<unsigned>(Stage::Count)]{};
    };
    uint32_t magic=0x324C4844u; // DHL2, little endian
    uint32_t capacity=N;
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
        // After the timed operation and lock release; no automatic subtraction.
        for(unsigned j=0;j<8;j++){
            const uint64_t a=r.now(r.context),b=r.now(r.context),delta=b-a;
            if(!j||delta<s.calibration_min)s.calibration_min=delta;
            if(delta>s.calibration_max)s.calibration_max=delta;
            if(delta>UINT64_MAX-s.calibration_sum){s.calibration_count=0;break;}
            s.calibration_sum+=delta;++s.calibration_count;
        }
        for(unsigned j=0;j<static_cast<unsigned>(Stage::Count);j++)s.stages[j]=r.stages[j];
        __atomic_store_n(&s.ready,1u,__ATOMIC_RELEASE);
        return true;
    }
};
}

static_assert(sizeof(dhl::Count)==32);
static_assert(sizeof(dhl::Collector<128>::Slot)==368);
static_assert(offsetof(dhl::Collector<128>,slots)==16);
static_assert(sizeof(dhl::Collector<128>)==16+128*368);
