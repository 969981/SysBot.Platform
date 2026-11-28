#include "kernel_timing_collector.hpp"
#include <cassert>
#include <thread>
#include <cstdio>
using namespace dhl;
static uint64_t tick(void* x){return ++*static_cast<uint64_t*>(x);}
int main(int argc,char** argv){
    Collector<128> c;
    uint64_t t=0;
    Request disabled(tick,&t,false);assert(disabled.finish(true)&&!c.publish(disabled));
    Request unfinished(tick,&t,true);assert(!c.publish(unfinished));
    auto run=[&](){
        uint64_t local=0;
        for(int i=0;i<100;i++){
            Request r(tick,&local,true);
            {Scope s(r,Stage::ReadCopy,344);s.complete();s.stop();}
            assert(r.finish(true));c.publish(r);
        }
    };
    std::thread a(run),b(run);a.join();b.join();
    assert(c.reserved==128&&c.overflow==1);
    for(auto& s:c.slots){
        assert(__atomic_load_n(&s.ready,__ATOMIC_ACQUIRE)==1&&s.success==1);
        assert(s.calibration_count==8&&s.calibration_min==1&&s.calibration_max==1&&s.calibration_sum==8);
        assert(s.stages[static_cast<unsigned>(Stage::ReadCopy)].calls==1);
        assert(s.stages[static_cast<unsigned>(Stage::ReadCopy)].attempted_bytes==344);
    }
    if(argc==2){
        FILE*f=std::fopen(argv[1],"wb");assert(f);
        assert(std::fwrite(&c,sizeof c,1,f)==1);
        assert(std::fclose(f)==0);
    }
    std::puts("bounded collector: concurrent publication, no overwrite, disabled and unfinished rejected; calibration verified");
}
