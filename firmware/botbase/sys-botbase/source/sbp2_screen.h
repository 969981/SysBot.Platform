#ifndef SBP2_SCREEN_H
#define SBP2_SCREEN_H
#include "sbp2_session.h"
#define SBP2_JPEG_CAP 0x7d000u
#define SBP2_SCREEN_CAP (4u+SBP2_JPEG_CAP)
static inline bool sbp2_jpeg_valid(const uint8_t* p,size_t n)
{
    return p&&n>=4&&n<=SBP2_JPEG_CAP&&p[0]==255&&p[1]==216&&p[n-2]==255&&p[n-1]==217;
}
#endif
