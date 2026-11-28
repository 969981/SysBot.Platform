#include "sbp2_session.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>
static unsigned calls;
static bool fail_read;
static bool backend(void* context,const Sbp2ReadPlan* plan,uint8_t* out,size_t size)
{
    (void)context; calls++; assert(plan->bytes==size);
    if(plan->command==SBP2_CMD_CAPTURE_SCREENSHOT){memset(out,0,size);out[0]=4;out[4]=255;out[5]=216;out[6]=255;out[7]=217;return !fail_read;}
    memset(out,0x5a,size);return !fail_read;
}
static unsigned nibble(char c){return c>='a'?(unsigned)(c-'a'+10):(unsigned)(c-'0');}
int main(int argc,char** argv)
{
    assert(argc==2); FILE* file=fopen(argv[1],"r");assert(file);
    char line[1024];unsigned count=0;
    while(fgets(line,sizeof(line),file)){
        char name[64],hex[800];unsigned cmd,limit,valid,bytes,reuse;
        assert(sscanf(line,"%63s %u %u %u %u %u %799s",name,&cmd,&limit,&valid,&bytes,&reuse,hex)==7);
        uint8_t data[400];size_t n=strlen(hex)/2;
        for(size_t i=0;i<n;i++)data[i]=(uint8_t)(nibble(hex[2*i])*16+nibble(hex[2*i+1]));
        Sbp2ReadPlan plan;
        bool ok=sbp2_read_plan((uint16_t)cmd,data,n,limit,&plan);
        assert(ok==(valid!=0));if(ok){assert(plan.bytes==bytes && plan.flags==reuse);
            if(cmd==SBP2_CMD_READ_POINTER){Sbp2Pointer p;assert(sbp2_plan_pointer(&plan,0,&p)&&p.jumps[1]==-8);}
            if(cmd==SBP2_CMD_READ_BATCH){Sbp2Range r;assert(sbp2_plan_range(&plan,1,&r)&&r.offset==32&&r.length==8);}
        } count++;
    }
    fclose(file);assert(count==14);
    Sbp2Session s;assert(sbp2_session_init(&s,42,SBP2_READ_CAPS|SBP2_CAP_WRITE_ACK,1024));
    uint8_t hello[]={255,0,0,0,0,8,0,0},out[64],read[]={0,1,0,0,0,0,0,0,4,0,0,0};
    Sbp2Header req={.request_id=1,.command=SBP2_CMD_HELLO,.payload_length=8},res;
    assert(sbp2_dispatch(&s,&req,hello,8,&res,out,sizeof(out),backend,NULL));
    assert(s.active && res.session_epoch==42 && res.payload_length==16 && out[0]==15 && out[4]==0 && out[5]==4 && sbp2_matches(&req,&res));
    req=(Sbp2Header){.request_id=2,.command=SBP2_CMD_READ_MAIN,.payload_length=12,.session_epoch=42};
    assert(sbp2_dispatch(&s,&req,read,12,&res,out,sizeof(out),backend,NULL)&&res.status==0&&res.payload_length==4&&calls==1);
    req.request_id=3;fail_read=true;
    assert(sbp2_dispatch(&s,&req,read,12,&res,out,sizeof(out),backend,NULL)&&res.status==SBP2_STATUS_READ_FAILED&&!res.payload_length&&out[0]==0);
    req.request_id=4;req.command=SBP2_CMD_WRITE_MEMORY;
    assert(sbp2_dispatch(&s,&req,read,12,&res,out,sizeof(out),backend,NULL)&&res.status==SBP2_STATUS_UNSUPPORTED_COMMAND&&calls==2);
    assert(sbp2_dispatch(&s,&req,read,12,&res,out,sizeof(out),backend,NULL)&&res.status==SBP2_STATUS_INVALID_SESSION&&s.closed);
    assert(!sbp2_dispatch(&s,&req,read,12,&res,out,sizeof(out),backend,NULL));
    fail_read=false; /* Isolate prior injected failure. */
    Sbp2Session extended;
    assert(sbp2_session_init(&extended,43,SBP2_CAP_HID_CONTROL|SBP2_CAP_RUNTIME_METRICS,1024));
    uint8_t ext_hello[]={0,6,0,0,0,4,0,0},hid[24]={0},metrics[144];
    req=(Sbp2Header){.request_id=1,.command=SBP2_CMD_HELLO,.payload_length=8};
    assert(sbp2_dispatch(&extended,&req,ext_hello,8,&res,out,sizeof(out),backend,NULL)&&extended.capabilities==(SBP2_CAP_HID_CONTROL|SBP2_CAP_RUNTIME_METRICS));
    req=(Sbp2Header){.request_id=2,.command=SBP2_CMD_HID_CONTROL,.payload_length=24,.session_epoch=43};
    assert(sbp2_dispatch(&extended,&req,hid,24,&res,out,sizeof(out),backend,NULL)&&res.status==0&&res.payload_length==4);
    req.request_id=3;hid[4]=1;
    assert(sbp2_dispatch(&extended,&req,hid,24,&res,out,sizeof(out),backend,NULL)&&res.status==SBP2_STATUS_INVALID_ARGUMENT);
    req.request_id=4;req.command=SBP2_CMD_GET_RUNTIME_METRICS;req.payload_length=0;
    assert(sbp2_dispatch(&extended,&req,NULL,0,&res,metrics,sizeof(metrics),backend,NULL)&&res.status==0&&res.payload_length==144);
    static uint8_t screenshot[512004];
    Sbp2Session screen;assert(sbp2_session_init(&screen,44,SBP2_CAP_SCREENSHOT,SBP2_MAX_PAYLOAD));
    uint8_t screen_hello[]={0,16,0,0,0,0,32,0};
    req=(Sbp2Header){.request_id=1,.command=SBP2_CMD_HELLO,.payload_length=8};
    assert(sbp2_dispatch(&screen,&req,screen_hello,8,&res,out,sizeof(out),backend,NULL)&&screen.capabilities==SBP2_CAP_SCREENSHOT);
    req=(Sbp2Header){.request_id=2,.command=SBP2_CMD_CAPTURE_SCREENSHOT,.session_epoch=44};
    assert(sbp2_dispatch(&screen,&req,NULL,0,&res,screenshot,sizeof(screenshot),backend,NULL)&&res.status==0&&res.payload_length==8);
    req.request_id=3;fail_read=true;
    assert(sbp2_dispatch(&screen,&req,NULL,0,&res,screenshot,sizeof(screenshot),backend,NULL)&&res.status==SBP2_STATUS_READ_FAILED&&!res.payload_length);
    puts("SBP/2 payload vectors, handshake, dispatch, failures and replay rejection passed");return 0;
}
