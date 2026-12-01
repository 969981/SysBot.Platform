#include "freeze_map_v2.h"
#include <stdlib.h>
#include <string.h>

bool f2_manifest_valid(const F2Manifest* m){
    return m&&fo_nonzero(m->boot)&&fo_nonzero(m->token)&&m->process&&m->generation&&
        m->total&&m->total<=F2_MAX_BYTES&&m->offset<=UINT64_MAX-(m->total-1u);
}
bool f2_manifest_equal(const F2Manifest* a,const F2Manifest* b){
    return fo_equal(a->boot,b->boot)&&fo_equal(a->token,b->token)&&a->process==b->process&&
        a->generation==b->generation&&a->offset==b->offset&&a->total==b->total&&a->crc==b->crc;
}
static uint32_t chunk_size(uint32_t total,uint32_t index){
    if(index>=(total+F2_CHUNK-1u)/F2_CHUNK)return 0;
    uint32_t rest=total-index*F2_CHUNK;return rest>F2_CHUNK?F2_CHUNK:rest;
}
bool f2_parse(const uint8_t* p,size_t n,F2Request* r){
    if(!p||!r||n<F2_HEADER||fo_get32(p)>F2_ABORT||fo_get32(p+76))return false;
    uint32_t size=fo_get32(p+4),index=fo_get32(p+72);
    if(size>F2_CHUNK||n!=F2_HEADER+size)return false;
    F2Manifest m={{fo_get64(p+8),fo_get64(p+16)},{fo_get64(p+40),fo_get64(p+48)},
        fo_get64(p+24),fo_get64(p+32),fo_get64(p+56),fo_get32(p+64),fo_get32(p+68)};
    if(!f2_manifest_valid(&m))return false;
    F2Op op=(F2Op)fo_get32(p);
    if(op==F2_STAGE){if(!size||size!=chunk_size(m.total,index))return false;}
    else if(size||index)return false;
    *r=(F2Request){op,m,index,size,p+F2_HEADER};return true;
}
/* IEEE CRC32, integrity only (not authentication). Caller initializes UINT32_MAX
 * and complements final value. Ordered fixed chunks make CRC deterministic. */
