#ifndef BOTBASE_FREEZE_WORKER_OWNERSHIP_H
#define BOTBASE_FREEZE_WORKER_OWNERSHIP_H
#include "freeze_runtime.h"
#include "freeze_map_v2_dispatch.h"
/* Internal reconciliation seam only, not registered on live transport.
 * Caller holds freezeMutex. Device bind uses CSRNG; staged Map V2 and
 * first-generation readback are internal, not negotiated wire capabilities. */
bool freeze_worker_ownership_bind(FreezeNonce boot,uint64_t incarnation,uint64_t pid,uint64_t title);
bool freeze_worker_ownership_execute(const FreezeRequest* request,FreezeAck* ack);
bool freeze_worker_legacy_mutation_begin(void);
bool freeze_worker_ownership_bind_device(uint64_t pid,uint64_t title,FreezeNonce* boot,uint64_t* incarnation);
bool freeze_worker_map_v2_dispatch(const uint8_t* p,size_t n,uint8_t* out,size_t cap);
/* Readback evidence of the current active generation, not a continuous guarantee. */
bool freeze_worker_v2_readback_verified(void);
/* Wire backend adapter, caller holds freezeMutex. */
bool freeze_worker_wire_dispatch(uint16_t command,const uint8_t* p,size_t n,uint8_t* out,size_t cap);
#endif
