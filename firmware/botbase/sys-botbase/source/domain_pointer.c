#include "commands.h"
#include "memory_arguments.h"
#include "response.h"

static bool parse_jumps(char** argv,size_t count,s64* jumps)
{
    if(!count || count>64)return false;
    for(size_t i=0;i<count;i++)if(!memory_signed(argv[i],&jumps[i]))return false;
    return true;
}
static int pointer_query(int argc,char** argv,bool add,bool relative)
{
    if(argc<(add?3:2) || argc>(add?66:65)){response_empty();return 0;}
    size_t count=(size_t)argc-1-(add?1:0);
    s64 jumps[64],finalJump=0;
    if(!parse_jumps(argv+1,count,jumps) || (add && !memory_signed(argv[argc-1],&finalJump))){
        response_empty();return 0;
    }
    queryMainPointer(jumps,count,finalJump,add,relative);
    return 0;
}
int command_pointer(int argc,char** argv){return pointer_query(argc,argv,false,false);}
int command_pointerAll(int argc,char** argv){return pointer_query(argc,argv,true,false);}
int command_pointerRelative(int argc,char** argv){return pointer_query(argc,argv,true,true);}
static bool parse_request(char** argv,size_t fields,PointerReadRequest* r)
{
    if(fields<3 || fields>66)return false;
    r->count=fields-2;
    return memory_unsigned(argv[0],&r->size) && memory_signed(argv[fields-1],&r->finalJump)
        && parse_jumps(argv+1,r->count,r->jumps);
}
int command_pointerPeek(int argc,char** argv)
{
    PointerReadRequest r={0};
    if(argc<4 || !parse_request(argv+1,(size_t)argc-1,&r)){response_empty();return 0;}
    peekPointerBatch(&r,1,false);return 0;
}
int command_pointerPeekMulti(int argc,char** argv)
{
    if(argc<4){response_empty();return 0;}
    PointerReadRequest requests[40]={0};
    size_t count=0;int first=1;
    for(int i=1;i<=argc;i++){
        if(i==argc || !strcmp(argv[i],"*")){
            if(count==40 || !parse_request(argv+first,(size_t)(i-first),&requests[count])){
                response_empty();return 0;
            }
            count++;first=i+1;
        }
    }
    peekPointerBatch(requests,count,false);return 0;
}
int command_pointerPoke(int argc,char** argv)
{
    if(argc<4 || argc>67)return 0;
    s64 jumps[64],finalJump;
    size_t count=(size_t)argc-3;u64 size=0;
    if(!parse_jumps(argv+2,count,jumps) || !memory_signed(argv[argc-1],&finalJump))return 0;
    u8* data=memory_payload(argv[1],&size);
    if(data)pokeMainPointer(jumps,count,finalJump,size,data);
    free(data);return 0;
}
