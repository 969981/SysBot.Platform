/* Compile production wifiMainLoop, reader and encoder unchanged against
 * a host clock/listener and deterministic synthetic command backend. */
#include <switch.h>
#include "transport.h"
#include "freeze.h"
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
static bool stress_mode;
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
static void mutation_line(char* line,unsigned step)
{
    static uint8_t memory[4096];
    static bool paused,pressed;
    static int stick_x,stick_y;
    const char* expected=NULL;
    switch(step){
        case 0:{
            const char* prefix="pokeMain 0x0000000000001234 0x";
            size_t len=strlen(prefix);
            assert(!strncmp(line,prefix,len) && strlen(line)==len+8192);
            for(size_t i=0;i<sizeof(memory);i++){
                char hex[3]={line[len+i*2],line[len+i*2+1],0};
                char* end=NULL;unsigned long n=strtoul(hex,&end,16);
                assert(end==hex+2 && n<=255 && n==(uint8_t)((0x1234+i)*31+7));
                memory[i]=(uint8_t)n;
            }
            break;
        }
        case 1:expected="peekMain 0x0000000000001234 4096";break;
        case 2:expected="freeze 0x0000000000000020 0xA1B2";break;
        case 3:expected="freezeCount";break;
        case 4:expected="freezePause";break;
        case 5:expected="freezeUnpause";break;
        case 6:expected="unFreeze 0x0000000000000020";break;
        case 7:expected="freezeCount";break;
        case 8:expected="freeze 0x0000000000000024 0xC3D4";break;
        case 9:expected="freezeClear";break;
        case 10:expected="freezeCount";break;
        case 11:expected="press A";break;
        case 12:expected="release A";break;
        case 13:expected="setStick LEFT 123 -456";break;
        case 14:expected="setStick LEFT 0 0";break;
        case 15:expected="click B";break;
        case 16:expected="clickSeq +A,W10,-A";break;
        case 17:expected="clickCancel";break;
        case 18:expected="detachController";break;
        case 19:expected="peekMain 0x0000000000001000 8";break;
        default:fprintf(stderr,"Unexpected mutation step %u\n",step);exit(6);
    }
    if(expected && strcmp(line,expected)){
        fprintf(stderr,"Mutation sequence mismatch at %u: expected '%s', got '%s'\n",step,expected,line);exit(7);
    }
    bool query=step==1||step==3||step==7||step==10||step==19;
    assert(botbase_expects_reply(line)==query);
    if(step==1)response_bytes(memory,sizeof(memory),false);
    else if(step==2||step==8){
        uint8_t* value=malloc(2);assert(value);
        value[0]=step==2?0xA1:0xC3;value[1]=step==2?0xB2:0xD4;
        assert(addToFreezeMap(step==2?0x20:0x24,value,2,7)>=0);
    }else if(step==3||step==7||step==10){
        int n=getFreezeCount(false);assert(n==(step==3?1:0));response_freeze_count((uint32_t)n);
    }else if(step==4){assert(!paused);paused=true;}
    else if(step==5){assert(paused);paused=false;}
    else if(step==6){assert(!paused);removeFromFreezeMap(0x20);}
    else if(step==9){assert(clearFreezes()==1);}
    else if(step==11){assert(!pressed);pressed=true;}
    else if(step==12){assert(pressed);pressed=false;}
    else if(step==13){stick_x=123;stick_y=-456;}
    else if(step==14){assert(stick_x==123 && stick_y==-456);stick_x=stick_y=0;}
    else if(step==18){assert(!pressed && !stick_x && !stick_y);}
    else if(step==19){
        uint8_t data[8];pattern(data,0x1000,sizeof(data));response_bytes(data,sizeof(data),false);
    }
    assert(response_emitted()==query && !response_failed());
}
void botbase_dispatch_line(char* line)
{
    if(stress_mode){
        /* Test-only deterministic read backend. Address and size are echoed
         * in the byte pattern so clients can detect response misrouting. */
        uint64_t addr=0;unsigned n=0;int consumed=0;
        if(sscanf(line,"peekMain 0x%" SCNx64 " %u%n",&addr,&n,&consumed)!=2 ||
           line[consumed] || !n || n>4096){
            fprintf(stderr,"Unexpected stress command: %s\n",line);exit(8);
        }
        uint8_t data[4096];
        for(unsigned i=0;i<n;i++)data[i]=(uint8_t)((addr>>(8*(i%8)))+i*31+7);
        response_bytes(data,n,false);
        return;
    }
    if(commands>=10*repetitions){
        mutation_line(line,commands-10*repetitions);
        commands++;
        if(commands==10*repetitions+20){printf("DONE %u\n",commands);fflush(stdout);}
        return;
    }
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

}
int main(int argc,char** argv)
{
    if(argc!=3)return 1;
    if(!strcmp(argv[1],"stress-fast")){
        stress_mode=true;legacyEventDriven=true;legacyTcpNoDelay=true;legacyTcpCoalesce=true;mainLoopSleepTime=0;
    }else if(!strcmp(argv[1],"wifi-event") || !strcmp(argv[1],"wifi-event-nodelay") ||
       !strcmp(argv[1],"wifi-event-coalesce") || !strcmp(argv[1],"wifi-event-fast")){
        legacyEventDriven=true;mainLoopSleepTime=0;
        legacyTcpNoDelay=!strcmp(argv[1],"wifi-event-nodelay") || !strcmp(argv[1],"wifi-event-fast");
        legacyTcpCoalesce=!strcmp(argv[1],"wifi-event-coalesce") || !strcmp(argv[1],"wifi-event-fast");
    }else if(strcmp(argv[1],"wifi"))return 1;
    char* end=NULL;unsigned long n=strtoul(argv[2],&end,10);
    if(!n||n>10000||!end||*end)return 1;
    repetitions=(unsigned)n;
    signal(SIGPIPE,SIG_IGN);
    initFreezes();assert(freezes);
    wifiMainLoop();return 5;
}
