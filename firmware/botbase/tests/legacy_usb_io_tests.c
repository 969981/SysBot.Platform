#include "legacy_usb_io.h"
#include "response.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>

typedef struct {
    uint8_t header[4];
    const char* input;
    size_t in_size,reads,writes,first,second;
    size_t short_read,short_write;
    uint8_t output[8196];
    size_t used;
} Fake;
static size_t read_fake(void* context,void* p,size_t n)
{
    Fake* f=context;
    size_t call=++f->reads;
    if(f->short_read==call)return n? n-1:0;
    if(call==1){assert(n==4);if(!f->input)return 0;memcpy(p,f->header,4);return 4;}
    assert(call==2 && n==f->in_size);
    memcpy(p,f->input,n);return n;
}
static size_t write_fake(void* context,const void* p,size_t n)
{
    Fake* f=context;
    size_t call=++f->writes;
    if(call==1)f->first=n;else if(call==2)f->second=n;
    if(f->short_write==call)return n? n-1:0;
    assert(n<=sizeof(f->output)-f->used);
    memcpy(f->output+f->used,p,n);f->used+=n;
    return n;
}
static LegacyUsbIo setup(Fake* f,const char* command)
{
    memset(f,0,sizeof(*f));f->input=command;
    if(command){
        f->in_size=strlen(command);assert(f->in_size+2<=UINT32_MAX);
        uint32_t n=(uint32_t)f->in_size+2;
        for(unsigned i=0;i<4;i++)f->header[i]=(uint8_t)(n>>(8*i));
    }
    return (LegacyUsbIo){.read=read_fake,.write=write_fake,.context=f};
}
static bool sink(void* context,const void* data,size_t n){return legacy_usb_send(context,data,n);}
int main(void)
{
    static char line[BOTBASE_LINE_CAP];
    Fake f;size_t n=0;LegacyUsbIo io=setup(&f,"peekMain 0x10 4096");
    assert(legacy_usb_receive(&io,line,&n)==LEGACY_USB_READY);
    assert(n==strlen(f.input) && !strcmp(line,"peekMain 0x10 4096\r\n"));
    assert(io.frames==1 && io.read_calls==2);
    uint8_t data[4096];for(size_t i=0;i<sizeof(data);i++)data[i]=(uint8_t)i;
    response_bind((ResponseSink){.binary=true,.write=sink,.context=&io});
    response_bytes(data,sizeof(data),false);assert(response_unbind());
    assert(f.writes==2 && f.first==4 && f.second==4096 && f.used==4100);
    assert(f.output[0]==0 && f.output[1]==16 && !f.output[2] && !f.output[3]);
    assert(!memcmp(f.output+4,data,4096));
    io=setup(&f,"freezeCount");
    response_bind((ResponseSink){.binary=true,.write=sink,.context=&io});
    response_freeze_count(1);assert(response_unbind());
    assert(f.used==8 && f.output[0]==4 && f.output[4]==1);
    io=setup(&f,"freezePause");
    response_bind((ResponseSink){.binary=true,.write=sink,.context=&io});
    assert(response_unbind() && f.writes==0); /* no mutation ACK */
    io=setup(&f,"peek 0 1");response_bind((ResponseSink){.binary=true,.write=sink,.context=&io});
    response_empty();assert(response_unbind());assert(f.writes==1 && f.used==4);
    assert(!f.output[0]&&!f.output[1]&&!f.output[2]&&!f.output[3]);
    io=setup(&f,"peek 0 1");assert(legacy_usb_send(&io,NULL,1));assert(f.used==4);
    io=setup(&f,"peek 0 1");assert(legacy_usb_send(&io,data,(uint64_t)BOTBASE_RESPONSE_CAP+1));assert(f.used==4);
    for(size_t call=1;call<=2;call++){
        io=setup(&f,"peek 0 1");f.short_read=call;
        assert(legacy_usb_receive(&io,line,&n)==LEGACY_USB_FAULT && io.faulted);
        assert(f.reads==call);
        assert(legacy_usb_receive(&io,line,&n)==LEGACY_USB_FAULT && f.reads==call);
        assert(!legacy_usb_send(&io,data,1) && f.writes==0);
        io=setup(&f,"peek 0 1");f.short_write=call;
        assert(!legacy_usb_send(&io,data,1) && io.faulted && f.writes==call);
        assert(!legacy_usb_send(&io,data,1) && f.writes==call);
        assert(legacy_usb_receive(&io,line,&n)==LEGACY_USB_FAULT && f.reads==0);
    }
    io=setup(&f,"peek 0 1");memset(f.header,0,4);
    assert(legacy_usb_receive(&io,line,&n)==LEGACY_USB_FAULT && f.reads==1);
    io=setup(&f,"peek\r0 1");assert(legacy_usb_receive(&io,line,&n)==LEGACY_USB_FAULT);
    io=setup(&f,NULL);assert(legacy_usb_receive(&io,line,&n)==LEGACY_USB_IDLE && !io.faulted && io.empty_polls==1);
    assert(legacy_usb_delay_ns(false,LEGACY_USB_READY,50)==50000000);
    assert(legacy_usb_delay_ns(true,LEGACY_USB_READY,0)==0);
    assert(legacy_usb_delay_ns(true,LEGACY_USB_IDLE,0)==1000000);
    assert(legacy_usb_delay_ns(true,LEGACY_USB_READY,5)==5000000);
    assert(legacy_usb_delay_ns(false,LEGACY_USB_IDLE,50)==50000000);
    assert(legacy_usb_delay_ns(true,LEGACY_USB_FAULT,0)==1000000000);
    assert(legacy_usb_delay_ns(false,LEGACY_USB_READY,UINT64_MAX)==INT64_MAX);
    /* Count exact framing over 100k deterministic fake transfers per mode.
     * This proves wire equivalence and scheduled delay, not elapsed USB speed. */
    for(unsigned profile=0;profile<2;profile++){
        uint64_t scheduled=0,reads=0,writes=0;
        for(unsigned i=0;i<100000;i++){
            io=setup(&f,"peekMain 0x10 8");
            assert(legacy_usb_receive(&io,line,&n)==LEGACY_USB_READY);
            assert(legacy_usb_send(&io,data,8));
            assert(f.used==12 && f.output[0]==8 && !memcmp(f.output+4,data,8));
            reads+=io.read_calls;writes+=io.write_calls;
            scheduled+=legacy_usb_delay_ns(profile!=0,LEGACY_USB_READY,profile?0:50);
        }
        printf("{\"mode\":\"%s\",\"verified\":100000,\"read_calls\":%llu,\"write_calls\":%llu,\"scheduled_sleep_ns\":%llu,\"hardware_verified\":false}\n",profile?"usb-fast":"usb",(unsigned long long)reads,(unsigned long long)writes,(unsigned long long)scheduled);
    }
    return 0;
}
