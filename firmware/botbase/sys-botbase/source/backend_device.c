#include "process_session.h"
#include "runtime.h"
#include "sbp2_session.h"
#include "performance_metrics.h"
#include <switch.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include "commands.h"
#include "wire.h"
#include "response.h"
#include "util.h"



Handle debughandle = 0;
static bool attachCore(void)
{
    detach();
    u64 pid = 0;
    Result rc = pmdmntGetApplicationProcessId(&pid);
    if (R_FAILED(rc) || !pid) return false;
    rc = svcDebugActiveProcess(&debughandle, pid);
    if (R_FAILED(rc)) { debughandle = 0; return false; }
    return debughandle != 0;
}

bool attach(void)
{
    uint64_t start=perf_now();
    bool ok=attachCore();
    perf_record(PERF_ATTACH,start,!ok);
    return ok;
}

/* Read-only context: attach to exactly the PID we observed, then verify that
 * it is still the current application. Caller owns detach. */
bool readProcessCurrent(u64 pid)
{
    u64 current=0;
    return pid && R_SUCCEEDED(pmdmntGetApplicationProcessId(&current)) && current==pid;
}
bool attachReadProcess(u64* pid)
{
    uint64_t start=perf_now();
    detach();
    bool ok=false;
    if(pid && R_SUCCEEDED(pmdmntGetApplicationProcessId(pid)) && *pid) {
        Result rc=svcDebugActiveProcess(&debughandle,*pid);
        if(R_SUCCEEDED(rc) && debughandle && readProcessCurrent(*pid)) ok=true;
        else {
            if(R_FAILED(rc)) debughandle=0;
            detach();
        }
    }
    perf_record(PERF_ATTACH,start,!ok);
    return ok;
}
void detach(void)
{
    uint64_t start=perf_now();
    Handle old = debughandle;
    debughandle = 0;
    if (old) svcCloseHandle(old);
    perf_record(PERF_DETACH,start,false);
}

u64 getMainNsoBase(u64 pid) {
    LoaderModuleInfo proc_modules[2];
    s32 numModules = 0;
    Result rc = ldrDmntGetProcessModuleInfo(pid, proc_modules, 2, &numModules);
    if (R_FAILED(rc)) {
        if (debugResultCodes)
            printf("ldrDmntGetProcessModuleInfo: %d\n", rc);
        return 0;
    }

    LoaderModuleInfo* proc_module = 0;
    if (numModules < 1 || numModules > 2) return 0;
    if (numModules == 2) {
        proc_module = &proc_modules[1];
    }
    else {
        proc_module = &proc_modules[0];
    }
    return proc_module->base_address;
}

u64 getHeapBase(Handle handle) {
    u64 heap_base = 0;
    if (!handle) return 0;
    Result rc = svcGetInfo(&heap_base, InfoType_HeapRegionAddress, handle, 0);
    if (R_FAILED(rc) && debugResultCodes)
        printf("svcGetInfo: %d\n", rc);

    return heap_base;
}

u64 getTitleId(u64 pid) {
    u64 titleId = 0;
    Result rc = pminfoGetProgramId(&titleId, pid);
    if (R_FAILED(rc) && debugResultCodes)
        printf("pminfoGetProgramId: %d\n", rc);
    return titleId;
}

u64 GetTitleVersion(u64 pid) {
    u64 titleV = 0;
    s32 out;

    Result rc = nsInitialize();
    if (R_FAILED(rc))
        fatalThrow(rc);

    NsApplicationContentMetaStatus* MetaStatus = malloc(sizeof(NsApplicationContentMetaStatus[100U]));
    if (MetaStatus == NULL) {
        // Handle allocation failure
        printf("Failed to allocate memory for MetaStatus\n");
        nsExit();
        return 0; // or another appropriate error value
    }
    rc = nsListApplicationContentMetaStatus(getTitleId(pid), 0, MetaStatus, 100, &out);
    if (R_FAILED(rc) && debugResultCodes)
        printf("nsListApplicationContentMetaStatus: %d\n", rc);
    for (int i = 0; i < out; i++) {
        if (titleV < MetaStatus[i].version) titleV = MetaStatus[i].version;
    }

    free(MetaStatus);
    nsExit();

    return (titleV / 0x10000);
}

