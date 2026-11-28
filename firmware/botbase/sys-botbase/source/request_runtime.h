#ifndef BOTBASE_REQUEST_RUNTIME_H
#define BOTBASE_REQUEST_RUNTIME_H
#include "sbp2_session.h"
#include <stdatomic.h>
#define SBP2_REQUEST_CAP (8u+SBP2_MAX_BATCH*(8u+SBP2_MAX_JUMPS*8u))
typedef enum { DEVICE_TCP=1, DEVICE_USB=2, DEVICE_SIMULATOR=3 } DeviceChannel;
typedef enum { REQUEST_EMPTY, REQUEST_RECEIVING, REQUEST_READY, REQUEST_EXECUTING, REQUEST_COMPLETE, REQUEST_RELEASED } RequestState;
typedef struct {
    Sbp2Session protocol;
    DeviceChannel channel;
    bool busy;
} DeviceSession;
typedef struct {
    Sbp2Header header;
    uint8_t* bytes;
    size_t capacity;
    bool leased;
    uint8_t fallback[16];
} ResponseContext;
typedef struct {
    DeviceSession* owner;
    RequestState state;
    Sbp2Header header;
    uint8_t* payload;
    size_t length;
    uint8_t inline_payload[128];
    ResponseContext response;
} RequestContext;
/* Shared epoch allocator, never wraps or issues zero. */
bool device_epoch_next(atomic_uint_least32_t* counter,uint32_t* epoch);
bool device_session_open(DeviceSession* device,DeviceChannel channel,uint32_t epoch,uint32_t capabilities,uint32_t max_payload);
void device_session_close(DeviceSession* device);
bool request_begin(RequestContext* request,DeviceSession* owner,const Sbp2Header* header);
bool request_received(RequestContext* request,size_t length);
size_t request_response_capacity(const RequestContext* request);
bool request_execute(RequestContext* request,Sbp2ReadBackend backend,void* context);
void request_release(RequestContext* request);
#endif
