#include <switch.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <arpa/inet.h>
#include <netinet/tcp.h>
#include <unistd.h>
#include <poll.h>
#include <errno.h>
#include "transport.h"
#include "util.h"
#include "legacy_tcp_reader.h"

extern int fd_count;
extern bool echoCommands;
#define MAX_CLIENTS 16
static char line[BOTBASE_LINE_CAP];

/* Index 0 is the listener. Per-client tails never migrate between sockets. */
static TcpReadBuffer buffers[MAX_CLIENTS+1];
static TcpReadStats read_stats;
bool legacyEventDriven=false,legacyTcpNoDelay=false,legacyTcpCoalesce=false;
typedef struct { TcpPartialLine* partial;uint64_t progress_tick; } EventClient;
static EventClient event_clients[MAX_CLIENTS+1];
#define TCP_PARTIAL_TIMEOUT_NS 5000000000ULL
static bool partial_expired(const EventClient* client)
{
    return client->partial && client->partial->used &&
        armTicksToNs(armGetSystemTick()-client->progress_tick)>=TCP_PARTIAL_TIMEOUT_NS;
}

static bool tcp_write(void* context, const void* data, size_t size)
{
    int fd = *(int*)context;
    const char* cursor = data;
    while (size) {
        ssize_t n = send(fd, cursor, size, 0);
        if (n < 0 && errno == EINTR) continue;
        if (n <= 0) return false;
        cursor += n; size -= (size_t)n;
    }
    return true;
}

void wifiMainLoop(void)
{
    struct pollfd clients[MAX_CLIENTS + 1] = {0};
    int listenfd = setupServerSocket();
    clients[0].fd = listenfd;
    clients[0].events = POLLIN;
    fd_count = 1;
    response_set_tcp_coalesce(legacyTcpCoalesce);
    flashLed();
    while (true)
    {
        bool pending=false,partial=false;
        for(int i=1;i<fd_count;i++){
            if(buffers[i].pos<buffers[i].end)pending=true;
            if(legacyEventDriven && event_clients[i].partial && event_clients[i].partial->used)partial=true;
        }
        int ready=poll(clients,fd_count,pending?0:partial?100:-1);
        if(ready<0){svcSleepThread(1000000L);continue;}
        if(!ready && !pending && !partial){svcSleepThread(1000000L);continue;}
        if (clients[0].revents & POLLIN)
        {
            int fd = accept(listenfd, NULL, NULL);
            if (fd >= 0)
            {
                struct timeval timeout = { .tv_sec = 5, .tv_usec = 0 };
                int one=1;
                if (fd_count >= MAX_CLIENTS + 1 ||
                    (legacyTcpNoDelay && setsockopt(fd,IPPROTO_TCP,TCP_NODELAY,&one,sizeof(one))!=0) ||
                    setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &timeout, sizeof(timeout)) != 0 ||
                    setsockopt(fd, SOL_SOCKET, SO_SNDTIMEO, &timeout, sizeof(timeout)) != 0)
                    close(fd);
                else {
                    TcpPartialLine* storage=legacyEventDriven?calloc(1,sizeof(TcpPartialLine)):NULL;
                    if(legacyEventDriven && !storage)close(fd);
                    else{
                        buffers[fd_count]=(TcpReadBuffer){0};
                        event_clients[fd_count]=(EventClient){.partial=storage};
                        clients[fd_count++] = (struct pollfd){ .fd = fd, .events = POLLIN };
                    }
                }
            }
        }
        for (int i = 1; i < fd_count;)
        {
            short events = clients[i].revents;
            int fd = clients[i].fd;
            bool remove=(events & (POLLERR | POLLHUP | POLLNVAL))!=0;
            if(legacyEventDriven && partial_expired(&event_clients[i]))remove=true;
            if(!remove && ((events & POLLIN) || buffers[i].pos<buffers[i].end)){
                char* command=line;
                bool complete=false;
                if(legacyEventDriven){
                    EventClient* ec=&event_clients[i];
                    size_t before=ec->partial->used;
                    TcpStepStatus status=botbase_tcp_read_step(fd,&buffers[i],ec->partial,&read_stats);
                    if(ec->partial->used!=before)ec->progress_tick=armGetSystemTick();
                    remove=status==TCP_STEP_CLOSED;
                    complete=status==TCP_STEP_READY;
                    command=ec->partial->line;
                }else{
                    complete=botbase_tcp_read_line(fd,&buffers[i],line,&read_stats);
                    remove=!complete;
                }
                if(complete){
                    response_bind((ResponseSink){ .binary=false,.write=tcp_write,.context=&fd });
                    botbase_dispatch_line(command);
                    if(echoCommands)response_echo(command,strlen(command));
                    if(!response_unbind())remove=true;
                }
            }
            if (remove)
            {
                close(fd);
                free(event_clients[i].partial);
                --fd_count;
                clients[i]=clients[fd_count];
                buffers[i]=buffers[fd_count];
                event_clients[i]=event_clients[fd_count];
                buffers[fd_count]=(TcpReadBuffer){0};
                event_clients[fd_count]=(EventClient){0};
            }
            else ++i;
        }
        if(!legacyEventDriven || mainLoopSleepTime)svcSleepThread(mainLoopSleepTime * 1000000L);
    }
}
