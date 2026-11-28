#include <switch.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <arpa/inet.h>
#include <unistd.h>
#include <poll.h>
#include <errno.h>
#include "transport.h"
#include "util.h"
#include "tcp_line_reader.h"

extern int fd_count;
extern bool echoCommands;
#define MAX_CLIENTS 16
static char line[BOTBASE_LINE_CAP];

static TcpReceiveBuffer receive_buffers[MAX_CLIENTS + 1];

static int tcp_receive(void* context, char* data, size_t capacity)
{
    int fd = *(int*)context;
    return (int)recv(fd, data, capacity, 0);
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
    flashLed();
    while (true)
    {
        bool pending = false;
        for (int i = 1; i < fd_count; ++i)
            if (tcp_line_pending(&receive_buffers[i])) { pending = true; break; }
        int ready = poll(clients, fd_count, pending ? 0 : -1);
        if (ready < 0 || (ready == 0 && !pending)) { svcSleepThread(1000000L); continue; }
        if (clients[0].revents & POLLIN)
        {
            int fd = accept(listenfd, NULL, NULL);
            if (fd >= 0)
            {
                struct timeval timeout = { .tv_sec = 5, .tv_usec = 0 };
                if (fd_count >= MAX_CLIENTS + 1 ||
                    setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &timeout, sizeof(timeout)) != 0 ||
                    setsockopt(fd, SOL_SOCKET, SO_SNDTIMEO, &timeout, sizeof(timeout)) != 0)
                    close(fd);
                else {
                    receive_buffers[fd_count].pos = receive_buffers[fd_count].end = 0;
                    clients[fd_count++] = (struct pollfd){ .fd = fd, .events = POLLIN };
                }
            }
        }
        for (int i = 1; i < fd_count;)
        {
            short events = clients[i].revents;
            int fd = clients[i].fd;
            bool remove = (events & (POLLERR | POLLHUP | POLLNVAL)) != 0;
            if (!remove && ((events & POLLIN) || tcp_line_pending(&receive_buffers[i])))
            {
                if (!tcp_read_line(&receive_buffers[i], tcp_receive, &fd, line, sizeof(line))) remove = true;
                else
                {
                    response_bind((ResponseSink){ .binary = false, .write = tcp_write, .context = &fd });
                    botbase_dispatch_line(line);
                    if (echoCommands) response_echo(line, strlen(line));
                    if (!response_unbind()) remove = true;
                }
            }
            if (remove)
            {
                close(fd);
                clients[i] = clients[--fd_count];
                if (i != fd_count) receive_buffers[i] = receive_buffers[fd_count];
                receive_buffers[fd_count].pos = receive_buffers[fd_count].end = 0;
            }
            else ++i;
        }
        svcSleepThread(mainLoopSleepTime * 1000000L);
    }
}
