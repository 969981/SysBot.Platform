#include "sbp2_frame.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>
static int nibble(char c)
{
    if(c>='0'&&c<='9')return c-'0';
    if(c>='a'&&c<='f')return c-'a'+10;
    return -1;
}
int main(int argc,char** argv)
{
    assert(argc==2);
    FILE* file=fopen(argv[1],"r"); assert(file);
    char line[256]; unsigned count=0;
    while(fgets(line,sizeof(line),file)) {
        char name[64],hex[80]; int accepted=0;
        assert(sscanf(line,"%63s %d %79s",name,&accepted,hex)==3);
        size_t n=strlen(hex); assert(n%2==0);
        uint8_t bytes[40],encoded[32]; Sbp2Header h={0};
        for(size_t i=0;i<n/2;i++) {
            int a=nibble(hex[i*2]),b=nibble(hex[i*2+1]); assert(a>=0&&b>=0); bytes[i]=(uint8_t)((a<<4)|b);
        }
        bool ok=sbp2_decode(bytes,n/2,&h);
        if(ok!=(accepted==1)) { fprintf(stderr,"Vector failed: %s\n",name); return 1; }
        if(ok) assert(sbp2_encode(&h,encoded,sizeof(encoded)) && !memcmp(bytes,encoded,32));
        count++;
    }
    fclose(file); assert(count==26);
    Sbp2Header req={.request_id=5,.command=SBP2_CMD_READ_MAIN,.session_epoch=7,.payload_length=12};
    Sbp2Header res=req; res.flags=SBP2_RESPONSE; res.payload_length=4;
    assert(sbp2_matches(&req,&res)); res.session_epoch=8; assert(!sbp2_matches(&req,&res));
    res.session_epoch=7; res.request_id=6; assert(!sbp2_matches(&req,&res));
    req.command=res.command=SBP2_CMD_HELLO; req.session_epoch=0; res.request_id=5; res.session_epoch=9;
    assert(sbp2_matches(&req,&res));
    assert(sbp2_known_command(SBP2_CMD_READ_MAIN) && !sbp2_known_command(65535));
    puts("SBP/2: 26 shared vectors, correlation and command registry passed");
    return 0;
}
