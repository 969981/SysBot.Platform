#ifndef BOTBASE_PROCESS_SESSION_H
#define BOTBASE_PROCESS_SESSION_H
#include <switch.h>
/* Common handle primitives: callers retain their original lock, PID policy,
 * metrics boundaries (attach/detach) and error response semantics. */
bool debug_handle_open(Handle* handle,u64 pid);
void debug_handle_close(Handle* handle);
Result debug_handle_read(Handle handle,void* output,u64 address,u64 size);
Result debug_handle_write(Handle handle,const void* data,u64 address,u64 size);
/* Request-local handle, never the Legacy global debughandle.
 * A borrowed lock must already be held by the caller until end. */
typedef struct {
    Handle handle;
    u64 pid;
    bool locked;
    bool owns_mutex;
} ProcessSession;
bool process_session_begin(ProcessSession* session);
bool process_session_begin_locked(ProcessSession* session);
bool process_session_identity(void* context,uint8_t* out,size_t length);
bool process_session_current(const ProcessSession* session);
bool process_session_read(void* context,uint64_t address,void* output,size_t length);
bool process_session_read_checked(void* context,uint64_t address,void* output,size_t length);
bool process_session_write(void* context,uint64_t address,const uint8_t* data,size_t length);
/* Optional caller-owned counters; no global profiling and no changed write policy.
 * SVC success is not independent memory readback. */
typedef struct {
    uint64_t guard_checks,guard_rejected,guard_ns,svc_calls,svc_failed,svc_ns,bytes_attempted,bytes_svc_success;
} ProcessWriteProfile;
bool process_session_write_profiled(ProcessSession* session,uint64_t address,const uint8_t* data,size_t length,ProcessWriteProfile* profile);
void process_session_end(ProcessSession* session);
#endif
