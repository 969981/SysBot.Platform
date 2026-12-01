#ifndef BOTBASE_TRANSPORT_H
#define BOTBASE_TRANSPORT_H
#include "wire.h"
#include "response.h"
void usbMainLoop(void);
extern bool legacyUsbFast;
void wifiMainLoop(void);
extern bool legacyEventDriven,legacyTcpNoDelay,legacyTcpCoalesce;
void sbp2MainLoop(bool usb_mode,bool dual_mode,bool writes,bool hid,bool freeze);
void botbase_dispatch_line(char* line);
void botbase_send_text(const char* text);
#endif
