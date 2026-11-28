#ifndef BOTBASE_FREEZE2_PROFILE_H
#define BOTBASE_FREEZE2_PROFILE_H
#include <stdbool.h>
#include <stdint.h>
#include <string.h>
#define F2_RESPONSE_LIMIT (256u*1024u)
#define F2_SCREEN_RESPONSE_LIMIT (512u*1024u)
#define F2_REARM_LIMIT 3u
typedef struct { bool enabled,hid,screen,rearm; } Freeze2Profile;
/* Exact opt-in suffixes. USB rearm is forbidden on TCP and dual transport. */
static inline Freeze2Profile f2_profile(const char* suffix,bool usb,bool dual){
    Freeze2Profile p={0};
    if(!suffix||dual)return p;
    const char* rest=NULL;
    if(!strncmp(suffix,"-write-hid-freeze2",18)){p.hid=true;rest=suffix+18;}
    else if(!strncmp(suffix,"-write-freeze2",14))rest=suffix+14;
    else return (Freeze2Profile){0};
    if(!strcmp(rest,"")){}
    else if(!strcmp(rest,"-screen"))p.screen=true;
    else if(usb&&!strcmp(rest,"-rearm"))p.rearm=true;
    else if(usb&&!strcmp(rest,"-screen-rearm"))p.screen=p.rearm=true;
    else return (Freeze2Profile){0};
    p.enabled=true;return p;
}
static inline bool f2_rearm_next(unsigned* attempts,bool enabled,bool stopping){
    if(!attempts||!enabled||stopping||*attempts>=F2_REARM_LIMIT)return false;
    ++*attempts;return true;
}
#endif
