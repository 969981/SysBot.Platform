#include "wire.h"
#include <string.h>

bool botbase_usb_request_size(const uint8_t header[4], size_t* payload)
{
    uint32_t n = (uint32_t)header[0] | ((uint32_t)header[1] << 8)
        | ((uint32_t)header[2] << 16) | ((uint32_t)header[3] << 24);
    /* Leave room for CRLF and a terminating NUL. */
    if (n < 3 || n >= BOTBASE_LINE_CAP) return false;
    *payload = n - 2;
    return true;
}

bool botbase_response_header(uint64_t length, uint8_t header[4])
{
    if (length > BOTBASE_RESPONSE_CAP) return false;
    for (unsigned i = 0; i < 4; ++i)
        header[i] = (uint8_t)(length >> (8u * i));
    return true;
}

bool botbase_valid_payload(const char* payload, size_t length)
{
    if (length == 0 || length + 2 >= BOTBASE_LINE_CAP) return false;
    for (size_t i = 0; i < length; ++i)
        if ((unsigned char)payload[i] < 32 || (unsigned char)payload[i] > 126)
            return false;
    return true;
}

bool botbase_expects_reply(const char* line)
{
    static const char* const replies[] = {
#define BOTBASE_REPLY_0(name)
#define BOTBASE_REPLY_1(name) #name,
#define BOTBASE_COMMAND(name, domain, reply) BOTBASE_REPLY_##reply(name)
#include "command_registry.def"
#undef BOTBASE_COMMAND
#undef BOTBASE_REPLY_0
#undef BOTBASE_REPLY_1
    };
    line += strspn(line, " \r\n");
    size_t n = strcspn(line, " \r\n");
    for (size_t i = 0; i < sizeof(replies)/sizeof(replies[0]); ++i)
        if (strlen(replies[i]) == n && memcmp(line, replies[i], n) == 0) return true;
    return false;
}

bool botbase_add_offset(uint64_t base, int64_t offset, uint64_t* result)
{
    if (offset >= 0) {
        uint64_t n = (uint64_t)offset;
        if (n > UINT64_MAX - base) return false;
        *result = base + n;
    } else {
        uint64_t n = (uint64_t)(-(offset + 1)) + 1;
        if (n > base) return false;
        *result = base - n;
    }
    return true;
}

BotbaseLineStatus botbase_line_append(char line[BOTBASE_LINE_CAP],size_t* used,const char* bytes,size_t size,size_t* consumed)
{
    *consumed=0;
    if(*used>=BOTBASE_LINE_CAP-1)return BOTBASE_LINE_INVALID;
    const char* lf=memchr(bytes,'\n',size);
    size_t n=lf?(size_t)(lf-bytes):size;
    /* Match the original reader, which cannot consume LF after cap-1 bytes. */
    if(n>=BOTBASE_LINE_CAP-1-*used)return BOTBASE_LINE_INVALID;
    memcpy(line+*used,bytes,n);
    *used+=n;*consumed=n+(lf!=NULL);
    if(!lf)return BOTBASE_LINE_MORE;
    if(*used && line[*used-1]=='\r')--*used;
    if(!botbase_valid_payload(line,*used))return BOTBASE_LINE_INVALID;
    line[*used]=0;
    return BOTBASE_LINE_READY;
}
