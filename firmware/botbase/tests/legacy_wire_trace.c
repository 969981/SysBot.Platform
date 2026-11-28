/* Deterministic host trace: real dispatcher/response/wire, simulated handlers.
 * The identical harness is compiled against baseline and candidate. No Switch IO. */
#include "dispatcher.h"
#include "response.h"
#include "wire.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>
static bool binary;
static const char* called;
static bool capture(void* context,const void* data,size_t size)
{
    (void)context;
    if(binary) {
        uint8_t h[4];
        assert(botbase_response_header(size,h));
        for(size_t i=0;i<sizeof(h);++i) printf("%02X",h[i]);
    }
    const uint8_t* p=data;
    for(size_t i=0;i<size;++i) printf("%02X",p[i]);
    return true;
}
#define BOTBASE_COMMAND(name,domain,reply) int command_##name(int argc,char** argv){ (void)argc;(void)argv;called=#name;return 0; }
#include "command_registry.def"
#undef BOTBASE_COMMAND
static void bind(bool usb,const char* name)
{
    binary=usb;
    printf("%s/%s:",usb?"usb":"tcp",name);
    response_bind((ResponseSink){usb,capture,NULL});
}
static void end(void) { assert(response_unbind()); puts(""); }
static void dispatch(bool usb,const char* name,int expects)
{
    char* argv[]={(char*)name};
    bind(usb,name);
    called=NULL;
    assert(argmain(1,argv)==0 && called && !strcmp(called,name));
    assert(botbase_expects_reply(name)==(expects!=0));
    end();
}
int main(void)
{
    static uint8_t data[8193];
    for(size_t i=0;i<sizeof(data);++i)data[i]=(uint8_t)i;
    for(int mode=0;mode<2;++mode) {
        bool usb=mode!=0;
#define BOTBASE_COMMAND(name,domain,reply) dispatch(usb,#name,reply);
#include "command_registry.def"
#undef BOTBASE_COMMAND
        bind(usb,"empty");response_empty();end();
        bind(usb,"hex64");response_hex64(UINT64_C(0x0123456789ABCDEF));end();
        bind(usb,"i32");response_i32(-1234567);end();
        bind(usb,"u32");response_u32(UINT32_C(4294967295));end();
        bind(usb,"bool");response_bool(true);end();
        bind(usb,"freeze_count");response_freeze_count(17);end();
        bind(usb,"text_fixed");response_text_fixed("2.5",4);end();
        bind(usb,"text");response_text("hello");end();
        bind(usb,"clock_status");response_clock_status(513);end();
        bind(usb,"clock_time");response_clock_time(INT64_C(-123456789));end();
        for(size_t n=0;n<=sizeof(data);n=n==0?1:n==1?15:n==15?16:n==16?17:n==17?255:n==255?256:n==256?257:n==257?4095:n==4095?4096:n==4096?4097:n==4097?8193:8194) {
            printf("len=%zu\n",n);
            bind(usb,"bytes_upper");response_bytes(data,n,false);end();
            bind(usb,"bytes_lower");response_bytes(data,n,true);end();
        }
    }
    return 0;
}
