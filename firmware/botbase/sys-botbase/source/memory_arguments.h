#ifndef BOTBASE_MEMORY_ARGUMENTS_H
#define BOTBASE_MEMORY_ARGUMENTS_H
#include <switch.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include "wire.h"
/* The legacy protocol uses decimal by default, 0x for hex, and signed
 * pointer displacements. Reject partial tokens and overflow before any attach. */
static inline int memory_digit(char ch)
{
    if(ch>='0' && ch<='9') return ch-'0';
    if(ch>='a' && ch<='f') return ch-'a'+10;
    if(ch>='A' && ch<='F') return ch-'A'+10;
    return -1;
}
static inline bool memory_magnitude(const char* s,u64 limit,u64* out)
{
    unsigned base=10;
    if(s[0]=='0' && (s[1]=='x' || s[1]=='X')) { base=16; s+=2; }
    if(!*s) return false;
    u64 value=0;
    for(;*s;++s) {
        int digit=memory_digit(*s);
        if(digit<0 || (unsigned)digit>=base || (u64)digit>limit || value>(limit-(u64)digit)/base) return false;
        value=value*base+(u64)digit;
    }
    *out=value; return true;
}
static inline bool memory_unsigned(const char* s,u64* out)
{
    if(!s || !out) return false;
    if(*s=='+') ++s;
    return memory_magnitude(s,UINT64_MAX,out);
}
static inline bool memory_signed(const char* s,s64* out)
{
    if(!s || !out) return false;
    bool negative=*s=='-';
    if(negative || *s=='+') ++s;
    u64 value=0, limit=(u64)INT64_MAX+(negative?1u:0u);
    if(!memory_magnitude(s,limit,&value)) return false;
    *out=negative?(value==limit?INT64_MIN:-(s64)value):(s64)value;
    return true;
}
/* Preserve historical unprefixed decimal pairs and odd leading nibble.
 * Reject malformed characters instead of silently interpreting a prefix. */
static inline u8* memory_payload(const char* s,u64* size)
{
    if(!size) return NULL;
    *size=0;
    if(!s) return NULL;
    unsigned base=10;
    if(s[0]=='0' && (s[1]=='x' || s[1]=='X')) { base=16; s+=2; }
    size_t n=strlen(s);
    if(!n) return NULL;
    for(size_t i=0;i<n;++i) {
        int digit=memory_digit(s[i]);
        if(digit<0 || (unsigned)digit>=base) return NULL;
    }
    size_t bytes=n/2+n%2;
    if(bytes>BOTBASE_RESPONSE_CAP) return NULL;
    u8* data=malloc(bytes);
    if(!data) return NULL;
    size_t i=0,j=0;
    if(n%2) data[j++]=(u8)memory_digit(s[i++]);
    while(i<n) {
        data[j++]=(u8)(memory_digit(s[i])*base+memory_digit(s[i+1]));
        i+=2;
    }
    *size=bytes; return data;
}
#endif
