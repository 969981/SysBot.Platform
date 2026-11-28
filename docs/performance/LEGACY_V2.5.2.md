# V2.5.2 — Legacy-compatible performance

Baseline: tag v2.5.1 / 5d330cbe85216f04d1fb7389e5f10aacf7240810. Separate from V2.6; 55 commands, protocol 1, wire version 2.5, public/protected CLR APIs and existing package version stay unchanged until release review. No hardware measurements.

## Increment A

- PERF-01: 4 KiB per-client receive staging, one command dispatched per poll pass; retained bytes trigger a non-blocking poll. Preserve CRLF/LF, original line cap, validation, connection isolation and existing sleep. Static buffers add approximately 68 KiB of storage; hardware memory budget must be checked.
- PERF-02: 8 KiB HEX output chunk (previous 512 bytes), same uppercase/lowercase, LF, USB binary and response failure behavior. 2 MiB read: theoretical 8192 to 512 data callbacks, not measured network speed.
- PERF-08: bounded 64 KiB reusable read buffer with atomic lease, clearing used bytes on return and malloc fallback. Preserve read order, attach/detach, response caps and all-or-error output.
- PERF-17/21: SDK validates and decodes each HEX byte once into final result, including chunked reads; preserve diagnostics, complete-frame error handling, timeout, gate, existing pacing and write behavior.
- Portable tests: every split of a coalesced command sequence, invalid/oversized lines, pool reuse and zeroing, uppercase/lowercase output across chunk boundaries. Existing baseline and Docker jobs remain required.

## Next

PERF-03/04 opt-in larger read blocks/pacing only after profile-specific hardware baseline; PERF-05/06/07/09/10 request contexts and contiguous read merging require evidence of equivalent error and dynamic memory semantics (no cross-request pointer cache, no mutation changes). PERF-11–16 USB and PERF-18–20/22–26 remaining codec, allocation and diagnostics work. V2.6 has candidate implementations but no blind cherry-pick of changed command inventory, timing or observation semantics.

Acceptance: fixed fixtures on OriginalTcp25, KoiTcp25, KoiUsb25, PlatformTcp1 and PlatformUsb1; compare payload hashes, error classes and API surface; benchmark P50/P95/P99, allocation, read calls and throughput. No automatic write replay, ACK changes, new protocol, hardware verification or public release.

## Increment B — gated read performance (2026-11-28)

Phase A cb39dff passed baseline push 46109908306, PR 46109912141 and Docker PR 46109912140. SDK adds explicit caller-confirmed PlatformTcp1 read-only chunk override (up to 2 MiB) and optional no inter-chunk delay. Reset restores legacy settings; writes, default chunk/delay, raw typed query path and USB unchanged. Example: `socket.ConfigureReadPerformance(BotbaseProfile.PlatformTcp1, 64 * 1024, true)`; configure before I/O; use only on known matching firmware after fixture validation.

Native experimental build flags default OFF: `make clean && make LEGACY_FAST_READS=1 LEGACY_MERGE_READS=0` in firmware/botbase. Context attaches to a single PID and checks before/after, uses required main/heap metadata only, handles relative reads and pointerPeek/PointerPeekMulti within request. Pointer chain order and final offset semantics preserved; no pointer prefix cache. Optional LEGACY_MERGE_READS=1 combines only adjacent ordered spans up to 64 KiB, retries original read-only spans on combined failure, never reads gaps or deduplicates. It may alter live observation timing; keep OFF for strict compatibility. No persistent debug handles. Existing pointer address queries, pointerPoke, other writes, freeze and legacy default read path unchanged. CI compiles experimental merged variant then cleans before packaging default candidate. Experimental builds are not automatically packaged or published; hardware validation and benchmark remain pending. Clean rebuild on flag change mandatory.

## Increment C — USB, runtime HEX and buffers (2026-11-28)

7928a37 passed baseline push 46110549505, PR 46110552905 and Docker 46110552912; 33c546e push attempt 2 also passed. PERF-11/15: per-connection 4-byte request and response buffers, cached endpoint delegate, timestamp deadline with no Stopwatch object or local closure. PERF-12/13/19/20: typed queries still read straight into their result; default raw read rents a staging buffer, only publishes on success, and clears on return. Explicit `usb.ConfigureReadPerformance(BotbaseProfile.PlatformUsb1, skipReadDelay: true, directRawRead: true)` enables direct caller-buffer read (may modify prefix on failure; discard buffer on error), and separately removes fixed 1 ms pre-read wait (PERF-14). Reset restores defaults. Same transaction lock, request length+2, exact response framing, deadline, no-replay/quarantine and mutation pacing. Oversize destination is rejected before consuming payload and connection discarded.

PERF-18: native AArch64 NEON table lookup and interleaving with scalar tail/host fallback; SDK uses .NET UTF-8 Convert.FromHexString span overload, whose runtime selects supported vector path, with scalar diagnostic fallback for malformed data. No new dependency or wire change. PERF-16: offline fake-endpoint 256 KiB+17 fixture, 1/4096/65536 byte fragmentation, direct and returned arrays; no measured USB bandwidth or physical driver change. Added mixed-case HEX, lengths around vector boundaries, invalid characters, and raw USB failure/ownership regression tests. Existing response tests cover HEX byte parity for host scalar; native NEON compiled in firmware CI, device execution still pending. No firmware USB transport changes.

## Increment D — final SDK tasks and benchmark

57ec776 passed all three CI runs 46111072471/46111076677/46111076655. PERF-22 direct Poke byte encoding and single allocation for CRLF append; pointer HEX uses runtime codec, no new mutation traffic. PERF-23 pooled screenshot frame buffer with bounded growth and direct span decode, unchanged initial delay, framing, max size and quarantine. PERF-24 standalone deadline CTS for uncancelable caller; linked CTS for cancelable caller; no unsafe CTS pooling or deadline merging. PERF-25 explicit TCP NoDelay/buffer options applied on fresh connect; default unchanged; loopback scenarios compare default/NoDelay/NoDelay+256KiB. PERF-26 optional SwitchClient facade metrics (read/query/send, includes queue/protocol time, last 1024 samples, no payload retention, sends not ACK); direct legacy socket methods not instrumented by this facade; validated screen capture is also recorded. CLI benchmark and benchmark-device adapted from V2.6 without new protocol commands; smoke tests and report validation in package CI, offline timing informational. See [benchmark guide](LEGACY_BENCHMARK.md). No real hardware performance evidence or official release.

## Final acceptance

See [LEGACY_ACCEPTANCE.md](LEGACY_ACCEPTANCE.md) for initial measured CI A/B results and new ApiCompat / wire parity gates. No hardware certification.