uint32_t f2_crc_update(uint32_t crc,const uint8_t* p,size_t n){
    for(size_t i=0;i<n;i++){crc^=p[i];for(unsigned j=0;j<8;j++)crc=(crc>>1)^(0xEDB88320u & (0u-(crc&1u)));}
    return crc;
}
static F2Result check(const F2Manifest* m,const FreezeOwnership* owner){
    if(!f2_manifest_valid(m)||!owner)return F2_INVALID;
    if(!fo_equal(m->boot,owner->boot)||m->process!=owner->process)return F2_IDENTITY;
    if(owner->generation!=m->generation)return F2_STALE;
    if(owner->mode!=FO_MODE_IDLE&&owner->mode!=FO_MODE_ACTIVE)return F2_FENCED;
    if(owner->generation==UINT64_MAX)return F2_STALE;
    return F2_OK;
}
static bool range(const F2Manifest* m,uint64_t heap){return m->offset<heap&&m->total<=heap-m->offset;}
void f2_free_table(FreezeBlock* table){
    if(!table)return;
    for(unsigned i=0;i<FREEZE_DIC_LENGTH;i++)free(table[i].vData);
    free(table);
}
void f2_dispose(F2Stage* s){
    if(!s)return;
    f2_free_table(s->candidate);*s=(F2Stage){0};
}
F2Result f2_begin(F2Stage* s,const F2Manifest* m,const FreezeOwnership* owner,uint64_t title,uint64_t heap){
    if(!s||!title)return F2_INVALID;
    F2Result result=check(m,owner);if(result!=F2_OK)return result;
    if(s->candidate)return F2_BUSY;
    if(!range(m,heap))return F2_INVALID;
    FreezeBlock* table=calloc(FREEZE_DIC_LENGTH,sizeof(*table));if(!table)return F2_NO_MEMORY;
    *s=(F2Stage){.manifest=*m,.candidate=table,.title=title,.running_crc=UINT32_MAX};return F2_OK;
}
static F2Result check_stage(const F2Stage* s,const F2Manifest* m,const FreezeOwnership* owner,uint64_t title){
    F2Result result=check(m,owner);if(result!=F2_OK)return result;
    if(!s||!s->candidate||!f2_manifest_equal(&s->manifest,m))return F2_BUSY;
    if(s->title!=title)return F2_IDENTITY;
    return F2_OK;
}
F2Result f2_stage(F2Stage* s,const F2Request* q,const FreezeOwnership* owner,uint64_t title){
    if(!q||q->op!=F2_STAGE)return F2_INVALID;
    F2Result result=check_stage(s,&q->manifest,owner,title);if(result!=F2_OK)return result;
    if(s->verified||q->index!=s->count||q->index>=FREEZE_DIC_LENGTH||!q->data||
        !q->size||q->size!=chunk_size(s->manifest.total,q->index))return F2_INVALID;
    uint8_t* data=malloc(q->size);if(!data)return F2_NO_MEMORY;
    memcpy(data,q->data,q->size);
    s->candidate[s->count]=(FreezeBlock){1,s->manifest.offset+s->received,data,q->size,title};
    s->running_crc=f2_crc_update(s->running_crc,data,q->size);
    s->received+=q->size;s->count++;return F2_OK;
}
F2Result f2_verify(F2Stage* s,const F2Manifest* m,const FreezeOwnership* owner,uint64_t title){
    F2Result result=check_stage(s,m,owner,title);if(result!=F2_OK)return result;
    if(s->received!=m->total||s->count!=(m->total+F2_CHUNK-1u)/F2_CHUNK)return F2_INCOMPLETE;
    /* Recompute actual table, not only rolling state. No live table changes. */
    uint32_t crc=UINT32_MAX,used=0;
    for(uint32_t i=0;i<s->count;i++){
        const FreezeBlock* b=&s->candidate[i];uint32_t size=chunk_size(m->total,i);
        if(!b->state||!b->vData||b->address!=m->offset+used||b->size!=size||b->titleId!=title)return F2_INTEGRITY;
        crc=f2_crc_update(crc,b->vData,size);used+=size;
    }
    if(used!=m->total||~crc!=m->crc||crc!=s->running_crc)return F2_INTEGRITY;
    s->verified=true;return F2_OK;
}
F2Result f2_commit(F2Stage* s,const F2Manifest* m,FreezeOwnership* owner,uint64_t title,uint64_t heap,FreezeBlock** live){
    F2Result result=check_stage(s,m,owner,title);if(result!=F2_OK)return result;
    if(!live||!*live||*live==s->candidate||!range(m,heap))return F2_INVALID;
    if(!s->verified)return F2_INCOMPLETE;
    result=f2_verify(s,m,owner,title);if(result!=F2_OK)return result;
    /* All potentially failing work completed. Pointer swap + generation/mode
     * publish under the worker mutex. Caller must set worker state before unlock.
     * Freeing old table is safe only because no worker can retain a reference. */
    FreezeBlock* old=*live;
    *live=s->candidate;s->candidate=NULL;
    owner->generation++;owner->mode=FO_MODE_ACTIVE;owner->owner=(FreezeNonce){0,0};
    *s=(F2Stage){0};f2_free_table(old);return F2_OK;
}
F2Result f2_abort(F2Stage* s,const F2Manifest* m,const FreezeOwnership* owner){
    if(!s||!s->candidate||!owner||!f2_manifest_valid(m))return F2_INVALID;
    if(!fo_equal(m->boot,owner->boot)||m->process!=owner->process)return F2_IDENTITY;
    if(!f2_manifest_equal(&s->manifest,m))return F2_BUSY;
    /* Explicit discard of staging memory is safe even after generation changes.
     * Does not mutate live map, generation, worker state or ownership. */
    f2_dispose(s);return F2_OK;
}
