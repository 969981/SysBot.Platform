#include "response.h"
extern bool usb;
extern void botbase_usb_reply_bytes(const void* data, size_t size);
#include <inttypes.h>
#include <stdio.h>
#include <string.h>

static bool emitted;
void response_begin(void) { emitted = false; }
bool response_emitted(void) { return emitted; }
static void binary(const void* data, size_t size)
{
    botbase_usb_reply_bytes(data, size);
}
void response_empty(void) { emitted = true; if (usb) binary(NULL, 0); else printf("\n"); }
void response_bytes(const void* data, size_t size, bool lower_hex)
{ emitted = true;
    if (usb) { binary(data, size); return; }
    const uint8_t* bytes = data;
    for (size_t i = 0; i < size; ++i) printf(lower_hex ? "%02x" : "%02X", bytes[i]);
    printf("\n");
}
void response_hex64(uint64_t value) { emitted = true; if (usb) binary(&value, 8); else printf("%016" PRIX64 "\n", value); }
void response_i32(int32_t value) { emitted = true; if (usb) binary(&value, 4); else printf("%" PRId32 "\n", value); }
void response_u32(uint32_t value) { emitted = true; if (usb) binary(&value, 4); else printf("%" PRIu32 "\n", value); }
void response_bool(bool value) { emitted = true; uint8_t b = value ? 1 : 0; if (usb) binary(&b, 1); else printf("%u\n", (unsigned)b); }
void response_freeze_count(uint32_t count) { emitted = true; if (usb) binary(&count, 4); else printf("%02" PRIX32 "\n", count); }
void response_text_fixed(const char* data, size_t size) { emitted = true; if (usb) binary(data, size); else printf("%.*s\n", (int)size, data); }
void response_text(const char* text) { emitted = true; response_text_fixed(text, strlen(text) + 1); }
void response_clock_status(uint16_t value) { emitted = true; if (usb) binary(&value, 2); else printf("%u\n", (unsigned)value); }
void response_clock_time(int64_t value) { emitted = true; if (usb) binary(&value, 8); else printf("%" PRId64 "\n", value); }
