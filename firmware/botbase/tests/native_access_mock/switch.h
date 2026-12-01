#ifndef HOST_SWITCH_H
#define HOST_SWITCH_H
#include <stdint.h>
#include <stddef.h>
#include <stdbool.h>
typedef uint64_t u64; typedef int64_t s64; typedef uint32_t u32; typedef int32_t s32; typedef uint8_t u8;
typedef uint32_t Handle; typedef int Result; typedef int Mutex;
typedef int HidDeviceType; typedef int HiddbgHdlsHandle; typedef int HiddbgHdlsDeviceInfo;
typedef int HiddbgHdlsState; typedef int HiddbgKeyboardAutoPilotState; typedef int HidTouchState;
typedef int HidNpadButton; typedef int NsApplicationControlData;
typedef struct { u64 base_address; } LoaderModuleInfo;
#define R_SUCCEEDED(x) ((x)==0)
#define R_FAILED(x) ((x)!=0)
Result pmdmntGetApplicationProcessId(u64*);
Result svcDebugActiveProcess(Handle*,u64);
Result ldrDmntGetProcessModuleInfo(u64,LoaderModuleInfo*,size_t,s32*);
Result svcReadDebugProcessMemory(void*,Handle,u64,u64);
Result svcWriteDebugProcessMemory(Handle,const void*,u64,u64);
Result svcCloseHandle(Handle);
#define InfoType_HeapRegionSize 5u
Result svcGetInfo(u64*,u32,Handle,u64);
uint64_t armGetSystemTick(void);
uint64_t armTicksToNs(uint64_t);
void mutexLock(Mutex*);
void mutexUnlock(Mutex*);
#endif
