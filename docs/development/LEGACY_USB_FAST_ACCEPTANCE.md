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
