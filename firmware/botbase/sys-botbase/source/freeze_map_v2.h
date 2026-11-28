#ifndef BOTBASE_FREEZE_MAP_V2_H
#define BOTBASE_FREEZE_MAP_V2_H
#include "freeze_ownership.h"
#include "freeze_table.h"
#define F2_MAX_BYTES (512u*1024u)
#define F2_CHUNK 4096u
#define F2_HEADER 80u
typedef enum { F2_BEGIN=0,F2_STAGE=1,F2_STATUS=2,F2_VERIFY=3,F2_COMMIT=4,F2_ABORT=5 } F2Op;
typedef enum { F2_OK=0,F2_INVALID=1,F2_IDENTITY=2,F2_STALE=3,F2_BUSY=4,F2_INCOMPLETE=5,F2_INTEGRITY=6,F2_NO_MEMORY=7,F2_FENCED=8 } F2Result;
typedef struct {
    FreezeNonce boot,token;
    uint64_t process,generation,offset;
    uint32_t total,crc;
} F2Manifest;
typedef struct {
    F2Op op;
    F2Manifest manifest;
    uint32_t index,size;
    const uint8_t* data;
} F2Request;
typedef struct {
    F2Manifest manifest;
    FreezeBlock* candidate;
    uint64_t title;
    uint32_t received,count,running_crc;
    bool verified;
} F2Stage;
bool f2_parse(const uint8_t* p,size_t n,F2Request* r);
uint32_t f2_crc_update(uint32_t crc,const uint8_t* p,size_t n);
bool f2_manifest_valid(const F2Manifest* m);
bool f2_manifest_equal(const F2Manifest* a,const F2Manifest* b);
/* All functions require the caller's device lifecycle lock. Core has no device
 * authority: the caller must validate the actual bound PID/title/heap and fence
 * V1/legacy mutation paths. No registered wire command in this candidate. */
F2Result f2_begin(F2Stage* stage,const F2Manifest* m,const FreezeOwnership* owner,uint64_t title,uint64_t heap_size);
F2Result f2_stage(F2Stage* stage,const F2Request* q,const FreezeOwnership* owner,uint64_t title);
F2Result f2_verify(F2Stage* stage,const F2Manifest* m,const FreezeOwnership* owner,uint64_t title);
F2Result f2_commit(F2Stage* stage,const F2Manifest* m,FreezeOwnership* owner,uint64_t title,uint64_t heap_size,FreezeBlock** live);
F2Result f2_abort(F2Stage* stage,const F2Manifest* m,const FreezeOwnership* owner);
void f2_dispose(F2Stage* stage);
void f2_free_table(FreezeBlock* table);
#endif
