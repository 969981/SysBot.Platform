#include <switch.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <arpa/inet.h>
#include <unistd.h>
#include <poll.h>
#include "transport.h"
#include "util.h"

extern int fd_count;
extern bool echoCommands;
#define MAX_CLIENTS 16
static char line[BOTBASE_LINE_CAP];

static bool read_line(int fd)
{
    size_t used = 0;
    while (used < sizeof(line) - 1)
    {
        char ch;
        if (recv(fd, &ch, 1, 0) != 1) return false;
        if (ch == '\n')
        {
            if (used && line[used - 1] == '\r') --used;
            if (!botbase_valid_payload(line, used)) return false;
            line[used] = 0;
            return true;
        }
        line[used++] = ch;
    }
    return false;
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
        int ready = poll(clients, fd_count, -1);
        if (ready <= 0) { svcSleepThread(1000000L); continue; }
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
                else clients[fd_count++] = (struct pollfd){ .fd = fd, .events = POLLIN };
            }
        }
        for (int i = 1; i < fd_count;)
        {
            short events = clients[i].revents;
            int fd = clients[i].fd;
            bool remove = (events & (POLLERR | POLLHUP | POLLNVAL)) != 0;
            if (!remove && (events & POLLIN))
            {
                if (!read_line(fd)) remove = true;
                else
                {
                    fflush(stdout);
                    int saved = dup(STDOUT_FILENO);
                    if (dup2(fd, STDOUT_FILENO) < 0) remove = true;
                    else
                    {
                        clearerr(stdout);
                        botbase_dispatch_line(line);
                        if (echoCommands) printf("%s\n", line);
                        if (fflush(stdout) != 0 || ferror(stdout)) remove = true;
                        if (saved >= 0) dup2(saved, STDOUT_FILENO);
                        else close(STDOUT_FILENO);
                        clearerr(stdout);
                    }
                    if (saved >= 0) close(saved);
                }
            }
            if (remove)
            {
                close(fd);
                clients[i] = clients[--fd_count];
            }
            else ++i;
        }
        svcSleepThread(mainLoopSleepTime * 1000000L);
    }
}
