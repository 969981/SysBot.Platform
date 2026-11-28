#ifndef BOTBASE_LEGACY_USB_IO_H
#define BOTBASE_LEGACY_USB_IO_H
#include "wire.h"

typedef size_t (*LegacyUsbRead)(void*,void*,size_t);
typedef size_t (*LegacyUsbWrite)(void*,const void*,size_t);
typedef enum { LEGACY_USB_IDLE, LEGACY_USB_READY, LEGACY_USB_FAULT } LegacyUsbResult;
typedef struct {
    LegacyUsbRead read;
    LegacyUsbWrite write;
    void* context;
    bool faulted;
    uint64_t read_calls,write_calls,frames,empty_polls;
} LegacyUsbIo;

/* Preserve Koi's separate header/payload transfers. A partial operation is
 * terminal for this untagged stream, never retried across a device reset. */
LegacyUsbResult legacy_usb_receive(LegacyUsbIo*,char line[BOTBASE_LINE_CAP],size_t* payload);
bool legacy_usb_send(LegacyUsbIo*,const void*,uint64_t size);
uint64_t legacy_usb_delay_ns(bool fast,LegacyUsbResult,uint64_t configured_ms);
#endif
