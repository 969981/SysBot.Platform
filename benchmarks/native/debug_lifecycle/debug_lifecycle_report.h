#ifndef DEBUG_LIFECYCLE_REPORT_H
#define DEBUG_LIFECYCLE_REPORT_H
#include "debug_lifecycle_bench.h"
#include <stdio.h>
/* Research report only, not a production wire format. Fixed labels, no memory addresses/payload. */
bool dl_json_report(FILE*,size_t bytes,size_t reads,size_t batch,bool success,
                    const DlReport*,const DlSamples*,const DlCounter* calibration,
                    const uint64_t* calibration_samples,uint64_t* workspace,size_t workspace_count);
#endif
