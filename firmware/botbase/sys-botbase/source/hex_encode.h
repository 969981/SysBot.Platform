#ifndef BOTBASE_HEX_ENCODE_H
#define BOTBASE_HEX_ENCODE_H
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#if defined(__aarch64__) && defined(__ARM_NEON)
#include <arm_neon.h>
#endif
static inline void botbase_hex_encode(const uint8_t* input,char* output,size_t count,bool lower)
{
    const char* alphabet=lower?"0123456789abcdef":"0123456789ABCDEF";
    size_t i=0;
#if defined(__aarch64__) && defined(__ARM_NEON)
    const uint8x16_t table=vld1q_u8((const uint8_t*)alphabet);
    const uint8x16_t mask=vdupq_n_u8(15);
    for(;count-i>=16;i+=16) {
        uint8x16_t bytes=vld1q_u8(input+i);
        uint8x16_t high=vqtbl1q_u8(table,vshrq_n_u8(bytes,4));
        uint8x16_t low=vqtbl1q_u8(table,vandq_u8(bytes,mask));
        vst1q_u8((uint8_t*)output+2*i,vzip1q_u8(high,low));
        vst1q_u8((uint8_t*)output+2*i+16,vzip2q_u8(high,low));
    }
#endif
    for(;i<count;++i) {
        output[2*i]=alphabet[input[i]>>4];
        output[2*i+1]=alphabet[input[i]&15];
    }
}
#endif
