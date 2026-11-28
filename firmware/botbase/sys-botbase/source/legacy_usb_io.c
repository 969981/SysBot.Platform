#include "legacy_usb_io.h"
#include <string.h>

static size_t receive(LegacyUsbIo* io,void* p,size_t n)
{
    io->read_calls++;
    return io->read(io->context,p,n);
}
static bool send(LegacyUsbIo* io,const void* p,size_t n)
{
    io->write_calls++;
    if(io->write(io->context,p,n)==n)return true;
    io->faulted=true;return false;
}
static LegacyUsbResult fail(LegacyUsbIo* io)
{
    io->faulted=true;return LEGACY_USB_FAULT;
}
LegacyUsbResult legacy_usb_receive(LegacyUsbIo* io,char line[BOTBASE_LINE_CAP],size_t* payload)
{
    if(!io)return LEGACY_USB_FAULT;
    if(io->faulted || !io->read || !line || !payload)return fail(io);
    *payload=0;
    uint8_t header[4];
    size_t got=receive(io,header,sizeof(header));
    if(!got){io->empty_polls++;return LEGACY_USB_IDLE;}
    size_t n=0;
    if(got!=sizeof(header) || !botbase_usb_request_size(header,&n))return fail(io);
    got=receive(io,line,n);
    if(got!=n || !botbase_valid_payload(line,n))return fail(io);
    line[n]='\r';line[n+1]='\n';line[n+2]=0;
    *payload=n;io->frames++;
    return LEGACY_USB_READY;
}
bool legacy_usb_send(LegacyUsbIo* io,const void* data,uint64_t size)
{
    if(!io || io->faulted)return false;
    if(!io->write){io->faulted=true;return false;}
    uint8_t header[4];
    if(!botbase_response_header(size,header) || (size && !data)){
        memset(header,0,sizeof(header));size=0;
    }
    return send(io,header,sizeof(header)) && (!size || send(io,data,(size_t)size));
}
uint64_t legacy_usb_delay_ns(bool fast,LegacyUsbResult result,uint64_t ms)
{
    if(result==LEGACY_USB_FAULT)return UINT64_C(1000000000);
    /* Idle zero-read backoff avoids a busy loop when USB is disconnected.
     * Configured nonzero pacing remains authoritative in either profile. */
    if(fast && result==LEGACY_USB_IDLE && !ms)return UINT64_C(1000000);
    const uint64_t cap=(uint64_t)INT64_MAX;
    return ms>cap/1000000u?cap:ms*1000000u;
}
