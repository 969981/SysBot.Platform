#include <assert.h>
#include <stdlib.h>
#include <stdio.h>
#include "switch.h"
enum { INIT=1,ALLOC,BUFFER,DEVICE,SUBMIT,DETACH,RELEASE };
static int fail,init_count,exit_count,alloc_count,free_count,buffer_count,device_count,detach_count,release_count,submit_count;
static unsigned char work[4096];
static void reset(int f){fail=f;init_count=exit_count=alloc_count=free_count=buffer_count=device_count=detach_count=release_count=submit_count=0;}
static void* fake_alloc(size_t align,size_t size){assert(align==4096 && size==4096);alloc_count++;return fail==ALLOC?NULL:work;}
static void fake_free(void* p){if(p){assert(p==work);free_count++;}}
#define aligned_alloc fake_alloc
#define free fake_free
#include "hid_native.h"
#undef aligned_alloc
#undef free
Result hiddbgInitialize(void){init_count++;return fail==INIT;}
void hiddbgExit(void){exit_count++;}
Result hiddbgAttachHdlsWorkBuffer(HiddbgHdlsSessionId* s,void* p,size_t n){assert(p==work && n==4096);buffer_count++;s->id=1;return fail==BUFFER;}
Result hiddbgAttachHdlsVirtualDevice(HiddbgHdlsHandle* h,HiddbgHdlsDeviceInfo* d){assert(d->deviceType==HidDeviceType_FullKey3);device_count++;h->id=2;return fail==DEVICE;}
Result hiddbgSetHdlsState(HiddbgHdlsHandle h,HiddbgHdlsState* s){assert(h.id==2 && s->battery_level==4);submit_count++;return fail==SUBMIT;}
Result hiddbgDetachHdlsVirtualDevice(HiddbgHdlsHandle h){assert(h.id==2);detach_count++;return fail==DETACH;}
Result hiddbgReleaseHdlsWorkBuffer(HiddbgHdlsSessionId s){assert(s.id==1);release_count++;return fail==RELEASE;}
int main(void)
{
    for(int f=INIT;f<=DEVICE;f++){
        reset(f);HidNativeLease l={0};
        assert(!hid_native_open(&l,HidDeviceType_FullKey3,true,4096));
        assert(!l.initialized && !l.attached && !l.buffer_attached && !l.work && !l.faulted);
        assert(init_count==1 && exit_count==(f!=INIT));
        assert(free_count==(f>=BUFFER) && release_count==(f==DEVICE) && !detach_count);
        fail=0;assert(hid_native_open(&l,HidDeviceType_FullKey3,true,4096));
        assert(hid_native_close(&l,false));
    }
    for(int f=SUBMIT;f<=RELEASE;f++){
        reset(0);HidNativeLease l={0};
        assert(hid_native_open(&l,HidDeviceType_FullKey3,false,4096));
        assert(hid_native_open(&l,HidDeviceType_FullKey3,false,4096) && init_count==1);
        fail=f;assert(!hid_native_close(&l,true) && l.faulted);
        assert(detach_count==1 && release_count==1 && exit_count==1 && submit_count==1);
        assert(free_count==(f!=RELEASE));
        assert(!hid_native_close(&l,true) && l.faulted);
        assert(!hid_native_open(&l,HidDeviceType_FullKey3,false,4096) && init_count==1);
    }
    reset(0);HidNativeLease l={0};
    assert(hid_native_open(&l,HidDeviceType_FullKey3,false,4096));
    assert(hid_native_close(&l,true) && free_count==1 && !l.faulted);
    assert(hid_native_close(&l,true) && free_count==1);
    puts("HDLS mocked stage failure and cleanup tests passed");
    return 0;
}
