#ifndef BOTBASE_BINARY_MODE_H
#define BOTBASE_BINARY_MODE_H
#include <stdbool.h>
#include <stdint.h>
#include <string.h>
#include "sbp2_registry.h"
/* Exact config tokens only. Existing legacy fallback remains in main.c. */
typedef struct {bool usb,dual,writes,hid,freeze;} BinaryMode;
static inline bool binary_mode_parse(const char* text,BinaryMode* out)
{
    if(!text||!out)return false;
    BinaryMode m={0};const char* suffix;
    if(!strncmp(text,"wifi2",5))suffix=text+5;
    else if(!strncmp(text,"usb2",4)){suffix=text+4;m.usb=true;}
    else if(!strncmp(text,"dual2",5)){suffix=text+5;m.usb=true;m.dual=true;}
    else return false;
    if(!*suffix){}
    else if(!strcmp(suffix,"-write"))m.writes=true;
    else if(!strcmp(suffix,"-hid"))m.hid=true;
    else if(!strcmp(suffix,"-write-hid"))m.writes=m.hid=true;
    else if(!strcmp(suffix,"-write-freeze"))m.writes=m.freeze=true;
    else if(!strcmp(suffix,"-write-hid-freeze"))m.writes=m.hid=m.freeze=true;
    else return false;
    *out=m;return true;
}
static inline uint32_t binary_mode_freeze_caps(bool writes,bool freeze)
{
    return writes&&freeze?SBP2_CAP_FREEZE_OWNERSHIP|SBP2_CAP_FREEZE_MAP_V2:0u;
}
#endif
