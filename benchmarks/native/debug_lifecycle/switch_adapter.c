#include "debug_lifecycle_bench.h"
#include <switch.h>
static uint64_t tick(void* c){(void)c;return armGetSystemTick();}
static bool pid(void* c,uint64_t* p){(void)c;u64 v=0;Result rc=pmdmntGetApplicationProcessId(&v);*p=v;return R_SUCCEEDED(rc);}
static bool attach(void* c,uint64_t p,uint32_t* h){(void)c;Handle v=0;Result rc=svcDebugActiveProcess(&v,p);*h=R_SUCCEEDED(rc)?v:0;return R_SUCCEEDED(rc);}
static bool read_mem(void* c,uint32_t h,uint64_t a,void* b,size_t n){(void)c;return R_SUCCEEDED(svcReadDebugProcessMemory(b,h,a,n));}
static bool close_handle(void* c,uint32_t h){(void)c;return R_SUCCEEDED(svcCloseHandle(h));}
DlOps dl_switch_ops(void){return (DlOps){NULL,tick,pid,attach,read_mem,close_handle};}
