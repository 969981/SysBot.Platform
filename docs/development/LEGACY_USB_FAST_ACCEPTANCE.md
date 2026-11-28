# Legacy USB fast acceptance

Candidate, hardware_verified=false. Same unified NSP as standard usb; select one install package. The old DLL and its wire format are unchanged.

## Scope
Default usb sleeps 50 ms after each processed command (unless configured). usb-fast starts at zero, with 1 ms backoff on a zero-byte idle read. No claim about actual libnx USB call latency, physical throughput, cable reset semantics or CPU usage. Keep 4-byte header and payload separate; short header/payload or malformed command latches a fault until sysmodule restart. A zero read before a header is idle, not a retry of a partial frame. No mutation replay. SBP/2 usb2 unchanged.

## Physical acceptance
1. Record firmware commit/NSP hash, Switch OS/Atmosphere, host OS, USB driver, cable, port, SDK/DLL hash, actual configure pacing.
2. Compare standard usb vs usb-fast, same workload. Read-only getVersion/identity, 8/256/4096/16384 byte reads, multi/PointerPeek, screenshot. Capture p50/p95/p99 and bytes, timeouts, CPU/idle utilization. Separate SDK chunk pacing from firmware pacing.
3. Use disposable authorized game state only for write/readback, freeze pause/clear and controller tests; do not replay unknown writes.
4. Disconnect/reconnect, short-frame/fault behavior and safe restart; do not change framing or retry until physical evidence establishes safety.
5. Sustained test over hours, record memory growth, host CPU, throughput and failures. Keep usb default until physical acceptance. Roll back by power off, restore backed-up module or config.cfg usb, restart.

Host fixture is a callback-driven synthetic USB boundary using production IO and response encoder, not a physical libnx transfer. Do not claim hardware speedups or direct USB DLL compatibility from it.

## Cross-SDK native host gate
Four independently built SDKs use their actual SwitchUSBAsync and injectable IUsbEndpointChannel against a shared-library bridge compiling production LegacyUsbIo, response and wire modules. Synthetic memory and endpoint callbacks only; no physical USB or production dispatcher. Two firmware pacing policies, SDK initial read delay 0/1, endpoint fragment 64/4096, five read sizes (8 to 65536), multi, pointer, screenshot; 64 rows per SDK. Verify payload, header/payload boundaries, write/readback and no-ACK commands. Firmware sleep is counted, not executed in host benchmark; measured latency includes synthetic P/Invoke and copy overhead, not bus throughput. No automatic tuning on physical devices.

## SDK and fixture allocation follow-up
Modern now reuses 4-byte request/response headers and its endpoint delegate under the existing transaction monitor, uses timestamp-based frame deadlines, bounds typed responses before allocating their payload, and stages public raw reads into pooled storage (cleared on return; caller buffer unchanged on failure). Public signatures and default 1 ms initial pacing remain unchanged. RC3/RC4 already use reusable headers and deadlines; no changes to historical ABI variants. Host benchmark explicitly compares original allocation/copy endpoint with synchronous pinned direct destination endpoint (test-only), records process-wide managed allocation deltas including SDK/tasks/fixture, not isolated SDK allocation or physical USB. Two 64-row reports per SDK with same DLL hash. Native bridge does not retain managed pointers. No physical driver modification or firmware pacing change.

## Dedicated worker decision (host evidence)
04c05be ordinary build/API/RC2 staging passed; paired USB benchmark failed to compile due to test-only CS0136 in Direct/Copy local variables. Corrected variable scope and build once/run twice against identical SDK DLL. Validate exact 64-row keys per mode, SHA256 of output assembly, wire callback counts and pacing, finite allocation/latency values. No changes to production SDK or firmware in this follow-up.

Existing Modern UsbWorkerBench packaged DLL evidence (46146615435, jobs 140984160352 Linux and 140984160388 Windows; SHA256 FD374693F38ABC8637F9F7E3EDE3D2A2DDF3551D7AAED44D0DEE50C98DEE874F), synthetic 4 KiB, 64 B fragment, zero SDK delay: single concurrency Linux threadpool/dedicated 33579.94/25317.46 ops/s, Windows 37785.98/16345.92; eight concurrency Linux 42670.93/56830.80, Windows 43754.70/62126.87. Dedicated always uses one endpoint thread; it serializes all transactions, does not increase physical USB bus parallelism. No default migration to RC3/RC4: opt-in only after native bridge baseline, cancellation/session generation, queue full, stale mutation and idle worker lifecycle tests. Physical driver calls may block. These separate synthetic reports do not establish hardware speedup.
