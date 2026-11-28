#ifndef BOTBASE_RESPONSE_H
#define BOTBASE_RESPONSE_H
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
typedef bool (*ResponseWrite)(void* context, const void* data, size_t size);
typedef struct { bool binary; ResponseWrite write; void* context; } ResponseSink;
/* Bound only for one serialized dispatch. No process-global stdout routing. */
/* Startup-only TCP tuning; binary sinks always retain their framing. */
void response_set_tcp_coalesce(bool enabled);
void response_bind(ResponseSink sink);
bool response_unbind(void);
bool response_failed(void);
bool response_echo(const void* data, size_t size);
void response_empty(void);
void response_bytes(const void* data, size_t size, bool lower_hex);
void response_hex64(uint64_t value);
void response_i32(int32_t value);
void response_u32(uint32_t value);
void response_bool(bool value);
void response_freeze_count(uint32_t count);
void response_text_fixed(const char* data, size_t size);
void response_text(const char* text);
void response_clock_status(uint16_t value);
void response_clock_time(int64_t value);
void response_begin(void);
bool response_emitted(void);
#endif
