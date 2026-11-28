#ifndef BOTBASE_HEX_ENCODE_H
#define BOTBASE_HEX_ENCODE_H
#include <stdint.h>
#include <stddef.h>
#include <stdbool.h>
#if defined(__aarch64__) && !defined(BOTBASE_FORCE_SCALAR_HEX)
#include <arm_neon.h>
static inline uint8x16_t hex_ascii(uint8x16_t nibble,bool lower)
{
    uint8x16_t digits=vaddq_u8(nibble,vdupq_n_u8('0'));
    return vaddq_u8(digits,vandq_u8(vcgtq_u8(nibble,vdupq_n_u8(9)),vdupq_n_u8(lower?39:7)));
}
#endif
static inline void botbase_hex_encode(const uint8_t* input,char* output,size_t n,bool lower)
{
    size_t i=0;
#if defined(__aarch64__) && !defined(BOTBASE_FORCE_SCALAR_HEX)
    for(;n-i>=16;i+=16){
        uint8x16_t x=vld1q_u8(input+i);
        uint8x16x2_t pair;
        pair.val[0]=hex_ascii(vshrq_n_u8(x,4),lower);
        pair.val[1]=hex_ascii(vandq_u8(x,vdupq_n_u8(15)),lower);
        vst2q_u8((uint8_t*)output+2*i,pair);
    }
#endif
    const char* alphabet=lower?"0123456789abcdef":"0123456789ABCDEF";
    for(;i<n;i++){output[2*i]=alphabet[input[i]>>4];output[2*i+1]=alphabet[input[i]&15];}
}
#endif
