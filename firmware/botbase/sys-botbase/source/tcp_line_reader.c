#include "tcp_line_reader.h"
#include "wire.h"
#include <string.h>
bool tcp_line_pending(const TcpReceiveBuffer* buffer) { return buffer->pos < buffer->end; }
bool tcp_read_line(TcpReceiveBuffer* buffer, TcpReceiveFn receive, void* context, char* line, size_t capacity)
{
    size_t used = 0;
    if (capacity < 2) return false;
    while (used < capacity - 1) {
        if (!tcp_line_pending(buffer)) {
            int n = receive(context, buffer->data, sizeof(buffer->data));
            if (n <= 0 || (size_t)n > sizeof(buffer->data)) return false;
            buffer->pos = 0; buffer->end = (size_t)n;
        }
        const char* start = buffer->data + buffer->pos;
        size_t available = buffer->end - buffer->pos;
        const char* lf = memchr(start, '\n', available);
        size_t n = lf ? (size_t)(lf - start) : available;
        /* Preserve the original reader's bound, including CR before LF. */
        if (n >= capacity - 1 - used) return false;
        memcpy(line + used, start, n);
        used += n; buffer->pos += n;
        if (lf) {
            ++buffer->pos;
            if (used && line[used - 1] == '\r') --used;
            if (!botbase_valid_payload(line, used)) return false;
            line[used] = 0;
            return true;
        }
    }
    return false;
}
