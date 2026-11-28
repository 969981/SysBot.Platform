#ifndef SBP2_FRAME_H
#define SBP2_FRAME_H
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include "sbp2_registry.h"
#define SBP2_HEADER_SIZE 32u
#define SBP2_MAX_PAYLOAD (2u*1024u*1024u)
#define SBP2_RESPONSE 1u
typedef struct {
    uint16_t flags;
    uint32_t request_id;
    uint16_t command;
    uint16_t status;
    uint32_t payload_length;
    uint32_t session_epoch;
} Sbp2Header;
bool sbp2_encode(const Sbp2Header* header, uint8_t* output, size_t size);
bool sbp2_decode(const uint8_t* input, size_t size, Sbp2Header* header);
bool sbp2_matches(const Sbp2Header* request, const Sbp2Header* response);
bool sbp2_known_command(uint16_t command);
#endif
