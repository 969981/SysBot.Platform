#ifndef BOTBASE_PROCESS_SESSION_H
#define BOTBASE_PROCESS_SESSION_H
#include <switch.h>
/* Binary request-local handle, never the Legacy global debughandle.
 * Caller owns the context until end; no copying or retention across requests. */
typedef struct {
    Handle handle;
    u64 pid;
    bool locked;
} ProcessSession;
bool process_session_begin(ProcessSession* session);
bool process_session_identity(void* context,uint8_t* out,size_t length);
bool process_session_current(const ProcessSession* session);
bool process_session_read(void* context,uint64_t address,void* output,size_t length);
void process_session_end(ProcessSession* session);
#endif
