#include "performance_metrics.h"
#include "response.h"
#include "hex_encode.h"
#include <inttypes.h>
#include <stdio.h>
#include <string.h>

static ResponseSink sink;
static bool emitted, failed, tcp_coalesce;
void response_set_tcp_coalesce(bool enabled){tcp_coalesce=enabled;}
void response_bind(ResponseSink value) { sink = value; emitted = failed = false; }
bool response_unbind(void) { bool ok = !failed; sink = (ResponseSink){0}; return ok; }
bool response_failed(void) { return failed; }
void response_begin(void) { emitted = false; }
bool response_emitted(void) { return emitted; }
static void write_part(const void* data, size_t size)
{
    if (failed) return;
    uint64_t start = perf_now();
    if (!sink.write || !sink.write(sink.context, data, size)) failed = true;
    perf_record(PERF_SINK, start, failed);
}
static bool start(void)
{
    if (emitted) { failed = true; return false; }
    emitted = true;
    return !failed;
}
static void line(const char* data, size_t size)
{
    /* Small text/number replies can share one sink call; no unbounded copy. */
    if(tcp_coalesce && !sink.binary && size && size<=256){
        char buffer[257];memcpy(buffer,data,size);buffer[size]='\n';
        write_part(buffer,size+1);return;
    }
    if (size) write_part(data, size);
    write_part("\n", 1);
}
static void number(uint64_t value, unsigned width, const char* text)
{
    if (!start()) return;
    if (sink.binary) {
        uint8_t bytes[8];
        for (unsigned i = 0; i < width; ++i) bytes[i] = (uint8_t)(value >> (8*i));
        write_part(bytes, width);
    } else line(text, strlen(text));
}
bool response_echo(const void* data, size_t size)
{
    if (sink.binary) write_part(data, size);
    else line(data, size);
    return !failed;
}
void response_empty(void) { if (!start()) return; if (sink.binary) write_part(NULL, 0); else line("", 0); }
void response_bytes(const void* data, size_t size, bool lower_hex)
{
    if (!start()) return;
    if (sink.binary) { write_part(data, size); return; }
    const uint8_t* bytes = data;
    char chunk[8193]; /* 4 KiB raw plus optional final LF. */
    for (size_t pos = 0; pos < size && !failed;) {
        size_t n = size - pos > 4096u ? 4096u : size-pos;
        uint64_t start = perf_now();
        botbase_hex_encode(bytes+pos,chunk,n,lower_hex);
        perf_record(PERF_ENCODE, start, false);
        pos += n;
        if(tcp_coalesce && pos==size){
            chunk[n*2]='\n';
            write_part(chunk,n*2+1);
            return;
        }
        write_part(chunk,n*2);
    }
    write_part("\n", 1);
}
void response_hex64(uint64_t value) { char s[32]; snprintf(s,sizeof(s),"%016" PRIX64,value); number(value,8,s); }
void response_i32(int32_t value) { char s[32]; snprintf(s,sizeof(s),"%" PRId32,value); number((uint32_t)value,4,s); }
void response_u32(uint32_t value) { char s[32]; snprintf(s,sizeof(s),"%" PRIu32,value); number(value,4,s); }
void response_bool(bool value) { number(value?1:0,1,value?"1":"0"); }
void response_freeze_count(uint32_t value) { char s[32]; snprintf(s,sizeof(s),"%02" PRIX32,value); number(value,4,s); }
void response_text_fixed(const char* data, size_t size)
{
    if (!start()) return;
    if (sink.binary) write_part(data,size);
    else { size_t n=0; while(n<size && data[n]) ++n; line(data,n); }
}
void response_text(const char* text) { response_text_fixed(text,strlen(text)+1); }
void response_clock_status(uint16_t value) { char s[16]; snprintf(s,sizeof(s),"%u",(unsigned)value); number(value,2,s); }
void response_clock_time(int64_t value) { char s[32]; snprintf(s,sizeof(s),"%" PRId64,value); number((uint64_t)value,8,s); }
