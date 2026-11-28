/* Execute production memory/pointer handlers, context, read planner and codecs.
 * Fake only the libnx process/handle/IO boundary and legacy parser helpers. */
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "commands.h"
#include "util.h"
#include "response.h"
#include "legacy_read_context.h"
#include "wire.h"
Handle debughandle=0;
bool debugResultCodes=false;
static u64 pid=1, main_address=0x1000,heap_address=0x2000;
static unsigned attaches,detaches,reads,writes,switch_after_read;
static u64 last_address;
static unsigned module_calls;
static bool switch_on_module, fail_attach;
static u8 output[256]; static size_t emitted;
void detach(void) { if(debughandle) ++detaches; debughandle=0; }
Result pmdmntGetApplicationProcessId(u64* out) { *out=pid; return 0; }
Result svcDebugActiveProcess(Handle* out,u64 p) { ++attaches; if(fail_attach) return 1; *out=(Handle)p; return 0; }
Result ldrDmntGetProcessModuleInfo(u64 p,LoaderModuleInfo* m,size_t max,s32* n)
{ assert(p==1 && max==2); ++module_calls; m[0].base_address=main_address; *n=1; if(switch_on_module)pid=2; return 0; }
u64 getHeapBase(Handle h) { assert(h==1); return heap_address; }
Result svcReadDebugProcessMemory(void* data,Handle h,u64 address,u64 size)
{
    assert(h==1 && pid==1); ++reads; last_address=address;
    if(size==8 && address==0x1010) { u64 ptr=0x3000; memcpy(data,&ptr,8); }
    else memset(data,0xAB,size);
    if(switch_after_read==reads)pid=2;
    return 0;
}
Result svcWriteDebugProcessMemory(Handle h,const void* data,u64 address,u64 size)
{ assert(h==1 && pid==1 && data && size); ++writes; last_address=address; return 0; }
u64 parseStringToInt(char* a) { return strtoull(a,NULL,0); }
s64 parseStringToSignedLong(char* a) { return strtoll(a,NULL,0); }
u8* parseStringToByteBuffer(char* a,u64* size) { (void)a; *size=1; u8* p=malloc(1); if(p)*p=0x5A; return p; }
int command_peekMain(int,char**); int command_pokeMain(int,char**);
int command_peekAbsoluteMulti(int,char**); int command_pointerPoke(int,char**); int command_pointerPeek(int,char**);
static bool capture(void* ctx,const void* data,size_t size) { (void)ctx; assert(size<=sizeof(output)-emitted); if(size) memcpy(output+emitted,data,size); emitted+=size; return true; }
static void reset(bool binary)
{
    pid=1;main_address=0x1000;heap_address=0x2000;
    attaches=detaches=reads=writes=switch_after_read=module_calls=0;
    last_address=0;switch_on_module=fail_attach=false;emitted=0;
    assert(!debughandle);
    response_bind((ResponseSink){binary,capture,NULL});
}
static void end(void) { assert(response_unbind()); assert(!debughandle); }
static void empty(bool binary) { assert(response_emitted()); if(binary) assert(emitted==0); else assert(emitted==1 && output[0]=='\n'); }
int main(void)
{
    for(int mode=0;mode<2;++mode) {
        bool binary=mode!=0;
        char* peek[]={"peekMain","0x20","2"};
        char* poke[]={"pokeMain","0x20","0x5A"};
        char* ptr[]={"pointerPoke","0x5A","16","4"};
        char* pread[]={"pointerPeek","2","16","4"};
        char* multi[]={"peekAbsoluteMulti","0x1000","2","0x1002","2"};
        reset(binary); command_peekMain(3,peek);
        assert(attaches==1 && detaches==1 && reads==1 && last_address==0x1020);
        assert(emitted==(binary?2:5)); end();
        reset(binary); command_pokeMain(3,poke);
        assert(attaches==1 && detaches==1 && writes==1 && last_address==0x1020 && emitted==0 && !response_emitted()); end();
        reset(binary); switch_on_module=true; command_pokeMain(3,poke);
        assert(attaches==1 && detaches==1 && writes==0 && emitted==0); end();
        reset(binary); switch_on_module=true; command_peekMain(3,peek);
        assert(reads==0); empty(binary); end();
        reset(binary); main_address=UINT64_MAX-15; command_pokeMain(3,poke);
        assert(writes==0 && emitted==0); end();
        reset(binary); main_address=UINT64_MAX-15; command_peekMain(3,peek);
        assert(reads==0); empty(binary); end();
        reset(binary); command_pointerPoke(4,ptr);
        assert(attaches==1 && detaches==1 && reads==1 && writes==1 && last_address==0x3004 && emitted==0); end();
        reset(binary); switch_after_read=1; command_pointerPoke(4,ptr);
        assert(attaches==1 && detaches==1 && reads==1 && writes==0 && emitted==0); end();
        reset(binary); command_pointerPeek(4,pread);
        assert(attaches==1 && detaches==1 && reads==2 && last_address==0x3004 && emitted==(binary?2:5)); end();
        reset(binary); switch_after_read=2; command_pointerPeek(4,pread);
        assert(reads==2); empty(binary); end();
        reset(binary); command_peekAbsoluteMulti(5,multi);
        assert(attaches==1 && detaches==1 && reads==(BOTBASE_MERGE_READS?1:2) && emitted==(binary?4:9)); end();
        reset(binary); switch_after_read=1; command_peekAbsoluteMulti(5,multi);
        assert(reads==1); empty(binary); end();
        reset(binary); fail_attach=true; command_pokeMain(3,poke);
        assert(attaches==1 && detaches==0 && writes==0 && emitted==0); end();
    }
    puts("Native access handlers: 24 cases passed; TCP/USB response sink, simulated process boundary.");
    return 0;
}
