#include "response.h"
#include <stdio.h>
#include <stdlib.h>
#include "wire.h"
static bool sink(void* context,const void* bytes,size_t count)
{
    return !count || fwrite(bytes,1,count,context)==count;
}
int main(int argc,char** argv)
{
    if(argc!=3)return 1;
    FILE* in=fopen(argv[1],"rb");
    if(!in)return 2;
    if(fseek(in,0,SEEK_END)){fclose(in);return 3;}
    long n=ftell(in);
    if(n<=0 || (unsigned long)n>BOTBASE_RESPONSE_CAP || fseek(in,0,SEEK_SET)){fclose(in);return 4;}
    uint8_t* data=malloc((size_t)n);
    if(!data){fclose(in);return 5;}
    bool ok=fread(data,1,(size_t)n,in)==(size_t)n;
    fclose(in);
    FILE* out=ok?fopen(argv[2],"wb"):NULL;
    if(out){
        response_bind((ResponseSink){false,sink,out});
        response_bytes(data,(size_t)n,false);
        ok=response_unbind();
        if(fclose(out))ok=false;
    }else ok=false;
    free(data);
    return ok?0:6;
}
