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

## Phase 3B — session and read payload contract
All integers LE. Hello request: uint32 capability mask + uint32 maximum payload (16..2 MiB). Reply and GetCapabilities reply: selected mask, selected limit, 8 reserved zero bytes; GetCapabilities request empty. Selection intersects client mask and implemented backend capabilities; prefix reuse requires ReadPointer. The portable server accepts only read capability bits; with no backend advertises zero. The transport must assign a fresh nonzero epoch per connection, never reuse within a server boot, close before exhaustion. Strictly increasing request IDs, one synchronous owner, repeated Hello/wrong epoch/replayed ID invalidates session, no retries. Fatal malformed frame closes without response. Error payload empty. Client faults on bad correlation or response size, closes on failed Hello/InvalidSession. Transport must close on timeout/cancellation or uncertain framing. Neither side authenticates the peer.

ReadMain/Heap/Absolute: uint64 offset + uint32 length. ReadBatch: uint32 base (0 main,1 heap,2 absolute), uint32 count (1..40), then count ordered 12-byte range records. ReadPointer: uint32 flags=0, then uint32 length + uint32 jump count (2..65, last jump final offset), signed int64 jumps. ReadPointerBatch: uint32 flags (0 or 1 prefix reuse), uint32 count (1..40), then pointer records without per-record flags. All request/response lengths bounded by negotiated maximum, nonzero read sizes, no wrap, heap offsets within uint32. Successful read response is exact raw bytes in order; no partial success. Backends own process identity and final address validation; pointer prefix reuse is explicitly negotiated and requested. Server uses an injected read callback only, no physical backend connected yet. Identity, metrics and writes are reserved and return UnsupportedCommand. No changes to advertised Legacy capabilities or profiles.

14 shared payload vectors plus session tests cover negotiation, limits, pointer sign, read failure, unnegotiated capabilities and duplicate request rejection. The transport integration and hardware remain pending.

## Phase 4A — opt-in physical transport candidate
config.cfg accepts wifi2 or usb2, mutually exclusive. wifi2 uses TCP port 6000, one connected client at a time; usb2 uses the existing USB endpoint pair. Both carry raw 32-byte header then raw payload (no legacy USB length prefix, no CRLF). Request body bounded to 21128 bytes, response to negotiated 2 MiB, one staged response, per-connection monotonically allocated epoch. The physical backend invokes Phase 2 range and pointer planner under freezeMutex with before/after PID validation. No global ResponseSink binding. USB faults/reconnect require sysmodule restart (no reliable USB disconnect event); TCP closes on frame fault. USB driver calls may block beyond software deadline on device; physical verification is required. SDK has explicit PlatformTcp2/PlatformUsb2 profiles and typed SwitchClient memory/pointer reads. Metadata, CLI device benchmark for V2 profiles, mutations, dual mode and fair multi-client scheduling remain unsupported. Do not expose unauthenticated ports; use authorized isolated devices only.

## Phase 4B metadata
DeviceIdentity capability 0x100; GetDeviceIdentity empty request, 72-byte LE response: PID, title ID, legacy-compatible numeric title version, main base, heap base (five uint64), 32 raw build-ID bytes. No console serial/account identifier. No active process or metadata failure returns ReadFailed. PID checked before/after, not a transactional snapshot. Metrics capability 0x10: empty request, 120 bytes (seven count/ns uint64 pairs and failure uint64, LE), same counters as M1. Capabilities omitted if negotiated limit too small. Metrics query excluded from dispatch count, output can affect later sink counts. Both are injected backend operations, not mutations. Binary diagnostic and benchmark compare complete process identity during run; legacy fixture build-ID prefix remains comparable. No firmware package identity attestation.

## Phase 5C write ACK (opt-in)
WriteMemory/WriteBatch: 72-byte exact DeviceIdentity snapshot, uint32 flags (0 no verify, 1 verify), uint32 count (1..40, WriteMemory requires 1), followed by count absolute-address uint64, size uint32, raw bytes records. Each size 1..4096, total request <=21128 bytes and negotiated limit. Reject zero/wrap/overlap/trailing bytes before backend call. WriteAck requires DeviceIdentity capability; WriteReadback requires WriteAck. ACK is header Ok with 8+4*count bytes: uint32 outcome (0 all succeeded,1 identity rejected,2 stopped), uint32 count, uint32 item states (0 not attempted,1 executed,2 verified,3 outcome unknown,4 verification failed). Header Ok means valid structured ACK, not successful mutation. No retry, rollback, game-save confirmation or atomicity. On backend failure without structured ACK, header OutcomeUnknown and session closes. Process snapshot and current PID checked under the existing serialization lock. Firmware enables write capability only with explicit -write config variants; SDK explicitly opts in. Legacy writes unchanged.

## Phase 8B optional extensions
Command 5 GetRuntimeMetrics / capability 512: empty request, response 18 LE uint64 (144 bytes): live response, peak response, live dynamic response, peak dynamic response, live dynamic request, peak dynamic request, response allocation failures, queued tickets, outstanding tickets, reserved bytes, peak outstanding, peak reserved, admitted, completed, cancelled, running (0/1), active transport sessions, total transport sessions. Includes current request and pre-Hello channels; memory counters and scheduler snapshot are not globally atomic; logical bytes, not full heap or kernel telemetry.
Command 48 HidControl / capability 1024: 24-byte request (six LE 32-bit words: operation, 16-bit standard gamepad mask, signed LX LY RX RY in [-32767,32767]); op 0 Acquire, 1 SetState, 2 Reset, 3 Release. Non-SetState state must be zero. Response 4-byte uint32: 0 Applied, 1 Busy, 2 NotOwner, 3 DeviceFault. Header Ok indicates valid structured response, not successful control. Single epoch owner, two-second lease renewed on successful Acquire/SetState/Reset. On expiry/disconnect neutralize; failure quarantines control until restart. No automatic replay, no implicit acquisition by state command. No system buttons, screenshots, touch, keyboard or sequence in this extension.
