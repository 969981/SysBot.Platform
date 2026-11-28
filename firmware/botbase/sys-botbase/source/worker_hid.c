#include "workers.h"
#include <stdlib.h>
#include <string.h>

void makeTouch(HidTouchState* states,u64 count,u64 holdTime,bool hold)
{
    mutexLock(&touchMutex);
    free(currentTouchEvent.states);
    currentTouchEvent=(TouchData){.states=states,.sequentialCount=count,.holdTime=holdTime,.hold=hold,.state=1};
    atomic_store(&touchToken,0);
    mutexUnlock(&touchMutex);
}
void makeKeys(HiddbgKeyboardAutoPilotState* states,u64 count)
{
    mutexLock(&keyMutex);
    free(currentKeyEvent.states);
    currentKeyEvent=(KeyData){.states=states,.sequentialCount=count,.state=1};
    mutexUnlock(&keyMutex);
}
void makeClickSeq(char* seq)
{
    mutexLock(&clickMutex);
    free(currentClick); currentClick=seq;
    atomic_store(&clickToken,0);
    mutexUnlock(&clickMutex);
}
void touch_worker(void* arg)
{
    (void)arg;
    while(!atomic_load(&runtimeStopping)) {
        mutexLock(&touchMutex);
        if(currentTouchEvent.states) {
            touch(currentTouchEvent.states,currentTouchEvent.sequentialCount,currentTouchEvent.holdTime,currentTouchEvent.hold,&touchToken);
            free(currentTouchEvent.states); memset(&currentTouchEvent,0,sizeof(currentTouchEvent));
        }
        mutexUnlock(&touchMutex);
        runtime_sleep(1000000);
    }
}
void key_worker(void* arg)
{
    (void)arg;
    while(!atomic_load(&runtimeStopping)) {
        mutexLock(&keyMutex);
        if(currentKeyEvent.states) {
            key(currentKeyEvent.states,currentKeyEvent.sequentialCount);
            free(currentKeyEvent.states); memset(&currentKeyEvent,0,sizeof(currentKeyEvent));
        }
        mutexUnlock(&keyMutex);
        runtime_sleep(1000000);
    }
}
void click_worker(void* arg)
{
    (void)arg;
    while(!atomic_load(&runtimeStopping)) {
        mutexLock(&clickMutex);
        if(currentClick) { clickSequence(currentClick,&clickToken); free(currentClick); currentClick=NULL; }
        mutexUnlock(&clickMutex);
        runtime_sleep(1000000);
    }
}
