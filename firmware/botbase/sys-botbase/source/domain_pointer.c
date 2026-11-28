#include <switch.h>
#include <stdlib.h>
#include <string.h>
#include "util.h"
#include "response.h"
#include "legacy_read_context.h"

static void jumps_from(s64* jumps,char** argv,size_t count)
{
    for(size_t i=0;i<count;++i) jumps[i]=parseStringToSignedLong(argv[i]);
}
int command_pointer(int argc,char** argv)
{
    if(argc<2 || argc>65) return 0;
    s64 jumps[64]; jumps_from(jumps,argv+1,(size_t)argc-1);
    legacy_safe_pointer_query(jumps,(size_t)argc-1,0,false,false);
    return 0;
}
static int pointer_final(int argc,char** argv,bool relative)
{
    if(argc<3) return 0;
    // Historical pointerRelative accepted oversized chains but resolved to zero.
    if(argc>66) { if(relative) response_hex64(0); return 0; }
    s64 jumps[64]; jumps_from(jumps,argv+1,(size_t)argc-2);
    legacy_safe_pointer_query(jumps,(size_t)argc-2,parseStringToSignedLong(argv[argc-1]),true,relative);
    return 0;
}
int command_pointerAll(int argc,char** argv) { return pointer_final(argc,argv,false); }
int command_pointerRelative(int argc,char** argv) { return pointer_final(argc,argv,true); }
int command_pointerPeek(int argc,char** argv)
{
    if(argc<4) return 0;
    if(argc>67) { response_empty(); return 0; }
    LegacyPointerRead request={.size=parseStringToInt(argv[1]),.finalJump=parseStringToSignedLong(argv[argc-1]),.count=(size_t)argc-3};
    jumps_from(request.jumps,argv+2,request.count);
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
            req->size=parseStringToSignedLong(argv[start]);
            req->finalJump=parseStringToSignedLong(argv[i-1]);
            req->count=(size_t)i-start-2;
            jumps_from(req->jumps,argv+start+1,req->count);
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
    LegacyPointerRead request={.finalJump=parseStringToSignedLong(argv[argc-1]),.count=(size_t)argc-3};
    jumps_from(request.jumps,argv+2,request.count);
    u8* data=parseStringToByteBuffer(argv[1],&request.size);
    legacy_safe_pointer_poke(&request,data);
    free(data);
    return 0;
}
