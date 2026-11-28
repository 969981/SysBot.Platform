#ifndef BOTBASE_LEGACY_TCP_READER_H
#define BOTBASE_LEGACY_TCP_READER_H
#include "wire.h"
#define TCP_READ_CHUNK 4096u
typedef struct { char bytes[TCP_READ_CHUNK];size_t pos,end; } TcpReadBuffer;
typedef struct { uint64_t recv_calls,recv_bytes,lines,failures; } TcpReadStats;
/* One complete line; retained bytes belong exclusively to this connection.
 * The caller sets the socket receive timeout and serializes access. */
bool botbase_tcp_read_line(int fd,TcpReadBuffer* buffer,char line[BOTBASE_LINE_CAP],TcpReadStats* stats);
/* Event mode retains the partial line in caller-owned storage. Each step
 * consumes at most one buffered chunk or nonblocking recv and one command. */
typedef enum { TCP_STEP_WAIT, TCP_STEP_READY, TCP_STEP_CLOSED } TcpStepStatus;
typedef struct { char line[BOTBASE_LINE_CAP];size_t used; } TcpPartialLine;
TcpStepStatus botbase_tcp_read_step(int fd,TcpReadBuffer* buffer,TcpPartialLine* partial,TcpReadStats* stats);
#endif
