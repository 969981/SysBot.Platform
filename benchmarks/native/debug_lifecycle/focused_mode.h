#pragma once
#include <stdbool.h>
#include <stddef.h>
#include <stdio.h>
#include <string.h>
/* Empty arm file selects legacy full matrix. Otherwise exact local allowlist. */
static inline bool dhl_mode(const char* text,size_t length,size_t* size,size_t* batch){
    *size=0;*batch=0;
    if(!length)return true;
    if(length>0&&text[length-1]=='\n')length--;
    if(length>0&&text[length-1]=='\r')length--;
    const size_t sizes[]={8,344,448,4096,16384,65536},batches[]={1,4,16,64};
    char expected[48];
    for(size_t i=0;i<6;i++)for(size_t j=0;j<4;j++){
        int n=snprintf(expected,sizeof expected,"DHL-F1 %zu %zu",sizes[i],batches[j]);
        if(n>0&&(size_t)n==length&&!memcmp(text,expected,length)){
            *size=sizes[i];*batch=batches[j];return true;
        }
    }
    return false;
}
#define DHL_FOCUSED_READS 64u