u64 getoutsize(NsApplicationControlData* buf) {
    Result rc = nsInitialize();
    if (R_FAILED(rc))
        fatalThrow(rc);
    u64 outsize = 0;
    u64 pid = 0;
    pmdmntGetApplicationProcessId(&pid);
    rc = nsGetApplicationControlData(NsApplicationControlSource_Storage, getTitleId(pid), buf, sizeof(NsApplicationControlData), &outsize);
    if (R_FAILED(rc)) {
        printf("nsGetApplicationControlData() failed: 0x%x\n", rc);
    }
    nsExit();
    return outsize;
}

void getBuildID(MetaData* meta, u64 pid) {
    LoaderModuleInfo proc_modules[2];
    s32 numModules = 0;
    Result rc = ldrDmntGetProcessModuleInfo(pid, proc_modules, 2, &numModules);
    if (R_FAILED(rc)) {
        if (debugResultCodes)
            printf("ldrDmntGetProcessModuleInfo: %d\n", rc);
        memset(meta->buildID, 0, 0x20);
        return;
    }

    LoaderModuleInfo* proc_module = 0;
    if (numModules == 2) {
        proc_module = &proc_modules[1];
    }
    else {
        proc_module = &proc_modules[0];
    }
    memcpy(meta->buildID, proc_module->build_id, 0x20);
}

MetaData getMetaData() {
    MetaData meta;
    if (!attach()) { memset(&meta, 0, sizeof(meta)); return meta; }
    u64 pid = 0;
    Result rc = pmdmntGetApplicationProcessId(&pid);
    if (R_FAILED(rc)) {
        if (debugResultCodes)
            printf("pmdmntGetApplicationProcessId: %d\n", rc);
        detach();
        memset(&meta, 0, sizeof(meta));
        return meta;
    }

    meta.main_nso_base = getMainNsoBase(pid);
    meta.heap_base = getHeapBase(debughandle);
    meta.titleID = getTitleId(pid);
    meta.titleVersion = GetTitleVersion(pid);
    getBuildID(&meta, pid);

    detach();
    return meta;
}

bool getIsProgramOpen(u64 id)
{
    u64 pid = 0;
    Result rc = pmdmntGetProcessId(&pid, id);
    if (pid == 0 || R_FAILED(rc))
        return false;

    return true;
}


static void identity_u64(uint8_t* out,uint64_t n)
{
    for(unsigned i=0;i<8;i++)out[i]=(uint8_t)(n>>(8*i));
}
bool process_session_identity(void* context,uint8_t* out,size_t length)
{
    ProcessSession* process=context;
    if(!out || length!=SBP2_IDENTITY_SIZE||!process_session_current(process))return false;
    bool ok=true;
    u64 pid=process->pid,title=0,version=0,heap=0;
    LoaderModuleInfo modules[2];
    s32 count=0;
    if(ok)ok=R_SUCCEEDED(pminfoGetProgramId(&title,pid)) && title &&
        R_SUCCEEDED(ldrDmntGetProcessModuleInfo(pid,modules,2,&count)) && count>=1 && count<=2;
    if(ok)ok=R_SUCCEEDED(svcGetInfo(&heap,InfoType_HeapRegionAddress,process->handle,0)) && heap && modules[count-1].base_address;
    if(ok) {
        Result rc=nsInitialize();
        if(R_FAILED(rc))ok=false;
        else {
            NsApplicationContentMetaStatus* entries=malloc(sizeof(NsApplicationContentMetaStatus)*100);
            if(!entries)ok=false;
            else {
                s32 n=0;
                rc=nsListApplicationContentMetaStatus(title,0,entries,100,&n);
                ok=R_SUCCEEDED(rc) && n>0 && n<=100;
                if(ok)for(s32 i=0;i<n;i++)if(version<entries[i].version)version=entries[i].version;
                free(entries);
            }
            nsExit();
        }
    }
    if(ok)ok=process_session_current(process);
    if(ok) {
        identity_u64(out,pid);identity_u64(out+8,title);identity_u64(out+16,version/0x10000);
        identity_u64(out+24,modules[count-1].base_address);identity_u64(out+32,heap);
        memcpy(out+40,modules[count-1].build_id,32);
    }
    return ok;
}
bool sbp2_device_identity(uint8_t* out,size_t length)
{
    ProcessSession process={0};
    bool ok=process_session_begin(&process)&&process_session_identity(&process,out,length);
    process_session_end(&process);return ok;
}
