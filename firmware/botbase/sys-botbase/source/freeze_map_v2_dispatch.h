#ifndef BOTBASE_FREEZE_MAP_V2_DISPATCH_H
#define BOTBASE_FREEZE_MAP_V2_DISPATCH_H
#include "freeze_map_v2.h"
#define F2_ACK_SIZE 96u
typedef enum { F2_STATE_UNKNOWN=0,F2_STATE_STAGING=1,F2_STATE_VERIFIED=2,F2_STATE_COMMITTED=3,F2_STATE_ABORTED=4 } F2State;
typedef struct {
    F2Stage stage;
    F2Manifest receipt;
    uint64_t receipt_title;
    bool has_receipt;
    bool v2_live;
} F2Transaction;
/* Portable dispatcher; NOT wired into the SBP/2 session. Caller holds worker
 * mutex, validates actual process identity/heap, and publishes worker state
 * before unlocking. v2_live remains set until explicit runtime teardown.
 * No implicit disconnect abort or receipt expiry. */
bool f2_dispatch(F2Transaction* t,const uint8_t* p,size_t n,uint8_t* out,size_t cap,
    FreezeOwnership* owner,uint64_t title,uint64_t heap,FreezeBlock** live,bool identity_valid);
bool f2_v1_mutation_allowed(const F2Transaction* t);
void f2_transaction_dispose(F2Transaction* t);
#endif
