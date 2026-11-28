#define _POSIX_C_SOURCE 200809L
#include "dispatcher.h"
#include "response.h"
#include "performance_metrics.h"
#include "wire.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

static uint8_t output[20000];
static size_t output_size;
static int writes;
static bool fail_write;
static const char* called;
static bool capture(void* context,const void* data,size_t size)
{
    (void)context;
    ++writes;
    if(fail_write) return false;
    assert(output_size+size<=sizeof(output));
    if(size) memcpy(output+output_size,data,size);
    output_size+=size;
    return true;
}

/* Link the real registry, dispatcher and response code against host handlers.
 * This verifies dispatch and encoding, not libnx game/device behavior. */
static int mock(const char* name, int argc)
{
    called = name;
    if (strcmp(name, "getTitleID") == 0 && argc == 1) response_hex64(UINT64_C(0x0100000000000001));
    return 0;
}
#define BOTBASE_COMMAND(name, domain, reply) int command_##name(int argc, char** argv) { (void)argv; return mock(#name, argc); }
#include "command_registry.def"
#undef BOTBASE_COMMAND

static void check_dispatch(const char* name, int expects)
{
    char* argv[] = {(char*)name};
    writes = 0;
    output_size = 0;
    response_bind((ResponseSink){true,capture,NULL});
    called = NULL;
    assert(argmain(1, argv) == 0);
    assert(called && strcmp(called, name) == 0);
    assert(botbase_expects_reply(name) == (expects != 0));
    assert(writes == expects);
    assert(response_unbind());
}
int main(void)
{
#define BOTBASE_COMMAND(name, domain, reply) check_dispatch(#name, reply);
#include "command_registry.def"
#undef BOTBASE_COMMAND
    char* unknown[]={"invalidCommand"};
    response_bind((ResponseSink){true,capture,NULL}); writes=0; output_size=0; called=NULL;
    assert(argmain(1,unknown)==0 && !called && writes==0);
    char* title[]={"getTitleID"};
    assert(argmain(1,title)==0 && writes==1 && output_size==8);
    assert(output[0]==1 && output[7]==1);
    response_begin(); writes=0; output_size=0;
    response_freeze_count(10);
    assert(response_emitted() && writes==1 && output_size==4 && output[0]==10);
    response_begin(); writes=0; output_size=0;
    response_clock_status(0);
    assert(writes==1 && output_size==2 && output[0]==0);
    response_begin(); writes=0; output_size=0;
    response_text_fixed("2.5",4);
    assert(writes==1 && output_size==4 && memcmp(output,"2.5",4)==0);
    assert(response_unbind());

    response_bind((ResponseSink){false,capture,NULL}); output_size=0; writes=0;
    argmain(1,title);
    char* bad[]={"peek"}; argmain(1,bad);
    char* mutation[]={"poke"}; argmain(1,mutation);
    response_begin(); response_freeze_count(10);
    assert(response_unbind());
    const char* expected="0100000000000001\n\n0A\n";
    assert(output_size==strlen(expected) && memcmp(output,expected,output_size)==0);
    response_bind((ResponseSink){false,capture,NULL}); output_size=0; writes=0;
    response_begin(); response_bool(true); response_bool(false);
    assert(response_failed() && !response_unbind());
    response_bind((ResponseSink){false,capture,NULL}); output_size=0; writes=0; fail_write=true;
    response_begin(); response_bytes("abc",3,false);
    assert(writes==1 && response_failed() && !response_unbind());
    fail_write=false;
    response_bind((ResponseSink){true,capture,NULL}); output_size=0; writes=0;
    response_begin(); response_bool(true);
    assert(writes==1 && output_size==1 && output[0]==1 && response_unbind());
    uint8_t data[9000];
    for(size_t i=0;i<sizeof(data);i++) data[i]=(uint8_t)i;
    response_bind((ResponseSink){false,capture,NULL}); output_size=0; writes=0;
    response_begin(); response_bytes(data,sizeof(data),false);
    assert(response_unbind() && output_size==sizeof(data)*2+1 && writes==4);
    const char* alphabet="0123456789ABCDEF";
    for(size_t i=0;i<sizeof(data);i++) {
        assert(output[i*2]==(uint8_t)alphabet[data[i]>>4]);
        assert(output[i*2+1]==(uint8_t)alphabet[data[i]&15]);
    }
    assert(output[output_size-1]=='\n');
    for(size_t n=0;n<=65;n++) {
        response_bind((ResponseSink){false,capture,NULL});output_size=0;writes=0;
        response_bytes(data+1,n,true);
        assert(response_unbind() && output_size==2*n+1);
        const char* lower="0123456789abcdef";
        for(size_t i=0;i<n;i++){
            assert(output[2*i]==(uint8_t)lower[data[i+1]>>4]);
            assert(output[2*i+1]==(uint8_t)lower[data[i+1]&15]);
        }
    }
    /* Fixed legacy wire fixtures. The C sink tests encoding/framing only;
     * original DLL against physical hardware remains a separate gate. */
    response_bind((ResponseSink){false,capture,NULL}); output_size=0; writes=0;
    response_text("2.5"); response_begin();
    response_hex64(UINT64_C(0x123456789ABCDEF0)); response_begin();
    response_hex64(0); response_begin();
    const uint8_t fixture[]={0x00,0xAB,0xFF};
    response_bytes(fixture,sizeof(fixture),false); response_begin();
    response_empty();
    const char* wire_fixture="2.5\n123456789ABCDEF0\n0000000000000000\n00ABFF\n\n";
    assert(response_unbind() && output_size==strlen(wire_fixture) && !memcmp(output,wire_fixture,output_size));
    response_bind((ResponseSink){true,capture,NULL}); output_size=0; writes=0;
    response_hex64(UINT64_C(0x123456789ABCDEF0)); response_begin();
    response_bytes(fixture,sizeof(fixture),false);
    const uint8_t usb_fixture[]={0xF0,0xDE,0xBC,0x9A,0x78,0x56,0x34,0x12,0x00,0xAB,0xFF};
    assert(response_unbind() && output_size==sizeof(usb_fixture) && !memcmp(output,usb_fixture,output_size));
    /* Final LF coalescing changes only sink call boundaries, never bytes. */
    response_set_tcp_coalesce(true);
    const size_t sizes[]={0,1,4095,4096,4097,8192,9000};
    for(size_t k=0;k<sizeof(sizes)/sizeof(sizes[0]);k++){
        size_t n=sizes[k];
        for(int lower=0;lower<2;lower++){
            response_bind((ResponseSink){false,capture,NULL});output_size=0;writes=0;
            response_bytes(data,n,lower!=0);
            assert(response_unbind() && output_size==n*2+1 && writes==(int)(n?(n+4095)/4096:1));
            const char* digits=lower?"0123456789abcdef":"0123456789ABCDEF";
            for(size_t i=0;i<n;i++){
                assert(output[2*i]==(uint8_t)digits[data[i]>>4] && output[2*i+1]==(uint8_t)digits[data[i]&15]);
            }
            assert(output[n*2]=='\n');
        }
    }
    response_bind((ResponseSink){false,capture,NULL});output_size=0;writes=0;
    response_freeze_count(10);
    assert(response_unbind() && writes==1 && output_size==3 && !memcmp(output,"0A\n",3));
    response_bind((ResponseSink){false,capture,NULL});output_size=0;writes=0;
    response_empty();
    assert(response_unbind() && writes==1 && output_size==1 && output[0]=='\n');
    response_bind((ResponseSink){true,capture,NULL});output_size=0;writes=0;
    response_bytes(data,4097,false);
    assert(response_unbind() && writes==1 && output_size==4097 && !memcmp(output,data,4097));
    response_bind((ResponseSink){false,capture,NULL});output_size=0;writes=0;fail_write=true;
    response_bytes(data,9000,false);
    assert(!response_unbind() && writes==1);
    fail_write=false;response_set_tcp_coalesce(false);
    char metrics[243];
    perf_record(PERF_READ,perf_now(),true);
    assert(!perf_format(metrics,242));
    assert(perf_format(metrics,sizeof(metrics)));
    assert(strlen(metrics)==242 && !strncmp(metrics,"M1",2));
    assert(!strncmp(metrics+2+3*32,"0000000000000001",16));
    puts("56 registry entries, metrics and isolated TCP/USB response sinks passed");
    return 0;
}
