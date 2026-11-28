#include "../sys-botbase/source/freeze_worker_metrics.h"
#include "../sys-botbase/source/freeze_ownership.h"
#include <assert.h>
#include <stdio.h>
int main(void){
    FreezeWorkerMetrics m={0};uint8_t wire[144];
    fwm_payload(&m,344064,524288,84,128);
    fwm_record(&m,1000,344064,84,84,true,0,2);
    fwm_payload(&m,524288,0,128,0);
    fwm_record(&m,2000,4096,2,0,false,123,0);
    assert(m.cycles==2&&m.failed==1&&m.bytes==348160&&m.verified_generation==0&&m.last_error==123);
    assert(m.peak_payload==868352&&m.max_ns==2000&&m.total_ns==3000);
    assert(fwm_encode(&m,wire,sizeof(wire))&&fo_get64(wire+80)==868352&&fo_get64(wire+104)==123);
    puts("freeze worker metrics: success, partial failure, generation invalidation and peak passed");
}
