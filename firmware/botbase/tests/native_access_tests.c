/* Execute production memory/pointer handlers, context, read planner and codecs.
 * Fake only the libnx process/handle/IO boundary and legacy parser helpers. */
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "commands.h"
#include "util.h"
#include "response.h"
#include "process_session.h"
#include "runtime.h"
#include "wire.h"
#include "memory_arguments.h"
Handle debughandle=0;
bool debugResultCodes=false;
Mutex freezeMutex;
atomic_bool runtimeStopping=false;
static u64 pid=1, main_address=0x1000,heap_address=0x2000;
static unsigned attaches,detaches,reads,writes,switch_after_read;
static u64 last_address;
static u8 written[16]; static size_t written_size;
static unsigned module_calls;
static bool switch_on_module, fail_attach, fail_write;
static u8 output[256]; static size_t emitted;
Result svcCloseHandle(Handle h){assert(h==1);++detaches;return 0;}
void mutexLock(Mutex* m){assert(*m==0);*m=1;}
void mutexUnlock(Mutex* m){assert(*m==1);*m=0;}
bool readProcessCurrent(u64 expected){return pid==expected;}
bool process_session_identity(void* c,uint8_t* out,size_t n){(void)c;(void)out;(void)n;return false;}
bool sbp2_device_identity(uint8_t* out,size_t n){(void)out;(void)n;return false;}
Result pmdmntGetApplicationProcessId(u64* out) { *out=pid; return 0; }
Result svcDebugActiveProcess(Handle* out,u64 p) { ++attaches; if(fail_attach) return 1; *out=(Handle)p; return 0; }
Result ldrDmntGetProcessModuleInfo(u64 p,LoaderModuleInfo* m,size_t max,s32* n)
{ assert(p==1 && max==2); ++module_calls; m[0].base_address=main_address; *n=1; if(switch_on_module)pid=2; return 0; }
u64 getMainNsoBase(u64 p){LoaderModuleInfo m[2];s32 n;return R_SUCCEEDED(ldrDmntGetProcessModuleInfo(p,m,2,&n))?m[0].base_address:0;}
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
{ assert(h==1 && pid==1 && data && size); ++writes; last_address=address; written_size=size; assert(size<=sizeof(written)); memcpy(written,data,size); return fail_write?1:0; }
u64 parseStringToInt(char* a) { return strtoull(a,NULL,0); }
s64 parseStringToSignedLong(char* a) { return strtoll(a,NULL,0); }
u8* parseStringToByteBuffer(char* a,u64* size) { (void)a; *size=1; u8* p=malloc(1); if(p)*p=0x5A; return p; }
int command_peekMain(int,char**); int command_pokeMain(int,char**);
int command_peekAbsoluteMulti(int,char**); int command_pointerPoke(int,char**); int command_pointerPeek(int,char**); int command_pointerRelative(int,char**);
static bool capture(void* ctx,const void* data,size_t size) { (void)ctx; assert(size<=sizeof(output)-emitted); if(size) memcpy(output+emitted,data,size); emitted+=size; return true; }
static void reset(bool binary)
{
    pid=1;main_address=0x1000;heap_address=0x2000;
    attaches=detaches=reads=writes=switch_after_read=module_calls=0;
    last_address=0;written_size=0;switch_on_module=fail_attach=fail_write=false;emitted=0;
    assert(!debughandle);
    response_bind((ResponseSink){binary,capture,NULL});
}
static void end(void) { assert(response_unbind()); assert(!debughandle); }
static void empty(bool binary) { assert(response_emitted()); if(binary) assert(emitted==0); else assert(emitted==1 && output[0]=='\n'); }
int main(void)
{
    u64 unsigned_value=0; s64 signed_value=0;
    assert(memory_unsigned("18446744073709551615",&unsigned_value) && unsigned_value==UINT64_MAX);
    assert(memory_unsigned("0xFFFFFFFFFFFFFFFF",&unsigned_value) && unsigned_value==UINT64_MAX);
    assert(memory_unsigned("0010",&unsigned_value) && unsigned_value==10);
    assert(!memory_unsigned("18446744073709551616",&unsigned_value));
    assert(!memory_unsigned("-1",&unsigned_value));
    assert(!memory_unsigned("0x",&unsigned_value));
    assert(!memory_unsigned("1junk",&unsigned_value));
    assert(memory_signed("-9223372036854775808",&signed_value) && signed_value==INT64_MIN);
    assert(memory_signed("-0x8000000000000000",&signed_value) && signed_value==INT64_MIN);
    assert(memory_signed("+0x7fffffffffffffff",&signed_value) && signed_value==INT64_MAX);
    assert(!memory_signed("9223372036854775808",&signed_value));
    assert(!memory_signed("-9223372036854775809",&signed_value));
    assert(!memory_signed("1junk",&signed_value));
    /* Exact profiled syscall count must exclude rejected guards. */
    ProcessSession session={0};ProcessWriteProfile profile={0};u8 value=0x5A;
    reset(false);
    assert(process_session_begin(&session));
    assert(process_session_write_profiled(&session,0x2000,&value,1,&profile));
    fail_write=true;
    assert(!process_session_write_profiled(&session,0x2000,&value,1,&profile));
    assert(!process_session_write_profiled(&session,UINT64_MAX,&value,2,&profile));
    pid=2;
    assert(!process_session_write_profiled(&session,0x2000,&value,1,&profile));
    assert(profile.guard_checks==4 && profile.guard_rejected==2 && profile.svc_calls==2 &&
        profile.svc_failed==1 && profile.bytes_attempted==2 && profile.bytes_svc_success==1 && writes==2);
    process_session_end(&session);end();
    assert(attaches==1 && detaches==1);
    puts("Freeze write profile: native attempts exclude guard rejection; failure and bytes verified.");
    for(int mode=0;mode<2;++mode) {
        bool binary=mode!=0;
        char* peek[]={"peekMain","0x20","2"};
        char* poke[]={"pokeMain","0x20","0x5A"};
        char* ptr[]={"pointerPoke","0x5A","16","4"};
        char* pread[]={"pointerPeek","2","16","4"};
        char* relative[]={"pointerRelative","16","4"};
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
        reset(binary); command_pointerRelative(3,relative);
        assert(attaches==1 && detaches==1 && reads==1 && emitted==(binary?8:17)); end();
        reset(binary); switch_after_read=1; command_pointerRelative(3,relative);
        assert(attaches==1 && detaches==1 && reads==1); empty(binary); end();
        reset(binary); command_pointerPeek(4,pread);
        assert(attaches==1 && detaches==1 && reads==2 && last_address==0x3004 && emitted==(binary?2:5)); end();
        reset(binary); switch_after_read=2; command_pointerPeek(4,pread);
        assert(reads==2); empty(binary); end();
        reset(binary); command_peekAbsoluteMulti(5,multi);
        assert(attaches==1 && detaches==1 && reads==1 && emitted==(binary?4:9)); end();
        reset(binary); switch_after_read=1; command_peekAbsoluteMulti(5,multi);
        assert(reads==1); empty(binary); end();
        reset(binary); fail_attach=true; command_pokeMain(3,poke);
        assert(attaches==1 && detaches==0 && writes==0 && emitted==0); end();
        const char* invalid[]={"0x","-1","18446744073709551616","0x10000000000000000","12junk"};
        for(size_t i=0;i<sizeof(invalid)/sizeof(*invalid);++i) {
            char* bad[]={"pokeMain",(char*)invalid[i],"0x5A"};
            reset(binary); command_pokeMain(3,bad); assert(!attaches && !writes && !response_emitted()); end();
            char* badread[]={"peekMain",(char*)invalid[i],"2"};
            reset(binary); command_peekMain(3,badread); assert(!attaches && !reads); empty(binary); end();
        }
        char* badhex[]={"pokeMain","32","0x5G"};
        reset(binary); command_pokeMain(3,badhex); assert(!attaches && !writes); end();
        char* badptr[]={"pointerPoke","0x5A","16oops","4"};
        reset(binary); command_pointerPoke(4,badptr); assert(!attaches && !writes); end();
        char* decimal[]={"pokeMain","32","12345"};
        reset(binary); command_pokeMain(3,decimal); assert(writes==1 && written_size==3 && written[0]==1 && written[1]==23 && written[2]==45); end();
        char* oddhex[]={"pokeMain","0x20","0xaBc"};
        reset(binary); command_pokeMain(3,oddhex); assert(writes==1 && written_size==2 && written[0]==0x0A && written[1]==0xBC); end();
    }
    puts("Unified native access handlers: RC3 parser, memory and PID-transition cases; TCP/USB response sink, simulated process boundary.");
    return 0;
}
