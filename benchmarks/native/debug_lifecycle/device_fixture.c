#include "device_common.h"
#include <stdatomic.h>
#include <inttypes.h>
extern bool dhl_initialized(void);
static uint8_t fixture[DHL_BYTES] __attribute__((aligned(4096)));
int main(void){
    if(!dhl_initialized())return 1;
    mkdir(DHL_DIR,0777);
    u64 pid=0;
    if(R_FAILED(svcGetProcessId(&pid,CUR_PROCESS_HANDLE)))return 1;
    uint64_t nonce=0;
    for(unsigned i=0;i<300&&!dhl_read_nonce(&nonce);i++)svcSleepThread(1000000000LL);
    if(!nonce)return 1;
    dhl_fill(fixture,nonce);
    atomic_thread_fence(memory_order_seq_cst);
    FILE*f=fopen(DHL_READY ".tmp","w");if(!f)return 1;
    int wrote=fprintf(f,"DHL1 %016" PRIx64 " %016" PRIx64 " %016" PRIx64 "\n",nonce,(uint64_t)pid,(uint64_t)(uintptr_t)fixture);
    int closed=fclose(f);
    if(wrote<0||closed||rename(DHL_READY ".tmp",DHL_READY))return 1;
    /* Keep fixture immutable while runner owns request. No network or game access. */
    for(unsigned i=0;i<900;i++){
        uint64_t current=0;
        if(!dhl_read_nonce(&current)||current!=nonce)break;
        svcSleepThread(1000000000LL);
    }
    return 0;
}
