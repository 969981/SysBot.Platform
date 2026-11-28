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
