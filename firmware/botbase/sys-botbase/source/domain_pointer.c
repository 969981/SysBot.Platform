#include <switch.h>
#include <stdlib.h>
#include <string.h>
#include "memory_arguments.h"
#include "response.h"
#include "legacy_read_context.h"

static bool jumps_from(s64* jumps,char** argv,size_t count)
{
    for(size_t i=0;i<count;++i) if(!memory_signed(argv[i],&jumps[i])) return false;
    return true;
}
int command_pointer(int argc,char** argv)
{
    if(argc<2 || argc>65) return 0;
    s64 jumps[64];
    if(!jumps_from(jumps,argv+1,(size_t)argc-1)) { response_empty(); return 0; }
    legacy_safe_pointer_query(jumps,(size_t)argc-1,0,false,false);
    return 0;
}
static int pointer_final(int argc,char** argv,bool relative)
{
    if(argc<3) return 0;
    // Historical pointerRelative accepted oversized chains but resolved to zero.
    if(argc>66) { if(relative) response_hex64(0); return 0; }
    s64 jumps[64],final=0;
    if(!jumps_from(jumps,argv+1,(size_t)argc-2) || !memory_signed(argv[argc-1],&final)) { response_empty(); return 0; }
    legacy_safe_pointer_query(jumps,(size_t)argc-2,final,true,relative);
    return 0;
}
int command_pointerAll(int argc,char** argv) { return pointer_final(argc,argv,false); }
int command_pointerRelative(int argc,char** argv) { return pointer_final(argc,argv,true); }
int command_pointerPeek(int argc,char** argv)
{
    if(argc<4) return 0;
    if(argc>67) { response_empty(); return 0; }
    LegacyPointerRead request={.count=(size_t)argc-3};
    if(!memory_unsigned(argv[1],&request.size) || !memory_signed(argv[argc-1],&request.finalJump) ||
       !jumps_from(request.jumps,argv+2,request.count)) { response_empty(); return 0; }
    legacy_fast_pointer_batch(&request,1);
    return 0;
}
int command_pointerPeekMulti(int argc,char** argv)
{
    if(argc<4) return 0;
    size_t parts=0,fields=0;
    for(int i=1;i<=argc;++i) {
        if(i==argc || !strcmp(argv[i],"*")) {
            if(fields<3 || fields>66 || ++parts>40) { response_empty(); return 0; }
            fields=0;
        } else ++fields;
    }
    LegacyPointerRead* requests=calloc(parts,sizeof(*requests));
    if(!requests) { response_empty(); return 0; }
    size_t item=0,start=1;
    for(int i=1;i<=argc;++i) {
        if(i==argc || !strcmp(argv[i],"*")) {
            LegacyPointerRead* req=&requests[item++];
            req->count=(size_t)i-start-2;
            if(!memory_unsigned(argv[start],&req->size) || !memory_signed(argv[i-1],&req->finalJump) ||
               !jumps_from(req->jumps,argv+start+1,req->count)) { free(requests); response_empty(); return 0; }
            start=(size_t)i+1;
        }
    }
    legacy_fast_pointer_batch(requests,item);
    free(requests);
    return 0;
}
int command_pointerPoke(int argc,char** argv)
{
    if(argc<4 || argc>67) return 0;
    LegacyPointerRead request={.count=(size_t)argc-3};
    if(!memory_signed(argv[argc-1],&request.finalJump) || !jumps_from(request.jumps,argv+2,request.count)) return 0;
    u8* data=memory_payload(argv[1],&request.size);
    if(!data) return 0;
    legacy_safe_pointer_poke(&request,data);
    free(data);
    return 0;
}
