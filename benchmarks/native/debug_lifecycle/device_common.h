#pragma once
#include <switch.h>
#include <stdint.h>
#include <stdbool.h>
#include <stdio.h>
#include <string.h>
#include <sys/stat.h>
#include <unistd.h>
#define DHL_DIR "sdmc:/switch/dhl-research"
#define DHL_REQUEST DHL_DIR "/request.txt"
#define DHL_READY DHL_DIR "/ready.txt"
#define DHL_REPORT DHL_DIR "/report.jsonl"
#define DHL_FIXTURE_ID UINT64_C(0x430000000000D110)
#define DHL_BYTES 65536u
static inline void dhl_fill(uint8_t* dst,uint64_t nonce){
    uint64_t x=nonce|1;
    for(size_t i=0;i<DHL_BYTES;i++){x^=x<<13;x^=x>>7;x^=x<<17;dst[i]=(uint8_t)x;}
}
static inline bool dhl_current(uint64_t expected){
    u64 pid=0;return R_SUCCEEDED(pmdmntGetProcessId(&pid,DHL_FIXTURE_ID))&&pid==expected;
}
static inline bool dhl_read_nonce(uint64_t* nonce){
    FILE*f=fopen(DHL_REQUEST,"r");if(!f)return false;
    unsigned long long n=0;char extra;int count=fscanf(f,"%llx %c",&n,&extra);fclose(f);
    if(count!=1||!n)return false;
    *nonce=(uint64_t)n;return true;
}
