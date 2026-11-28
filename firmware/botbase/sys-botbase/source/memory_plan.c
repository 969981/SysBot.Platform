#include "memory_plan.h"
#include "wire.h"
#include <stdatomic.h>
#include <stdlib.h>
#include <string.h>

static uint8_t pool[MEMORY_POOL_CAP];
static atomic_flag leased = ATOMIC_FLAG_INIT;
static _Atomic uint64_t live_response,peak_response,live_heap_response,peak_heap_response;
static _Atomic uint64_t live_heap_request,peak_heap_request,allocation_failures;
static void track(_Atomic uint64_t* live,_Atomic uint64_t* peak,size_t size,bool acquire)
{
    if(!acquire){atomic_fetch_sub_explicit(live,size,memory_order_relaxed);return;}
    uint64_t now=atomic_fetch_add_explicit(live,size,memory_order_relaxed)+size;
    uint64_t old=atomic_load_explicit(peak,memory_order_relaxed);
    while(old<now && !atomic_compare_exchange_weak_explicit(peak,&old,now,memory_order_relaxed,memory_order_relaxed)){}
}
void memory_track_request(size_t size,bool acquire){track(&live_heap_request,&peak_heap_request,size,acquire);}
MemoryRuntimeStats memory_runtime_stats(void)
{
    return (MemoryRuntimeStats){
        atomic_load_explicit(&live_response,memory_order_relaxed),atomic_load_explicit(&peak_response,memory_order_relaxed),
        atomic_load_explicit(&live_heap_response,memory_order_relaxed),atomic_load_explicit(&peak_heap_response,memory_order_relaxed),
        atomic_load_explicit(&live_heap_request,memory_order_relaxed),atomic_load_explicit(&peak_heap_request,memory_order_relaxed),
        atomic_load_explicit(&allocation_failures,memory_order_relaxed)};
}
void* memory_buffer_acquire(size_t size)
{
    if (!size || size > BOTBASE_RESPONSE_CAP) return NULL;
    if (size <= sizeof(pool) && !atomic_flag_test_and_set_explicit(&leased,memory_order_acquire)){
        track(&live_response,&peak_response,size,true);return pool;
    }
    void* buffer=malloc(size);
    if(buffer){track(&live_heap_response,&peak_heap_response,size,true);track(&live_response,&peak_response,size,true);}
    else atomic_fetch_add_explicit(&allocation_failures,1,memory_order_relaxed);
    return buffer;
}
void memory_buffer_release(void* buffer, size_t size)
{
    if (!buffer) return;
    track(&live_response,&peak_response,size,false);
    if (buffer == pool) {
        /* Clear used bytes before making the reusable lease available. */
        memset(pool,0,size <= sizeof(pool) ? size : sizeof(pool));
        atomic_flag_clear_explicit(&leased,memory_order_release);
    } else {track(&live_heap_response,&peak_heap_response,size,false);free(buffer);}
}

bool memory_read_chunks(uint64_t address, void* output, size_t length, size_t chunk_limit, MemoryReadFn read, void* context)
{
    if(!output || !read || !length || !chunk_limit || length>BOTBASE_RESPONSE_CAP ||
       length-1>UINT64_MAX-address) return false;
    uint8_t* dest=output;
    for(size_t pos=0;pos<length;) {
        size_t n=length-pos;
        if(n>chunk_limit) n=chunk_limit;
        if(!read(context,address+pos,dest+pos,n)) return false;
        pos+=n;
    }
    return true;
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
