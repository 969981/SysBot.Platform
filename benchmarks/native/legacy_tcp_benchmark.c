#define _POSIX_C_SOURCE 200809L
#include "legacy_tcp_reader.h"
#include <assert.h>
#include <arpa/inet.h>
#include <netinet/tcp.h>
#include <pthread.h>
#include <stdio.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <time.h>
#include <unistd.h>
#include <errno.h>

static uint64_t now_ns(void){struct timespec t;assert(clock_gettime(CLOCK_MONOTONIC,&t)==0);return (uint64_t)t.tv_sec*1000000000u+(uint64_t)t.tv_nsec;}
static void sleep_ms(unsigned ms){struct timespec t={.tv_sec=ms/1000,.tv_nsec=(long)(ms%1000)*1000000L};while(nanosleep(&t,&t)<0)assert(errno==EINTR);}
static void pair(int out[2])
{
    int listener=socket(AF_INET,SOCK_STREAM,0);assert(listener>=0);
    struct sockaddr_in addr={.sin_family=AF_INET,.sin_addr.s_addr=htonl(INADDR_LOOPBACK)};
    assert(bind(listener,(void*)&addr,sizeof(addr))==0 && listen(listener,1)==0);
    socklen_t len=sizeof(addr);assert(getsockname(listener,(void*)&addr,&len)==0);
    out[0]=socket(AF_INET,SOCK_STREAM,0);assert(out[0]>=0);
    assert(connect(out[0],(void*)&addr,len)==0);
    out[1]=accept(listener,NULL,NULL);assert(out[1]>=0);close(listener);
    for(int i=0;i<2;i++){
        int yes=1;struct timeval timeout={.tv_sec=5};
        assert(setsockopt(out[i],IPPROTO_TCP,TCP_NODELAY,&yes,sizeof(yes))==0);
        assert(setsockopt(out[i],SOL_SOCKET,SO_RCVTIMEO,&timeout,sizeof(timeout))==0);
        assert(setsockopt(out[i],SOL_SOCKET,SO_SNDTIMEO,&timeout,sizeof(timeout))==0);
    }
}
static void send_all(int fd,const char* p,size_t n)
{
    while(n){ssize_t k=send(fd,p,n,0);if(k<0 && errno==EINTR)continue;assert(k>0);p+=k;n-=(size_t)k;}
}
static bool original_read(int fd,char* line,TcpReadStats* stats)
{
    size_t used=0;
    while(used<BOTBASE_LINE_CAP-1){
        char ch;stats->recv_calls++;
        if(recv(fd,&ch,1,0)!=1)return false;
        stats->recv_bytes++;
        if(ch=='\n'){
            if(used && line[used-1]=='\r')--used;
            if(!botbase_valid_payload(line,used))return false;
            line[used]=0;stats->lines++;return true;
        }
        line[used++]=ch;
    }
    return false;
}
static void socket_checks(void)
{
    int a[2],b[2];pair(a);pair(b);
    TcpReadBuffer ab={0},bb={0};TcpReadStats st={0};
    char line[BOTBASE_LINE_CAP];
    const char* burst="getVersion\r\nclick A\n";
    send_all(a[0],burst,strlen(burst));send_all(b[0],"peek 0x10 2\n",12);
    assert(botbase_tcp_read_line(a[1],&ab,line,&st)&&!strcmp(line,"getVersion"));
    assert(botbase_tcp_read_line(b[1],&bb,line,&st)&&!strcmp(line,"peek 0x10 2"));
    assert(botbase_tcp_read_line(a[1],&ab,line,&st)&&!strcmp(line,"click A"));
    send_all(a[0],"partial",7);assert(shutdown(a[0],SHUT_WR)==0);
    assert(!botbase_tcp_read_line(a[1],&ab,line,&st)&&st.failures==1);
    send_all(b[0],"bad\0line\n",9);
    assert(!botbase_tcp_read_line(b[1],&bb,line,&st)&&st.failures==2);
    close(a[0]);close(a[1]);close(b[0]);close(b[1]);
}
static void event_socket_checks(void)
{
    int a[2],b[2];pair(a);pair(b);
    TcpReadBuffer ab={0},bb={0};
    TcpPartialLine ap={0},bp={0};
    TcpReadStats st={0};
    assert(botbase_tcp_read_step(a[1],&ab,&ap,&st)==TCP_STEP_WAIT && ap.used==0 && st.failures==0);
    send_all(a[0],"peek ",5);
    while(ap.used<5){assert(botbase_tcp_read_step(a[1],&ab,&ap,&st)==TCP_STEP_WAIT);if(ap.used<5)sleep_ms(1);}
    assert(botbase_tcp_read_step(a[1],&ab,&ap,&st)==TCP_STEP_WAIT && ap.used==5);
    send_all(b[0],"getVersion\r\n",12);
    TcpStepStatus peer;
    do{peer=botbase_tcp_read_step(b[1],&bb,&bp,&st);if(peer==TCP_STEP_WAIT)sleep_ms(1);}while(peer==TCP_STEP_WAIT);
    assert(peer==TCP_STEP_READY && !strcmp(bp.line,"getVersion"));
    const char* tail="0x10 2\r\nclick A\n";
    send_all(a[0],tail,strlen(tail));
    /* Loopback may split a send. Wait for readiness between bounded steps. */
    TcpStepStatus status;
    do{status=botbase_tcp_read_step(a[1],&ab,&ap,&st);if(status==TCP_STEP_WAIT)sleep_ms(1);}while(status==TCP_STEP_WAIT);
    assert(status==TCP_STEP_READY && !strcmp(ap.line,"peek 0x10 2"));
    do{status=botbase_tcp_read_step(a[1],&ab,&ap,&st);if(status==TCP_STEP_WAIT)sleep_ms(1);}while(status==TCP_STEP_WAIT);
    assert(status==TCP_STEP_READY && !strcmp(ap.line,"click A"));
    send_all(a[0],"partial",7);assert(shutdown(a[0],SHUT_WR)==0);
    do{status=botbase_tcp_read_step(a[1],&ab,&ap,&st);if(status==TCP_STEP_WAIT)sleep_ms(1);}while(status==TCP_STEP_WAIT);
    assert(status==TCP_STEP_CLOSED && st.failures==1 && st.lines==3);
    close(a[0]);close(a[1]);close(b[0]);close(b[1]);
}
typedef struct { int fd;unsigned iterations,delay;bool buffered;const char* expected;TcpReadStats stats; } Server;
static void* serve(void* arg)
{
    Server* s=arg;char line[BOTBASE_LINE_CAP];TcpReadBuffer b={0};
    for(unsigned i=0;i<s->iterations;i++){
        bool ok=s->buffered?botbase_tcp_read_line(s->fd,&b,line,&s->stats):original_read(s->fd,line,&s->stats);
        assert(ok && !strcmp(line,s->expected));
        send_all(s->fd,"OK\n",3);
        if(i+1<s->iterations && s->delay)sleep_ms(s->delay);
    }
    return NULL;
}
static void run(bool buffered,unsigned delay,unsigned bytes,unsigned iterations,bool comma)
{
    int fd[2];pair(fd);
    char command[BOTBASE_LINE_CAP];assert(bytes+2<sizeof(command));
    memset(command,'A',bytes);command[bytes]=0;
    Server server={.fd=fd[1],.iterations=iterations,.delay=delay,.buffered=buffered,.expected=command};
    char wire[BOTBASE_LINE_CAP];memcpy(wire,command,bytes);wire[bytes]='\r';wire[bytes+1]='\n';
    pthread_t thread;assert(pthread_create(&thread,NULL,serve,&server)==0);
    uint64_t start=now_ns();
    for(unsigned i=0;i<iterations;i++){
        send_all(fd[0],wire,bytes+2);
        char reply[3];size_t n=0;
        while(n<sizeof(reply)){ssize_t k=recv(fd[0],reply+n,sizeof(reply)-n,0);assert(k>0);n+=(size_t)k;}
        assert(!memcmp(reply,"OK\n",3));
    }
    uint64_t elapsed=now_ns()-start;
    assert(pthread_join(thread,NULL)==0);close(fd[0]);close(fd[1]);
    assert(server.stats.lines==iterations && server.stats.recv_bytes==(uint64_t)(bytes+2)*iterations);
    if(!buffered)assert(server.stats.recv_calls==server.stats.recv_bytes);
    printf("%s{\"reader\":\"%s\",\"sleep_ms\":%u,\"command_bytes\":%u,\"iterations\":%u,\"recv_calls\":%llu,\"recv_bytes\":%llu,\"mean_rtt_us\":%.3f,\"commands_per_second\":%.3f}",comma?",\n":"",buffered?"buffered":"bytewise",delay,bytes+2,iterations,(unsigned long long)server.stats.recv_calls,(unsigned long long)server.stats.recv_bytes,(double)elapsed/iterations/1000.0,(double)iterations*1e9/(double)elapsed);
}
int main(void)
{
    socket_checks();event_socket_checks();
    puts("{\"schema\":1,\"environment\":\"host_ipv4_loopback\",\"hardware_verified\":false,\"synthetic_reply\":true,\"socket_checks\":true,\"event_step_checks\":true,\"rows\":[");
    run(false,0,32,100,false);run(true,0,32,100,true);
    run(false,0,8192,100,true);run(true,0,8192,100,true);
    run(true,50,32,21,true);run(true,5,32,21,true);run(true,0,32,21,true);
    puts("]}");return 0;
}
