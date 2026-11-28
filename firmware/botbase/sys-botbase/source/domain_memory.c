#include <switch.h>
#include <stdlib.h>
#include "memory_arguments.h"
#include "response.h"
#include "legacy_read_context.h"

/* Every handler uses the same request-owned access context, regardless of variant. */
static int single_read(int argc,char** argv,LegacyReadBase base)
{
    if(argc!=3) return 0;
    u64 offset=0,size=0;
    if(!memory_unsigned(argv[1],&offset) || !memory_unsigned(argv[2],&size)) { response_empty(); return 0; }
    legacy_fast_peek(base,offset,size,true);
    return 0;
}
static int multi_read(int argc,char** argv,LegacyReadBase base)
{
    if(argc<3 || argc%2==0) return 0;
    size_t count=(size_t)(argc-1)/2;
    // Heap allocation avoids command-length-controlled stack exhaustion.
    u64* values=malloc(count*2*sizeof(*values));
    if(!values) { response_empty(); return 0; }
    u64* offsets=values; u64* sizes=values+count;
    for(size_t i=0;i<count;++i) {
        if(!memory_unsigned(argv[2*i+1],&offsets[i]) || !memory_unsigned(argv[2*i+2],&sizes[i])) {
            free(values); response_empty(); return 0;
        }
    }
    legacy_fast_multi(base,offsets,sizes,count);
    free(values);
    return 0;
}
static int single_write(int argc,char** argv,LegacyReadBase base)
{
    if(argc!=3) return 0;
    u64 offset=0,size=0;
    if(!memory_unsigned(argv[1],&offset)) return 0;
    u8* data=memory_payload(argv[2],&size);
    if(!data) return 0;
    legacy_safe_poke(base,offset,size,data);
    free(data);
    return 0;
}
int command_peek(int argc,char** argv) { return single_read(argc,argv,LEGACY_HEAP); }
int command_peekMain(int argc,char** argv) { return single_read(argc,argv,LEGACY_MAIN); }
int command_peekAbsolute(int argc,char** argv) { return single_read(argc,argv,LEGACY_ABSOLUTE); }
int command_peekMulti(int argc,char** argv) { return multi_read(argc,argv,LEGACY_HEAP); }
int command_peekMainMulti(int argc,char** argv) { return multi_read(argc,argv,LEGACY_MAIN); }
int command_peekAbsoluteMulti(int argc,char** argv) { return multi_read(argc,argv,LEGACY_ABSOLUTE); }
int command_poke(int argc,char** argv) { return single_write(argc,argv,LEGACY_HEAP); }
int command_pokeMain(int argc,char** argv) { return single_write(argc,argv,LEGACY_MAIN); }
int command_pokeAbsolute(int argc,char** argv) { return single_write(argc,argv,LEGACY_ABSOLUTE); }
