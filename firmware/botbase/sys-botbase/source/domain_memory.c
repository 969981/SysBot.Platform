#include "commands.h"
#include "memory_arguments.h"
#include "response.h"

/* Reject malformed fields before allocating a process handle. Keep no-ACK
 * mutations and Legacy empty query responses. */
static int read_one(int argc,char** argv,ReadBase base)
{
    u64 offset,size;
    if(argc!=3 || !memory_unsigned(argv[1],&offset) || !memory_unsigned(argv[2],&size)){
        response_empty();return 0;
    }
    if(base==READ_ABSOLUTE)peekInfinite(offset,size);
    else peekRelative(base,offset,size);
    return 0;
}
static int read_multi(int argc,char** argv,ReadBase base)
{
    if(argc<3 || argc%2==0){response_empty();return 0;}
    size_t count=(size_t)(argc-1)/2;
    if(count>BOTBASE_LINE_CAP/4){response_empty();return 0;}
    u64* ranges=malloc(2*count*sizeof(*ranges));
    if(!ranges){response_empty();return 0;}
    u64* sizes=ranges+count;
    bool ok=true;
    for(size_t i=0;ok && i<count;i++)
        ok=memory_unsigned(argv[2*i+1],&ranges[i]) && memory_unsigned(argv[2*i+2],&sizes[i]);
    if(ok)peekRelativeMulti(base,ranges,sizes,count);
    else response_empty();
    free(ranges);return 0;
}
static int write_one(int argc,char** argv,ReadBase base)
{
    u64 offset,size=0;
    if(argc!=3 || !memory_unsigned(argv[1],&offset))return 0;
    u8* data=memory_payload(argv[2],&size);
    if(data)pokeRelative(base,offset,size,data);
    free(data);return 0;
}
int command_peek(int argc,char** argv){return read_one(argc,argv,READ_HEAP);}
int command_peekMain(int argc,char** argv){return read_one(argc,argv,READ_MAIN);}
int command_peekAbsolute(int argc,char** argv){return read_one(argc,argv,READ_ABSOLUTE);}
int command_peekMulti(int argc,char** argv){return read_multi(argc,argv,READ_HEAP);}
int command_peekMainMulti(int argc,char** argv){return read_multi(argc,argv,READ_MAIN);}
int command_peekAbsoluteMulti(int argc,char** argv){return read_multi(argc,argv,READ_ABSOLUTE);}
int command_poke(int argc,char** argv){return write_one(argc,argv,READ_HEAP);}
int command_pokeMain(int argc,char** argv){return write_one(argc,argv,READ_MAIN);}
int command_pokeAbsolute(int argc,char** argv){return write_one(argc,argv,READ_ABSOLUTE);}
