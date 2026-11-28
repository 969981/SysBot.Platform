# RC3/RC4 C core reconciliation

RC3 ad548168 and RC4 37caff25 share identical firmware tree a14daa7a7fab66809f683b652d9dc7e0a3cb6708. Main at 8f8825d has a newer distinct core. Do not merge the old firmware tree or compile a second legacy implementation.

| Historical module | Unified disposition |
|---|---|
| legacy_read_plan | memory_plan (64 KiB adjacent merge, exact fallback, order and overflow checks), retained |
| read_buffer | memory_plan pool (64 KiB, zero on release, allocation counters), retained |
| tcp_line_reader | legacy_tcp_reader + wire (4096 B tails, event mode, stress), retained |
| legacy_read_context | ProcessSession, request-local handle, final PID check, added Legacy per-read current check and same-session relative pointer |
| memory_arguments | import checked numeric and payload parser, route all Legacy memory/pointer commands through it |
| backend_device | main module bounds already checked |
| response | main HEX encoder and opt-in coalesce retained |
| worker_freeze | existing unified worker and experimental batching retained; independent timing audit remains |
| native_access_tests | port historical process-boundary and parser regression to actual unified handlers/session/backend |

Strict parser accepts valid decimal/0x, signed displacements, odd leading nibble and historical unprefixed decimal pairs; rejects malformed/overflow fields before attach. Invalid query retains empty response; no mutation ACK. Legacy current-PID checks stop before subsequent reads; SBP/2 read policy unchanged. No cross-request pointer caching. Main firmware is still the sole production implementation. Host fixture stubs libnx, not hardware. Old branch build profiles and other research require separate review before branch deletion. No release or hardware qualification.

Freeze audit: RC3 checks active PID before each slot and breaks on identity change. Unified worker already retains grace/pacing, title/range checks, request-local handle, ordered writes and no-ACK; restored stop callback PID guard so rejected writes are not repeatedly attempted on changed process. Extra PID-check overhead requires measurement on hardware. Added cross-flavor host wire CI and restored dedicated RC4 original consumer acceptance. Modern/V25 direct replacement remains known incompatible and can be run explicitly as diagnostics. RC2 report schema validation now checks both actual NODELAY fields; no gate bypass.
