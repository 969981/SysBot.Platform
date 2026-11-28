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
    uint64_t last=0;
    /* A stale request from a prior boot must not make this process exit before
       the freshly armed runner publishes its nonce. */
    for(unsigned i=0;i<900;i++){
        uint64_t nonce=0;
        if(dhl_read_nonce(&nonce)&&nonce!=last){
            dhl_fill(fixture,nonce);
            atomic_thread_fence(memory_order_seq_cst);
            FILE*f=fopen(DHL_READY ".tmp","w");if(!f)return 1;
            int wrote=fprintf(f,"DHL1 %016" PRIx64 " %016" PRIx64 " %016" PRIx64 "\n",nonce,(uint64_t)pid,(uint64_t)(uintptr_t)fixture);
            int closed=fclose(f);
            if(wrote<0||closed||rename(DHL_READY ".tmp",DHL_READY))return 1;
            last=nonce;
        }
        svcSleepThread(1000000000LL);
    }
    return 0;
}
