#ifndef BOTBASE_RUNTIME_H
#define BOTBASE_RUNTIME_H
#include <switch.h>
#include "commands.h"
typedef enum { Active = 0, Exit = 1, Idle = 2, Pause = 3 } FreezeThreadState;
extern FreezeThreadState freeze_thr_state;
extern u8 clickToken, touchToken;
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
