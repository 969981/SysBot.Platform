/* Host-only endpoint bridge. Real Legacy frame receiver and response encoder,
 * deterministic memory backend; no libnx, USB driver or physical device. */
#include "legacy_usb_io.h"
#include "response.h"
#include <stdio.h>
#include <inttypes.h>
#include <string.h>
static uint8_t header[4],reply[4+BOTBASE_RESPONSE_CAP],memory[4096];
static char payload[BOTBASE_LINE_CAP],line[BOTBASE_LINE_CAP];
static size_t payload_size,stage,read_stage,used,pos;
static uint64_t commands,scheduled,host_writes,host_reads;
static bool fast;
static LegacyUsbIo io;
static size_t input(void* ctx,void* dest,size_t n)
{
    (void)ctx;
    if(read_stage++==0 && n==4){memcpy(dest,header,4);return 4;}
    if(read_stage==2 && n==payload_size){memcpy(dest,payload,n);return n;}
    return 0;
}
static size_t output(void* ctx,const void* data,size_t n)
{
    (void)ctx;
    if(n>sizeof(reply)-used)return 0;
    memcpy(reply+used,data,n);used+=n;return n;
}
static bool sink(void* ctx,const void* data,size_t n)
{return legacy_usb_send(ctx,data,n);}
static void pattern(uint8_t* data,uint64_t addr,size_t n)
{for(size_t i=0;i<n;i++)data[i]=(uint8_t)((addr+i)*31+7);}
static int digit(char ch)
{
    if(ch>='0'&&ch<='9')return ch-'0';
    if(ch>='A'&&ch<='F')return ch-'A'+10;
    return -1;
}
static bool dispatch(void)
{
    static uint8_t data[65536];
    uint64_t addr=0;unsigned n=0;int end=0;
    if(sscanf(payload,"peekMain 0x%" SCNx64 " %u%n",&addr,&n,&end)==2 && !payload[end] && n && n<=sizeof(data)){
        if(addr==0x1234 && n==sizeof(memory))response_bytes(memory,n,false);
        else{pattern(data,addr,n);response_bytes(data,n,false);}
    }else if(!strcmp(payload,"peekMainMulti 0x0000000000004000 128 0x0000000000003000 128")){
        pattern(data,0x4000,128);pattern(data+128,0x3000,128);response_bytes(data,256,false);
    }else if(!strcmp(payload,"pointerPeek 256 256 8")){
        pattern(data,0x8000,256);response_bytes(data,256,false);
    }else if(!strcmp(payload,"pixelPeek")){
        pattern(data,0x9000,16384);data[0]=255;data[1]=216;data[16382]=255;data[16383]=217;response_bytes(data,16384,false);
    }else if(!strcmp(payload,"getVersion"))response_text("2.5");
    else if(!strcmp(payload,"freezeCount"))response_freeze_count(0);
    else if(!strcmp(payload,"freezePause")||!strcmp(payload,"freezeClear")||!strcmp(payload,"click A")){}
    else{
        const char* prefix="pokeMain 0x0000000000001234 0x";
        size_t k=strlen(prefix);
        if(strncmp(payload,prefix,k)||strlen(payload)!=k+sizeof(memory)*2)return false;
        for(size_t i=0;i<sizeof(memory);i++){
            int a=digit(payload[k+2*i]),b=digit(payload[k+2*i+1]);
            if(a<0||b<0)return false;
            memory[i]=(uint8_t)(a*16+b);
        }
    }
    return response_emitted()==botbase_expects_reply(payload);
}
void bridge_open(int mode)
{
    stage=read_stage=used=pos=payload_size=0;commands=scheduled=host_reads=host_writes=0;
    fast=mode!=0;memset(memory,0,sizeof(memory));
    io=(LegacyUsbIo){.read=input,.write=output};
}
int bridge_write(const uint8_t* bytes,int length)
{
    if(length<=0||io.faulted||used!=pos)return -1;
    host_writes++;
    if(stage==0){
        if(length!=4)return -1;
        memcpy(header,bytes,4);stage=1;return length;
    }
    if((size_t)length>=sizeof(payload))return -1;
    memcpy(payload,bytes,(size_t)length);payload[length]=0;payload_size=(size_t)length;
    stage=read_stage=used=pos=0;
    size_t n=0;
    LegacyUsbResult r=legacy_usb_receive(&io,line,&n);
    if(r!=LEGACY_USB_READY||n!=payload_size||memcmp(line,payload,n)||strcmp(line+n,"\r\n"))return -1;
    response_bind((ResponseSink){.binary=true,.write=sink,.context=&io});
    bool ok=dispatch();bool sent=response_unbind();
    if(!ok||!sent){io.faulted=true;fprintf(stderr,"Unsupported bridge command: %s\n",payload);return -1;}
    commands++;scheduled+=legacy_usb_delay_ns(fast,r,fast?0:50);
    return length;
}
int bridge_read(uint8_t* bytes,int count,int fragment)
{
    if(count<=0||fragment<=0||io.faulted||used==pos)return -1;
    size_t n=used-pos;
    /* Host may fragment header and payload; never cross native write boundary. */
    if(pos<4 && n>4-pos)n=4-pos;
    if(n>(size_t)count)n=(size_t)count;
    if(n>(size_t)fragment)n=(size_t)fragment;
    memcpy(bytes,reply+pos,n);pos+=n;host_reads++;return (int)n;
}
uint64_t bridge_stat(int key)
{
    switch(key){case 0:return commands;case 1:return scheduled;case 2:return io.read_calls;
    case 3:return io.write_calls;case 4:return host_reads;case 5:return host_writes;
    case 6:return used-pos;case 7:return stage;default:return io.faulted;}
}
