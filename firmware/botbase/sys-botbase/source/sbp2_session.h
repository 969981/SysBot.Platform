#ifndef SBP2_SESSION_H
#define SBP2_SESSION_H
#include "sbp2_frame.h"
#define SBP2_READ_CAPS (SBP2_CAP_READ_MEMORY|SBP2_CAP_READ_BATCH|SBP2_CAP_READ_POINTER|SBP2_CAP_POINTER_PREFIX_REUSE)
#define SBP2_META_CAPS (SBP2_CAP_METRICS|SBP2_CAP_DEVICE_IDENTITY)
#define SBP2_IDENTITY_SIZE 72u
#define SBP2_METRICS_SIZE 120u
#define SBP2_MAX_BATCH 40u
#define SBP2_MAX_JUMPS 65u
typedef struct {
    uint32_t epoch, last_request, capabilities, max_payload;
    uint32_t supported, server_limit;
    bool active, closed;
} Sbp2Session;
typedef struct {
    uint16_t command;
    uint32_t bytes, count, base, flags;
    const uint8_t* payload;
    size_t payload_length;
} Sbp2ReadPlan;
typedef struct { uint64_t offset; uint32_t length; } Sbp2Range;
typedef struct { uint32_t length, count; int64_t jumps[SBP2_MAX_JUMPS]; } Sbp2Pointer;
typedef bool (*Sbp2ReadBackend)(void* context,const Sbp2ReadPlan* plan,uint8_t* output,size_t length);
bool sbp2_session_init(Sbp2Session* session,uint32_t fresh_epoch,uint32_t supported,uint32_t max_payload);
void sbp2_session_close(Sbp2Session* session);
bool sbp2_read_plan(uint16_t command,const uint8_t* data,size_t length,uint32_t limit,Sbp2ReadPlan* plan);
bool sbp2_plan_range(const Sbp2ReadPlan* plan,uint32_t index,Sbp2Range* range);
bool sbp2_plan_pointer(const Sbp2ReadPlan* plan,uint32_t index,Sbp2Pointer* pointer);
/* Synchronous single-owner dispatch. Request and output buffers must not overlap.
 * false = fatal framing/session misuse; transport must close. Response payload
 * is valid only on true and for exactly response.payload_length bytes. */
bool sbp2_dispatch(Sbp2Session* session,const Sbp2Header* request,const uint8_t* payload,size_t length,
    Sbp2Header* response,uint8_t* output,size_t capacity,Sbp2ReadBackend backend,void* context);
#endif
