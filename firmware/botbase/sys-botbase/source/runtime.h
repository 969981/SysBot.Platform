#ifndef BOTBASE_RUNTIME_H
#define BOTBASE_RUNTIME_H
#include <switch.h>
#include <stdatomic.h>
#include "commands.h"
#include "freeze_ownership.h"
#include "freeze_map_protocol.h"
typedef enum { Active = 0, Exit = 1, Idle = 2, Pause = 3 } FreezeThreadState;
extern FreezeThreadState freeze_thr_state;
extern atomic_uchar clickToken, touchToken;
extern Mutex freezeMutex;
extern atomic_bool runtimeStopping;
/* Internal candidate hooks; locked calls require freezeMutex. */
void runtime_freeze_reset(void);
bool runtime_freeze_v2_live_locked(void);
uint64_t runtime_freeze_generation_locked(void);
bool runtime_freeze_needs_verify_locked(void);
void runtime_freeze_worker_record_locked(uint64_t ns,uint64_t bytes,uint64_t writes,uint64_t reads,bool ok,uint64_t error,uint64_t verified);
bool runtime_freeze_metrics_locked(uint8_t* out,size_t size);
bool runtime_freeze_dispatch_locked(uint16_t command,const uint8_t* payload,size_t length,uint8_t* out,size_t capacity);
bool runtime_freeze_bind_locked(u64 expected_pid,u64 expected_title,FreezeNonce* boot,uint64_t* incarnation);
bool runtime_freeze_worker_pid_locked(u64 pid);
bool runtime_freeze_map_locked(const FreezeMapRequest* request,FreezeMapAck* ack);
bool runtime_freeze_enable_locked(FreezeNonce boot,uint64_t incarnation,u64 pid,u64 title);
void runtime_freeze_sync_locked(void);
bool runtime_freeze_fenced_locked(void);
bool runtime_freeze_legacy_begin_locked(void);
bool runtime_freeze_execute_locked(const FreezeRequest* request,FreezeAck* ack);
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
