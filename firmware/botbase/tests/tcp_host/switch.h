#ifndef BOTBASE_TCP_HOST_SWITCH_H
#define BOTBASE_TCP_HOST_SWITCH_H
#include <stdint.h>
#include <stdbool.h>
#include <stddef.h>
typedef uint64_t u64;
typedef int64_t s64;
typedef uint8_t u8;
typedef uint64_t HidNpadButton;
typedef int Result;
uint64_t armGetSystemTick(void);
uint64_t armTicksToNs(uint64_t ticks);
void svcSleepThread(uint64_t ns);
#endif
