#pragma once
#include <stdint.h>
#include <stddef.h>

namespace dhl {
/* Request-local research prototype. Not a Mesosphere patch. No I/O, allocation,
 * shared lock, hardware register or target memory access. Clock injected by caller. */
enum class Stage : unsigned { DebugLock, QueryInfo, PageLock, StateCheck, Traversal, ReadCache, ReadCopy, WriteCopy, WriteCache, ICache, Count };
struct Count { uint64_t calls=0,ticks=0,failed=0,attempted_bytes=0; };
using Clock=uint64_t(*)(void*);
struct Request {
    Clock now;void* context;
    Count stages[static_cast<unsigned>(Stage::Count)]{};
    uint64_t start=0,total=0;
    bool enabled,active=false,invalid=false,finished=false,success=false;
    Request(Clock clock,void* ctx,bool on):now(clock),context(ctx),enabled(on&&clock!=nullptr) {
        if(enabled)start=now(context);
    }
    Request(const Request&)=delete;Request& operator=(const Request&)=delete;
    bool finish(bool ok){
        if(finished||active){invalid=true;return false;}
        finished=true;success=ok;
        if(enabled)total=now(context)-start;
        uint64_t sum=0;
        for(const auto& c:stages){
            if(c.ticks>UINT64_MAX-sum){invalid=true;break;}
            sum+=c.ticks;
        }
        if(sum>total)invalid=true;
        return !invalid;
    }
};
class Scope {
    Request* req=nullptr;Stage stage;uint64_t begin=0,bytes;bool succeeded=false;
public:
    Scope(Request& r,Stage s,uint64_t n=0):stage(s),bytes(n){
        if(!r.enabled)return;
        if(r.active||r.finished||static_cast<unsigned>(s)>=static_cast<unsigned>(Stage::Count)){r.invalid=true;return;}
        req=&r;r.active=true;begin=r.now(r.context);
    }
    Scope(const Scope&)=delete;Scope& operator=(const Scope&)=delete;
    void complete(){succeeded=true;}
    void stop(){
        if(!req)return;
        auto&r=*req;uint64_t elapsed=r.now(r.context)-begin;
        auto&c=r.stages[static_cast<unsigned>(stage)];
        if(c.calls==UINT64_MAX||elapsed>UINT64_MAX-c.ticks||bytes>UINT64_MAX-c.attempted_bytes||
           (!succeeded&&c.failed==UINT64_MAX)){r.invalid=true;}
        else{c.calls++;c.ticks+=elapsed;c.attempted_bytes+=bytes;if(!succeeded)c.failed++;}
        r.active=false;req=nullptr;
    }
    ~Scope(){stop();}
};
}
