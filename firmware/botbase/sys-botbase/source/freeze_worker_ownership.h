#ifndef BOTBASE_FREEZE_WORKER_OWNERSHIP_H
#define BOTBASE_FREEZE_WORKER_OWNERSHIP_H
#include "freeze_runtime.h"
/* Internal reconciliation seam only, not registered on live transport.
 * Caller holds freezeMutex; supplies trusted boot/incarnation. No Map V2,
 * native readback, or device nonce source is enabled here. */
bool freeze_worker_ownership_bind(FreezeNonce boot,uint64_t incarnation,uint64_t pid,uint64_t title);
bool freeze_worker_ownership_execute(const FreezeRequest* request,FreezeAck* ack);
bool freeze_worker_legacy_mutation_begin(void);
#endif
