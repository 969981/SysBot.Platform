# V2.6 Phase 5A — Request Runtime Core

Scope: SBP/2 firmware, portable C simulator and SDK request lifecycle. No wire contract changes, no new capabilities, no legacy protocol changes. No new write functionality.

## Ownership
DeviceSession holds protocol state and channel kind, with at most one owned RequestContext. Epoch allocation is atomic and refuses wrap; the device session is single-owner, NOT a thread-safe dispatcher. A request starts EMPTY, receives a validated header and bounded owned payload (up to 21128 bytes), becomes READY only after complete reception, EXECUTING once, COMPLETE on a valid response, RELEASED on cleanup. Abandoning an incomplete request invalidates only its device session. Zero-init before reuse; do not copy live contexts or reopen a session while it owns a request.

ResponseContext owns the reply header, byte buffer, capacity and lease flag. Small responses use its inline 16-byte storage; larger ones obtain the existing bounded buffer lease, with allocation failure reduced to an explicit error when the requested payload cannot fit. Release exactly once after send/failure, independently of another session's buffer. No global request-body array, no global response sink in SBP/2. Maximum response remains 2 MiB; per-session cap is NOT a global concurrent memory budget. Phase 5B must provide admission limits before enabling multiple real channels.

## ProcessSession
Each binary memory or identity request owns a fresh debug Handle and observed PID, under the existing freezeMutex (also used by legacy and Freeze worker). Before attach and after read check application identity; on shutdown or failure close the handle and unlock. No binary path borrows or updates the legacy global debughandle. PointerPrefix remains request-local. No cached process handles, game switch migration, write transactions or atomic game-state snapshot guarantee. Metrics query requires no process handle. The Switch-specific process layer is compiled in firmware CI; host runtime test uses injected backend, not Horizon syscalls.

## SDK
Capture the Sbp2ClientSession object before waiting for the single-flight gate; object identity is the local connection generation even if remote epoch repeats after reboot. Clone read input before queueing. Shared execution method rejects closed/replaced generations; a single five-second software deadline covers queue and transfer. Cancellation while waiting or before Begin sends nothing and leaves unrelated active request intact. After Begin, framing/timeout/cancellation closes transport; explicit recoverable status retains session. No automatic replay. Native USB calls can block despite software deadline. Disconnect waits for current owner; preemption, bounded queue admission and scheduler fairness are future work.

## Acceptance
Portable C tests: distinct sessions and epoch exhaustion, one request per session, partial receive cancellation, independent response leases, idempotent release, oversized request rejection. Simulator uses same ownership layer and end-to-end CLI benchmark. SDK tests: queued cancellation and rejection after a fault, followed by explicit reconnect. CI and real-device validation required. Phase 5B: bounded global queue/bytes, per-channel sessions, fair serialized backend execution, transport lifecycle/shutdown and dual-mode physical validation. Phase 5C: explicit write acknowledgement and verification with separate application persistence status.

Phase 5B: firmware uses a shared FIFO scheduler and separate channel workers. See [REQUEST_SCHEDULER.md](REQUEST_SCHEDULER.md) for admission budgets and ownership. SDK bounds local admission to 16 total operations per binary transport, including one executing. No writes yet.
