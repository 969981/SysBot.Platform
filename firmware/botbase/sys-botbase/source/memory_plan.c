#include "memory_plan.h"
#include "wire.h"
#include <stdatomic.h>
#include <stdlib.h>
#include <string.h>

static uint8_t pool[MEMORY_POOL_CAP];
static atomic_flag leased = ATOMIC_FLAG_INIT;
void* memory_buffer_acquire(size_t size)
{
    if (!size || size > BOTBASE_RESPONSE_CAP) return NULL;
    if (size <= sizeof(pool) && !atomic_flag_test_and_set_explicit(&leased,memory_order_acquire)) return pool;
    return malloc(size);
}
void memory_buffer_release(void* buffer, size_t size)
{
    if (!buffer) return;
    if (buffer == pool) {
        /* Clear used bytes before making the reusable lease available. */
        memset(pool,0,size <= sizeof(pool) ? size : sizeof(pool));
        atomic_flag_clear_explicit(&leased,memory_order_release);
    } else free(buffer);
}

bool memory_plan_size(const uint64_t* offsets, const uint64_t* sizes, size_t count, size_t cap, size_t* total)
{
    if (!offsets || !sizes || !total || !count || cap > BOTBASE_RESPONSE_CAP) return false;
    size_t n=0;
    for(size_t i=0;i<count;i++) {
        if(sizes[i]>cap-n || (sizes[i] && sizes[i]-1>UINT64_MAX-offsets[i])) return false;
        n+=(size_t)sizes[i];
    }
    *total=n;
    return n!=0;
}
bool memory_plan_read(const uint64_t* offsets, const uint64_t* sizes, size_t count, void* output, size_t capacity, MemoryReadFn read, void* context)
{
    size_t total;
    if(!output || !read || !memory_plan_size(offsets,sizes,count,capacity,&total)) return false;
    size_t pos=0;
    for(size_t i=0;i<count;) {
        if(!sizes[i]) { i++; continue; }
        size_t end=i+1, length=(size_t)sizes[i];
        /* Preserve original order. Only consecutive, gapless spans are eligible.
         * Never read extra bytes, reorder ranges, or deduplicate volatile reads. */
        while(end<count && sizes[end] && length<=MEMORY_MERGE_CAP &&
              sizes[end]<=MEMORY_MERGE_CAP-length && length<=UINT64_MAX-offsets[i] &&
              offsets[end]==offsets[i]+length) {
            length+=(size_t)sizes[end]; end++;
        }
        uint8_t* dest=(uint8_t*)output+pos;
        if(end==i+1) {
            if(!read(context,offsets[i],dest,length)) return false;
        } else if(!read(context,offsets[i],dest,length)) {
            /* Some system calls reject a larger span across a mapping boundary.
             * Fall back to the original exact ranges, not a partial response. */
            size_t at=0;
            for(size_t j=i;j<end;j++) {
                if(!read(context,offsets[j],dest+at,(size_t)sizes[j])) return false;
                at+=(size_t)sizes[j];
            }
        }
        pos+=length; i=end;
    }
    return pos==total;
}
bool memory_pointer_resolve(PointerPrefix* cache, bool reuse, uint64_t root, const int64_t* jumps, size_t count, MemoryReadFn read, void* context, uint64_t* result)
{
    if(!cache || !jumps || !count || count>MEMORY_POINTER_DEPTH || !root || !read || !result) return false;
    size_t i=0;
    uint64_t value=root;
    if(reuse && cache->root==root) {
        while(i<count && i<cache->count && cache->jumps[i]==jumps[i]) {
            value=cache->values[i]; i++;
        }
    }
    cache->count=0; cache->root=root;
    for(;i<count;i++) {
        uint64_t address;
        if(!botbase_add_offset(value,jumps[i],&address) || !address || address>UINT64_MAX-7 ||
           !read(context,address,&value,sizeof(value)) || !value) return false;
        cache->jumps[i]=jumps[i]; cache->values[i]=value;
    }
    cache->count=count;
    *result=value;
    return true;
}
