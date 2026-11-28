#ifndef BOTBASE_TCP_LINE_READER_H
#define BOTBASE_TCP_LINE_READER_H
#include <stdbool.h>
#include <stddef.h>
#define TCP_RECEIVE_CHUNK 4096u
typedef struct { size_t pos, end; char data[TCP_RECEIVE_CHUNK]; } TcpReceiveBuffer;
typedef int (*TcpReceiveFn)(void* context, char* data, size_t capacity);
bool tcp_line_pending(const TcpReceiveBuffer* buffer);
bool tcp_read_line(TcpReceiveBuffer* buffer, TcpReceiveFn receive, void* context, char* line, size_t capacity);
#endif
