#ifndef BOTBASE_RUNTIME_H
#define BOTBASE_RUNTIME_H
#include <switch.h>
#include <stdatomic.h>
#include "commands.h"
typedef enum { Active = 0, Exit = 1, Idle = 2, Pause = 3 } FreezeThreadState;
extern FreezeThreadState freeze_thr_state;
extern atomic_uchar clickToken, touchToken;
extern Mutex freezeMutex;
extern atomic_bool runtimeStopping;
bool runtime_start(void);
void runtime_stop(void);
void freeze_worker(void* arg);
void touch_worker(void* arg);
void key_worker(void* arg);
void click_worker(void* arg);
void runtime_sleep(u64 ns);
extern int fd_count;
extern u64 mainLoopSleepTime, freezeRate;
extern bool debugResultCodes, echoCommands;
void makeTouch(HidTouchState* state, u64 sequentialCount, u64 holdTime, bool hold);
void makeKeys(HiddbgKeyboardAutoPilotState* states, u64 sequentialCount);
void makeClickSeq(char* seq);
bool isConnectedToInternet(USBResponse* response);
void sendResult(uint16_t success, USBResponse* response);
#define VERSION_S "2.5"
#endif
