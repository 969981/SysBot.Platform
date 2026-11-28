#include "binary_mode.h"
#include <assert.h>
#include <stdio.h>
int main(void)
{
    const char* prefixes[]={"wifi2","usb2","dual2"};
    const char* suffixes[]={"","-write","-hid","-write-hid","-write-freeze","-write-hid-freeze"};
    unsigned accepted=0;
    for(unsigned i=0;i<3;i++)for(unsigned j=0;j<6;j++){
        char text[32];int n=snprintf(text,sizeof(text),"%s%s",prefixes[i],suffixes[j]);assert(n>0&&n<(int)sizeof(text));
        BinaryMode m;assert(binary_mode_parse(text,&m));
        assert(m.usb==(i!=0)&&m.dual==(i==2));
        assert(m.writes==(j==1||j>=3)&&m.hid==(j==2||j==3||j==5)&&m.freeze==(j>=4));
        assert(binary_mode_freeze_caps(m.writes,m.freeze)==(j>=4?(SBP2_CAP_FREEZE_OWNERSHIP|SBP2_CAP_FREEZE_MAP_V2):0u));
        accepted++;
    }
    const char* invalid[]={"wifi","usb","wifi-event-fast","usb-fast","wifi2-freeze","usb2-hid-freeze","dual2-freeze-write","wifi2-write-freeze-extra","wifi2-write-freeze ","wifi2-write-write","wifi2x",""};
    for(unsigned i=0;i<sizeof(invalid)/sizeof(invalid[0]);i++){
        BinaryMode m={0};assert(!binary_mode_parse(invalid[i],&m)&&!m.freeze);
    }
    assert(!binary_mode_freeze_caps(false,true)&&!binary_mode_freeze_caps(true,false));
    printf("Binary mode opt-in: %u exact modes verified; unsupported suffixes rejected; default Freeze capability off.\n",accepted);
}
