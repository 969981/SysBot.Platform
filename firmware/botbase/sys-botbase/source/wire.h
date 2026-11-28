#ifndef BOTBASE_WIRE_H
#define BOTBASE_WIRE_H
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

/* Legacy TCP limit; USB declares payload + CRLF but sends only payload. */
#define BOTBASE_LINE_CAP (344u * 32u * 2u)
#define BOTBASE_RESPONSE_CAP (2u * 1024u * 1024u)
bool botbase_usb_request_size(const uint8_t header[4], size_t* payload);
bool botbase_response_header(uint64_t length, uint8_t header[4]);
bool botbase_valid_payload(const char* payload, size_t length);
bool botbase_expects_reply(const char* line);
bool botbase_add_offset(uint64_t base, int64_t offset, uint64_t* result);
#endif
