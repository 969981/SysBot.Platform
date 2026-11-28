// SPDX-License-Identifier: GPL-2.0-only
#pragma once
#include <mesosphere/dhl_kernel_timing_core.hpp>
#include <mesosphere/dhl_kernel_timing_collector.hpp>
namespace ams::kern::dhl_probe {
    using ::dhl::Stage;
    inline uint64_t Tick(void*) { return static_cast<uint64_t>(KHardwareTimer::GetTick()); }
    inline ::dhl::Collector<128> g_dhl_read_collector{};
    inline ::dhl::Collector<128> g_dhl_write_collector{};
    struct Profile {
        ::dhl::Request timing;
        bool matched=false;
        bool write;
        explicit Profile(bool on,bool is_write=false):timing(Tick,nullptr,on),write(is_write){}
        void Finish(bool ok){
            if(timing.enabled&&matched&&timing.finish(ok)){
                auto& collector=write?g_dhl_write_collector:g_dhl_read_collector;
                collector.publish(timing);
            }
        }
    };
    class LockTimer {
        Profile* profile;
        Stage stage;
        uint64_t start;
    public:
        LockTimer(Profile* p,Stage s):profile(p),stage(s),start(p?Tick(nullptr):0){}
        void Stop(){
            if(!profile)return;
            auto& c=profile->timing.stages[static_cast<unsigned>(stage)];
            const uint64_t duration=Tick(nullptr)-start;
            if(c.calls==UINT64_MAX||duration>UINT64_MAX-c.ticks)profile->timing.invalid=true;
            else {++c.calls;c.ticks+=duration;}
            profile=nullptr;
        }
    };
    template<typename F> auto ResultCall(Profile* p,Stage s,uint64_t bytes,F f) {
        if(!p)return f();
        ::dhl::Scope scope(p->timing,s,bytes);
        auto result=f();
        if(R_SUCCEEDED(result))scope.complete();
        return result;
    }
    template<typename F> bool BoolCall(Profile* p,Stage s,uint64_t bytes,F f) {
        if(!p)return f();
        ::dhl::Scope scope(p->timing,s,bytes);
        bool result=f();
        if(result)scope.complete();
        return result;
    }
}
