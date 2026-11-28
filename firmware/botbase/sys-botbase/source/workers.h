#ifndef BOTBASE_WORKERS_H
#define BOTBASE_WORKERS_H
#include "runtime.h"
extern Mutex touchMutex,keyMutex,clickMutex;
extern TouchData currentTouchEvent;
extern KeyData currentKeyEvent;
extern char* currentClick;
#endif
