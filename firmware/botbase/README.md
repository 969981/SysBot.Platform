# Unified Platform Botbase — V2.6 candidate

GPL-3.0 source derived from the pinned Koi USB-Botbase snapshot. The upstream trees are retained for comparison, not separate platform implementations. See [development guide](../../docs/development/FIRMWARE.md). Not hardware verified.

One C source tree, one sysmodule program ID (430000000000000B), one build of `exefs.nsp`. The platform packager reuses those same NSP bytes for all five installation ZIPs. Select exactly one runtime mode in `config.cfg`:

| Mode | Protocol | Transport |
| --- | --- | --- |
| wifi | Legacy 1 | TCP |
| usb | Legacy 1 | USB |
| wifi2 | SBP/2 | TCP |
| usb2 | SBP/2 | USB |
| dual2 | SBP/2 | TCP and USB |

The package version is recorded in versions.json; legacy wire getVersion remains 2.5 and getProtocolVersion remains 1. SBP/2 modes are read-only by default; explicit write/HID suffixes are separate opt-ins and are not preconfigured installation packages. Dual2 does not simultaneously serve the legacy protocol. See [binary transport guide](../../docs/protocol/SBP2_TRANSPORT.md).

## Common core and compatibility boundaries

Runtime, memory planner, response pool, contiguous span merging and bounded single-span chunk iteration are shared. Protocol framing and response semantics remain separate. Legacy keeps its global debug handle under the dispatcher/freeze mutex; SBP/2 uses a request-owned ProcessSession with the same exclusion lock. Do not merge handle ownership or enable pointer prefix reuse in Legacy without independent compatibility and hardware evidence. Legacy freeze, writes without ACK and existing command semantics are preserved. No new protocol, SDK API or package version change is introduced by the shared chunk helper.

## Legacy DLL compatibility gate
The unchanged historical DLLs are explicit downstream consumers of wifi/usb modes. Preserve command names, request grammar, legacy wire identity, exact successful response bytes, empty/failure response semantics, no-ACK mutations, freeze offset/rate semantics and pointer non-reuse. Do not require new capabilities or an SDK change for Legacy. Common handle primitives and pointer iteration are shared internally; global Legacy ownership and request-local SBP/2 ownership remain separate under the same exclusion mutex. Host fixtures validate byte format, not physical old-DLL integration. Real original DLL and ACNHOrders tests are required before calling the candidate drop-in verified. No fake zero data on failed reads.

Legacy successful peek/peekMulti/pointerPeek requests now use a request-local ProcessSession with a borrowed dispatcher lock. The Legacy dispatcher still owns freezeMutex; SBP/2 owns its own acquisition. Legacy write/freeze and standalone pointer command handle ownership are unchanged. The independent Legacy native-wire CI uses the pinned historical ACNH DLL and the actual C response encoder against synthetic read/pointer/screenshot bytes, not a Switch or real memory backend.

Legacy absolute/main/heap writes and pointerPoke now resolve and write with one request-local ProcessSession, preserving no-ACK behavior; invalid/overflowing ranges and process changes fail closed. Standalone pointer traversal shares the session; pointerRelative still retains the separate legacy heap metadata query. The freeze worker shares the borrowed-lock ProcessSession and a portable freeze cycle core; slot order, title, heap-relative address, pause state, grace delay and freeze rate are retained. Failed writes continue to later eligible entries, without retrying the failed write. Per-write PID checks may add cost; no measured improvement is claimed. FreezeClear now frees active slots directly. No binary freeze commands or capabilities are advertised.

Freeze performance increment: cache active count (O(1)), preserve lowest free slot, and bound traversal by highest occupied slot. A portable batch estimator models contiguous slot-order runs up to 64 KiB, with synthetic 255 x 4 KiB and overlap/gap/title tests. The estimator is not a write executor; no coalescing or failed-write replay is enabled in Legacy. Screenshot capture now shares a native capture helper, while Legacy raw/empty response and SBP/2 validated JPEG remain distinct. HID ownership remains unchanged pending dedicated lifecycle tests.

Experimental Freeze batch executor shares the exact planner, uses a caller-owned <=64 KiB scratch buffer for adjacent slots, and stops on any uncertain write without replay. Host synthetic A/B checks equal final bytes (255 vs 16 callbacks), partial-write failure and stop. It is not connected to Legacy or SBP/2 production workers. Shared HID native device template, aligned work-buffer allocation and state submission are used by both controller implementations; protocol-specific lifetime, locks, timing and lease handling remain separate. No SDK or protocol changes.

Freeze diagnostics are cumulative since startup: lock wait/hold, execution, writes, confirmed/failed/uncertain blocks, batch cycles and allocation failures. `configure freezeStats 1` prints to the local diagnostic stream only (no wire reply). `configure freezeBatchExperimental 1` explicitly enables experimental batches, default off; `0` disables. Allocation failure or uncertain write latches Pause and disables batching; freezeUnpause cannot clear the latch. Inspect memory, then freezeClear removes the map and clears the latch before rebuilding. Do not enable on production islands until physical validation. Existing wire schema unchanged.
HID now shares staged native lease open/close, with cleanup after partial initialization and no free on failed driver release. Legacy state submissions and individual touch/key calls are serialized with the lifecycle mutex, not sleeps. Per-mode controller state, ownership and timings remain distinct. Full touch/key generation and controller type concurrency tests remain pending.

Freeze experimental scratch is lazy-allocated once per enabled interval (64 KiB), reused across cycles, and released on disable/clear/fault/shutdown. Legacy TCP receives up to 4096 bytes at a time with per-client retained tails (16 clients; 64 KiB payload buffer budget plus listener slot), preserving one command per polling round, original line cap, CRLF/LF and configured sleep. Existing blocking partial-line timeout remains; no claim of full nonblocking scheduling. Host wire tests cover fragments, coalesced commands and invalid/oversized input. HID mock tests inject each initialization/cleanup failure stage and guard the fault latch against repeated close; real driver failure semantics remain unverified.

Legacy TCP reader moved into a portable shared native module, with cumulative receive counters. Linux CI uses actual IPv4 loopback sockets to compare old bytewise and production buffered reader with 34-byte and 8194-byte synthetic commands and 0/5/50 ms pacing; includes per-client buffered tails, EOF mid-command and invalid bytes checks. This measures host receive/round-trip cost with a synthetic reply, not device SVC or actual game traffic. Default 50 ms sleep and existing configure behavior remain unchanged, including USB; no automatic pacing changes. Old DLL wire CI remains a separate fixture and is not yet routed through the new C socket reader.
