#define _POSIX_C_SOURCE 200809L
#include "dispatcher.h"
#include "response.h"
#include "wire.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

static uint8_t output[32768];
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
    static uint8_t input[8193];
    for (size_t i=0;i<sizeof(input);++i) input[i]=(uint8_t)i;
    for (int lower=0;lower<=1;++lower) {
        response_bind((ResponseSink){false,capture,NULL}); output_size=0; writes=0;
        response_bytes(input,sizeof(input),lower!=0);
        assert(response_unbind() && output_size==2*sizeof(input)+1 && writes==4);
        const char* alphabet=lower?"0123456789abcdef":"0123456789ABCDEF";
        for(size_t i=0;i<sizeof(input);++i) {
            assert(output[2*i]==(uint8_t)alphabet[input[i]>>4]);
            assert(output[2*i+1]==(uint8_t)alphabet[input[i]&15]);
        }
        assert(output[output_size-1]=='\n');
    }
    puts("55 registry entries and isolated TCP/USB response sinks passed");
    return 0;
}
