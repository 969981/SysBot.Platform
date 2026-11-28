#include "tcp_line_reader.h"
#include "read_buffer.h"
#include "wire.h"
#include <assert.h>
#include <string.h>
#include <stdio.h>
typedef struct { const char* data; size_t length, pos, chunk, calls; } Input;
static int receive(void* ctx, char* data, size_t capacity)
{
    Input* in = ctx; ++in->calls;
    size_t n = in->length - in->pos;
    if (n > in->chunk) n = in->chunk;
    if (n > capacity) n = capacity;
    memcpy(data, in->data + in->pos, n); in->pos += n;
    return (int)n;
}
int main(void)
{
    char line[BOTBASE_LINE_CAP];
    const char* commands = "getVersion\r\npeek 0x10 2\ngetTitleID\n";
    for (size_t step = 1; step <= strlen(commands); ++step) {
        Input a = {commands, strlen(commands), 0, step, 0};
        TcpReceiveBuffer buffer = {0};
        assert(tcp_read_line(&buffer, receive, &a, line, sizeof(line)) && !strcmp(line,"getVersion"));
        assert(tcp_read_line(&buffer, receive, &a, line, sizeof(line)) && !strcmp(line,"peek 0x10 2"));
        assert(tcp_read_line(&buffer, receive, &a, line, sizeof(line)) && !strcmp(line,"getTitleID"));
        assert(!tcp_line_pending(&buffer));
        if (step == strlen(commands)) assert(a.calls == 1);
    }
    char longline[BOTBASE_LINE_CAP];
    memset(longline, 'x', sizeof(longline)); longline[sizeof(longline)-3] = '\n';
    Input limit = {longline, sizeof(longline)-2, 0, 4096, 0};
    TcpReceiveBuffer at_limit = {0};
    assert(tcp_read_line(&at_limit, receive, &limit, line, sizeof(line)));
    assert(strlen(line)==BOTBASE_LINE_CAP-3);
    longline[sizeof(longline)-3] = 'x'; longline[sizeof(longline)-2] = '\n';
    Input bad = {longline, sizeof(longline)-1, 0, 4096, 0};
    TcpReceiveBuffer b = {0};
    assert(!tcp_read_line(&b, receive, &bad, line, sizeof(line)));
    const char* invalid = "foo\rbar\n";
    Input malformed = {invalid, strlen(invalid), 0, 4096, 0};
    TcpReceiveBuffer c = {0};
    assert(!tcp_read_line(&c, receive, &malformed, line, sizeof(line)));
    uint8_t* first = read_buffer_acquire(64);
    uint8_t* second = read_buffer_acquire(64);
    assert(first && second && first != second);
    memset(first, 0xa5, 64);
    read_buffer_release(second, 64); read_buffer_release(first, 64);
    uint8_t* again = read_buffer_acquire(64);
    assert(again == first);
    for (size_t i=0;i<64;++i) assert(again[i]==0);
    read_buffer_release(again,64);
    assert(!read_buffer_acquire(0) && !read_buffer_acquire(BOTBASE_RESPONSE_CAP+1));
    puts("legacy buffered lines and read-buffer ownership passed");
    return 0;
}
