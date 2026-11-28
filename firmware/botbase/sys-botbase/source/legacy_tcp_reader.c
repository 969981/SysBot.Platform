#include "legacy_tcp_reader.h"
#include <sys/socket.h>
#include <errno.h>
bool botbase_tcp_read_line(int fd,TcpReadBuffer* buffer,char line[BOTBASE_LINE_CAP],TcpReadStats* stats)
{
    size_t used=0;
    for(;;){
        if(buffer->pos==buffer->end){
            ssize_t n;
            do{
                if(stats)stats->recv_calls++;
                n=recv(fd,buffer->bytes,sizeof(buffer->bytes),0);
            }while(n<0 && errno==EINTR);
            if(n<=0)break;
            if(stats)stats->recv_bytes+=(uint64_t)n;
            buffer->pos=0;buffer->end=(size_t)n;
        }
        size_t consumed=0;
        BotbaseLineStatus status=botbase_line_append(line,&used,buffer->bytes+buffer->pos,buffer->end-buffer->pos,&consumed);
        buffer->pos+=consumed;
        if(status==BOTBASE_LINE_READY){if(stats)stats->lines++;return true;}
        if(status==BOTBASE_LINE_INVALID)break;
    }
    if(stats)stats->failures++;
    return false;
}
