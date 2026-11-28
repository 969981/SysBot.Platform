/* Compile production wifiMainLoop, reader and encoder unchanged against
 * a host clock/listener and deterministic synthetic command backend. */
#include <switch.h>
#include "transport.h"
#include <assert.h>
#include <arpa/inet.h>
#include <errno.h>
#include <inttypes.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <time.h>
#include <unistd.h>
int fd_count;
bool echoCommands=false;
u64 mainLoopSleepTime=50;
static unsigned repetitions,commands;
uint64_t armGetSystemTick(void)
{
    struct timespec t;
    assert(clock_gettime(CLOCK_MONOTONIC,&t)==0);
    return (uint64_t)t.tv_sec*1000000000ULL+(uint64_t)t.tv_nsec;
}
uint64_t armTicksToNs(uint64_t ticks){return ticks;}
void svcSleepThread(uint64_t ns)
{
    struct timespec t={.tv_sec=(time_t)(ns/1000000000ULL),.tv_nsec=(long)(ns%1000000000ULL)};
    while(nanosleep(&t,&t)<0 && errno==EINTR){}
}
void flashLed(void){}
int setupServerSocket(void)
{
    int fd=socket(AF_INET,SOCK_STREAM,0);
    assert(fd>=0);
    struct sockaddr_in addr={.sin_family=AF_INET,.sin_addr.s_addr=htonl(INADDR_LOOPBACK)};
    assert(bind(fd,(struct sockaddr*)&addr,sizeof(addr))==0 && listen(fd,16)==0);
    socklen_t length=sizeof(addr);
    assert(getsockname(fd,(struct sockaddr*)&addr,&length)==0);
    printf("PORT %u\n",(unsigned)ntohs(addr.sin_port));fflush(stdout);
    return fd;
}
static void pattern(uint8_t* out,uint64_t address,size_t size)
{
    for(size_t i=0;i<size;i++)out[i]=(uint8_t)((address+i)*31+7);
}
void botbase_dispatch_line(char* line)
{
    /* The existing assembly benchmark sends these scenarios in order.
     * Validate every exact command, including repetitions and chunk order. */
    char expected[256];
    static uint8_t data[16384];
    size_t size=0;
    unsigned pos=commands;
    if(pos<3*repetitions){
        static const size_t sizes[]={8,256,4096};
        size=sizes[pos/repetitions];
        snprintf(expected,sizeof(expected),"peekMain 0x%016" PRIX64 " %zu",UINT64_C(0x1000),size);
        pattern(data,0x1000,size);
    }else if((pos-=3*repetitions)<4*repetitions){
        uint64_t address=0x1000+(uint64_t)(pos%4)*4096;
        size=4096;
        snprintf(expected,sizeof(expected),"peekMain 0x%016" PRIX64 " %zu",address,size);
        pattern(data,address,size);
    }else if((pos-=4*repetitions)<repetitions){
        strcpy(expected,"peekMainMulti 0x0000000000004000 128 0x0000000000003000 128 0x0000000000007000 128 0x0000000000005000 128");
        const uint64_t addresses[]={0x4000,0x3000,0x7000,0x5000};
        size=512;for(size_t i=0;i<4;i++)pattern(data+128*i,addresses[i],128);
    }else if((pos-=repetitions)<repetitions){
        strcpy(expected,"pointerPeek 256 256 8");size=256;pattern(data,0x8000,size);
    }else if((pos-=repetitions)<repetitions){
        strcpy(expected,"pixelPeek");size=sizeof(data);pattern(data,0x9000,size);
        data[0]=255;data[1]=216;data[size-2]=255;data[size-1]=217;
    }else{
        fprintf(stderr,"Unexpected extra command: %s\n",line);exit(2);
    }
    if(strcmp(line,expected)){
        fprintf(stderr,"Native sequence mismatch at %u: expected '%s', got '%s'\n",commands,expected,line);exit(3);
    }
    response_bytes(data,size,false);
    if(response_failed())exit(4);
    commands++;
    if(commands==10*repetitions){printf("DONE %u\n",commands);fflush(stdout);}
}
int main(int argc,char** argv)
{
    if(argc!=3)return 1;
    if(!strcmp(argv[1],"wifi-event")){legacyEventDriven=true;mainLoopSleepTime=0;}
    else if(strcmp(argv[1],"wifi"))return 1;
    char* end=NULL;unsigned long n=strtoul(argv[2],&end,10);
    if(!n||n>10000||!end||*end)return 1;
    repetitions=(unsigned)n;
    signal(SIGPIPE,SIG_IGN);
    wifiMainLoop();return 5;
}
