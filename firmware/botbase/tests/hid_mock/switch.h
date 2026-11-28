#ifndef MOCK_SWITCH_H
#define MOCK_SWITCH_H
#include <stdbool.h>
#include <stdint.h>
#include <stddef.h>
typedef int Result;
typedef int HidDeviceType;
typedef struct {uint64_t id;} HiddbgHdlsHandle;
typedef struct {uint64_t id;} HiddbgHdlsSessionId;
typedef struct {int deviceType,npadInterfaceType;uint32_t singleColorBody,singleColorButtons,colorLeftGrip,colorRightGrip;} HiddbgHdlsDeviceInfo;
typedef struct {int battery_level;} HiddbgHdlsState;
#define HidNpadInterfaceType_Bluetooth 1
#define HidDeviceType_FullKey3 2
#define RGBA8_MAXALPHA(r,g,b) ((uint32_t)(r)|((uint32_t)(g)<<8)|((uint32_t)(b)<<16)|0xff000000u)
#define R_FAILED(x) ((x)!=0)
#define R_SUCCEEDED(x) ((x)==0)
Result hiddbgInitialize(void);
void hiddbgExit(void);
Result hiddbgAttachHdlsWorkBuffer(HiddbgHdlsSessionId*,void*,size_t);
Result hiddbgAttachHdlsVirtualDevice(HiddbgHdlsHandle*,HiddbgHdlsDeviceInfo*);
Result hiddbgSetHdlsState(HiddbgHdlsHandle,HiddbgHdlsState*);
Result hiddbgDetachHdlsVirtualDevice(HiddbgHdlsHandle);
Result hiddbgReleaseHdlsWorkBuffer(HiddbgHdlsSessionId);
#endif
