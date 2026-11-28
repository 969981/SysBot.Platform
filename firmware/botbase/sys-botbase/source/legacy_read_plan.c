#include "legacy_read_plan.h"
#include "wire.h"
#define MERGE_CAP (64u*1024u)
bool legacy_read_size(const uint64_t* offsets,const uint64_t* sizes,size_t count,size_t cap,size_t* total)
{
    if(!offsets || !sizes || !count || !total || cap>BOTBASE_RESPONSE_CAP) return false;
    size_t n=0;
    for(size_t i=0;i<count;++i) {
        if(sizes[i]>cap-n || (sizes[i] && sizes[i]-1>UINT64_MAX-offsets[i])) return false;
        n+=(size_t)sizes[i];
    }
    *total=n; return n!=0;
}
bool legacy_read_ordered(const uint64_t* offsets,const uint64_t* sizes,size_t count,void* output,size_t capacity,bool merge,LegacyReadFn read,void* ctx)
{
    size_t total;
    if(!output || !read || !legacy_read_size(offsets,sizes,count,capacity,&total)) return false;
    size_t pos=0;
    for(size_t i=0;i<count;) {
        if(!sizes[i]) { ++i; continue; }
        size_t end=i+1, n=(size_t)sizes[i];
        while(merge && end<count && sizes[end] && n<=MERGE_CAP && sizes[end]<=MERGE_CAP-n &&
              n<=UINT64_MAX-offsets[i] && offsets[end]==offsets[i]+n) { n+=(size_t)sizes[end]; ++end; }
        uint8_t* dest=(uint8_t*)output+pos;
        if(!read(ctx,offsets[i],dest,n)) {
            if(end==i+1) return false;
            size_t at=0;
            for(size_t j=i;j<end;++j) {
                if(!read(ctx,offsets[j],dest+at,(size_t)sizes[j])) return false;
                at+=(size_t)sizes[j];
            }
        }
        pos+=n; i=end;
    }
    return pos==total;
}
bool legacy_pointer_resolve(uint64_t root,const int64_t* jumps,size_t count,LegacyReadFn read,void* ctx,uint64_t* result)
{
    if(!root || !jumps || !count || count>64 || !read || !result) return false;
    uint64_t value=root;
    for(size_t i=0;i<count;++i) {
        uint64_t address;
        if(!botbase_add_offset(value,jumps[i],&address) || !address || address>UINT64_MAX-7 ||
           !read(ctx,address,&value,sizeof(value)) || !value) return false;
    }
    *result=value; return true;
}
