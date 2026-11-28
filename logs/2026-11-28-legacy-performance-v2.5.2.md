# 2026-11-28 — V2.5.2 compatibility performance

Start from v2.5.1, isolated development branch. Implement buffered TCP receive, larger HEX chunks, reusable native read buffer, single-pass/direct-target SDK HEX decode, portable regression tests and plan. Default chunk size/pacing, command registry, USB framing, mutation paths, upstream snapshots and release identity unchanged. CI and physical measurements pending. See [plan](../docs/performance/LEGACY_V2.5.2.md).

Phase A latest cb39dff: all three CI runs successful. Phase B: explicit SDK read settings, request-scoped native read context and optional ordered contiguous batching; default native flags OFF, preserve original command dispatch and write behavior. Added portable and SDK loopback tests, CI compile of opt-in firmware followed by clean/default build. New CI and hardware performance evidence pending.

Phase B 33c546e: PR baseline and Docker passed; push Linux SDK had intermittent SafeWaitHandle ObjectDisposedException in reconnect regression, package skipped. Retried failed jobs; replace APM wait handles in Connect/Disconnect with cancellable Socket task APIs, preserve 5s connect deadline, outer disconnect bound and quarantine/teardown. New CI required before Phase C.

Phase C: 7928a37 three CI green; 33c546e push retry also green. Added per-session USB headers, cached read delegate, timestamp deadline, pooled safe raw read and opt-in direct/skip delay; .NET runtime HEX acceleration and native NEON encoder, offline large/fragmented USB and malformed HEX tests. Preserve default pacing and lock, protocol and mutation paths. New CI pending; no device benchmark or merge.

Phase D: 57ec776 full CI green. Implement PERF-22–26 initial scope, adapt offline/device benchmark, comparison script, tests, package CI and docs. Hardware and final compatibility audit pending; no merge or tag changes.

Phase E: initial 0d879ec A/B push 46111646669 passed with exact source commits, 3 samples, command encode 7.51x P95, 64KiB HEX 3.73x, 64KiB loopback 2.93x; smaller cases mixed, no device claim. Add 100-sample comparison, Windows/Linux official ApiCompat and old binary consumer tests, immutable protocol source check and differential native host byte trace. New audit CI pending.

PERF-27–34: 9c738f3 seven CI pass, ApiCompat no breaking changes, 102 old and 132 new tests on both OS, exact 202-line trace. 100-sample reports suggest small TCP and multi/pointer regression. Implement provisional scalar threshold, gated small-frame reuse, lazy diagnostics/metrics, command builder and span validation, monotonic USB deadline arithmetic, ABBA 1000-sample runner and bounded metrics loop; new CI pending, no performance claim.

RC1: c28260e 7/7 CI and two 1000-sample ABBA reports, five priority TCP scenarios P50/P95/P99 improved; 138 candidate and 102 old binary tests both OS, exact wire parity. Set 2.5.2-rc.1 package versions, unchanged CLR/wire; add RC candidate workflow, three clean firmware configurations, standalone SDK/CLI packaging, manifest and exact-run qualification. No hardware certification, tag or merge.

## RC2 C# correctness and lifecycle hardening

Source audit identified wrong tail bound (MaximumTransferSize instead of readChunk), and legacy lifecycle race. Fixed chunk calculation, destination bounds, pinned connection generation and serialized lifecycle, added boundary/queued mutation/reset tests and legacy-path benchmark. No write retry, default pacing unchanged. CI pending; no physical hardware qualification.

RC2 candidate version 2.5.2-rc.2: synchronized SDK/CLI/firmware manifest versions, new build-rc2.yml replaces RC1 workflow on branch; stage_rc2/qualify_rc2 exact gate, full 1000-sample candidate benchmark in addition to common ABBA. RC1 historical scripts retained, no formal release or tag. Full CI and HOME-Live exact RC2 artifact tests pending.

## RC3 Unified Transport & Native Access Safety

SDK commit 34d3e7967aaa9010a9006cae04c2d6a6c2e3069b; native commit ccb128697540e9a499d52bde8f13305f1993dc53. RC3-001/002: USB queued operations capture session generation and validate under endpoint lock. RC3-003: public raw command snapshots before validation; private typed encoders avoid a redundant copy; legacy async mutation data snapshotted. RC3-004/005: memory/pointer handlers use one PID/debug handle with checked address arithmetic; freeze worker uses explicit observed PID. RC3-008: production memory/pointer handlers execute against fake libnx process/handle/IO in three firmware variants. No ACK or automatic replay; public CLR signatures, default pacing and wire protocol unchanged. Final exact CI, downstream and hardware acceptance pending. USB blocking driver cancellation and strict parameter parser are not included.

## RC3 gate reconciliation (2026-11-28)

1717981: SDK 171/171 on Windows and Linux push; production handler mock 24 cases x 3 variants on push and PR; RC3 package staging, Docker, PR benchmark, and API/binary consumer jobs passed. Compatibility push/PR failed the pre-RC3 immutable source gate at backend_device.c; the reviewed RC3 changes to backend_device.c, worker_freeze.c, commands.h now require exact Git blob IDs, with other fixed paths still compared to v2.5.1. Compatibility workflow additionally executes real memory/pointer handlers in all variants. No production source changes, no relaxed wire trace, no upstream modifications. The push benchmark failed in the unmodified v2.5.1 baseline SwitchSocketAsync.Connect SafeWaitHandle; PR benchmark passed. New exact SHA must pass all eight runs. No automatic retry or baseline patch.
