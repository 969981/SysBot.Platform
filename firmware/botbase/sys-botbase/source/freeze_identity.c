#include <switch.h>
#include <switch/services/csrng.h>
#include "freeze_identity.h"
bool freeze_identity_generate(FreezeNonce* boot,uint64_t* incarnation){
    if(!boot||!incarnation)return false;
    *boot=(FreezeNonce){0,0};*incarnation=0;
    uint8_t b[24]={0};
    Result rc=csrngInitialize();if(R_FAILED(rc))return false;
    rc=csrngGetRandomBytes(b,sizeof(b));csrngExit();
    if(R_FAILED(rc))return false;
    FreezeNonce n={fo_get64(b),fo_get64(b+8)};uint64_t p=fo_get64(b+16);
    if(!fo_nonzero(n)||!p)return false;
    *boot=n;*incarnation=p;return true;
}
