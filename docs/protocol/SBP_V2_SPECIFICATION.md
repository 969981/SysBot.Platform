# SBP/2 framing contract — V2.6 Phase 3A

This is the initial implemented framing contract, not a deployed device protocol. Neither TCP nor USB advertises SBP/2 yet. Legacy commands, framing and configuration remain unchanged.

## Header (32 bytes, little endian)
| Offset | Width | Field |
|---:|---:|---|
| 0 | 4 | ASCII SBP2 |
| 4 | 2 | Version = 2 |
| 6 | 2 | Flags: 0=request, 1=response; all other values reserved |
| 8 | 4 | Request ID: nonzero |
| 12 | 2 | Command ID: nonzero |
| 14 | 2 | Status: zero in requests; generated status registry in responses |
| 16 | 4 | Payload length: 0..2097152 |
| 20 | 4 | Session epoch |
| 24 | 8 | Reserved: all zero |

Encode/decode exactly 32 bytes, no native struct layout assumptions. Payload follows immediately; a transport must perform bounded exact reads before interpreting it. Framing errors require connection fault isolation, not resynchronization scanning. Unknown nonzero commands are structurally valid and must receive UnsupportedCommand only if the transport/session is valid. Error responses have zero payload. Status numbers 0..13 are assigned; unknown statuses rejected.

## Session/correlation
Hello request epoch zero; successful Hello response nonzero; failed Hello response epoch zero. Other requests and responses require nonzero epoch. Responses echo command and request ID; non-Hello responses echo request epoch even for InvalidSession. No request-ID reuse within a live session; reconnect before wrap. One request in flight in first transport implementation. Epoch is a correlation generation, not authorization or encryption; server must bind it to the specific connection and reject stale sessions. No blind protocol probing against old firmware. A failed/missing write response never implies no mutation; do not auto-replay.

## Shared registry
protocol/sbp2-registry.json generates C sbp2_registry.h and C# Sbp2Registry.cs. Assigned IDs reserve the future commands; registry presence is not runtime support. Capability bits advertise only features actually implemented in the transport/server. Hello payload proposal (not implemented): client supported capability mask uint32 + max payload uint32; response selected capabilities uint32 + max payload uint32 + reserved uint64 zero. Intersection and size validation, state machine, and concrete operation payloads remain Phase 3B tasks. Neither existing getCapabilities nor profile enum changes in 3A.

## Golden vectors
protocol/sbp2-header-vectors.tsv: 26 shared cases, valid and malformed, both codecs decode and byte-exact round-trip accepted headers, with additional request/response matching assertions. Test negative cases for length, magic, version, reserved, flags, request ID, status, session and max payload. Run generator --check and baseline CI. No real device verification, no transport switching, no write ACK implementation.
