# V2.5.2 final acceptance — 2026-11-28

Fixed baseline v2.5.1 = 5d330cbe85216f04d1fb7389e5f10aacf7240810. Initial A/B candidate 0d879ec, workflow 46111646669 success; 3 samples per case, CI smoke only.

| Case | Baseline P95 us | Candidate P95 us |
|---|---:|---:|
| command encode 4 KiB payload | 385.8 | 51.4 |
| HEX decode 4 KiB | 77.8 | 17.5 |
| HEX decode 64 KiB | 395.4 | 105.9 |
| TCP loopback 4 KiB | 232.7 | 151.2 |
| TCP loopback 64 KiB | 881.2 | 300.6 |
| TCP loopback 8 B | 83.8 | 2433 |
| TCP multi 64 B | 101.1 | 128.3 |
| TCP pointer 32 B | 123.7 | 165.1 |

Do not infer actual device gains or regressions from 3 samples, especially 8 B/1 KiB scheduling outliers. Increase CI A/B to 100 samples; shared runner timing remains informational. Run multiple alternating measurements on a controlled machine before using latency thresholds.

## Gates

- Official Microsoft.DotNet.ApiCompat.Tool 10.0.100, baseline assembly left, candidate right, named parameter rule, no suppressions; Windows/Linux. Additional original compiled tests run against substituted candidate DLL (no test recompilation). Additive API permitted. Package install/consumer remains existing Baseline gate. This checks the pinned SDK, not every third-party fork or binary ever distributed.
- Immutable pinned upstream sources, protocol metadata/docs, registry, dispatcher, wire limits, USB firmware framing, HID/Freeze/device/clock paths and runtime lock audited by git object identity. Existing protocol validation checks original 50, Koi 53, Platform 55 and reply flags.
- Same native host harness compiled against baseline and candidate: all 55 registry mock dispatches in each mode, empty/errors, scalar types, text, HEX upper/lower, binary payload and headers across boundaries. Compare exact captured bytes (not transport chunk count); host scalar and mock handlers only. Existing host and SDK regressions remain required. Does not prove all physical command semantics or timing.
- Default build and experimental read build, SDK, Docker, full baseline CI, benchmark and new audit CI must pass before merge recommendation.
- Remaining: physical five-profile testing, ARM64 NEON device execution, long-run memory/stability, HOME-Live application scan, final candidate release version. No merge/tag/release authorized here.

## PERF-27–34 follow-up

9c738f3: seven CI runs green. 100-sample push/PR: 4 KiB Poke P95 5.03x/4.00x; 64 KiB TCP 3.13x/2.34x; 8 B TCP 0.71x/0.29x; multi 0.22x/0.81x; pointer 0.63x/0.90x. 102 baseline binary tests and 132 candidate tests passed on both OSes; host trace 259436 bytes, 202 records, SHA256 0a1824cd64457d27ac52e6046dbcc7665dc7d4ef7fb230925012450b78639e91.

New candidate: scalar HEX <=16 bytes, vector runtime above (provisional threshold); per-session 1024-byte small-frame storage under command gate, zero used bytes, lazy error description. Disabled metrics sample ring lazily allocated and delegates only created on enabled branch; unchanged opt-in counting. Multi and pointer command encoding via StringBuilder, fixed-read validation uses spans and preserves range/chain/length checks. USB uses monotonic timestamp conversion rather than TimeSpan creation, same per-fragment deadline and cancellation checks. ABBA builds each SDK once then executes A/B/B/A, 32 warmups and 1000 samples per scenario per round; median of run summaries, not pooled percentile; preserves all four raw reports and two pair comparisons. Expanded sizes 8/16/17/32/64/344/448/1024/4096/65536, separate encoder cases, bounded metrics ring loop. No device IO, no timings guaranteed, no release or changed defaults. Hardware and prolonged physical stability still pending.

## RC2 C# correctness (pending CI)

CS-001/002: use Math.Min(readChunk, length-i), validate destination before transmission, exact independent address/length tests at 128, 448, 1024, 4096, 16384, 65536, 2097152 bytes including top-of-address-space. CS-003/004: socket instance is generation, lifecycle serialized, queued and multi-chunk operations pinned to original socket, old faults cannot mark new generation, active disconnect aborts rather than waiting for command gate, no automatic replay. CS-008: common ABBA adds 5000/8193-byte legacy chunk loop at 448-byte chunks, zero configured pacing; full candidate additionally measures 4096-byte opt-in. Independent expected command and byte equality; offline only. Existing protocol, API, pacing defaults and firmware unchanged. New tests and benchmark not yet executed; require exact commit CI.

## RC3 session and native access safety (pending CI)

RC3-001/002: USB queued operations capture session generation and validate under endpoint lock. RC3-003: public raw command snapshots before validation; private typed encoders avoid a redundant copy; legacy async mutation data snapshotted. RC3-004/005: memory/pointer handlers use one PID/debug handle with checked address arithmetic; freeze worker uses explicit observed PID. RC3-008: production memory/pointer handlers execute against fake libnx process/handle/IO in three firmware variants. No ACK or automatic replay; public CLR signatures, default pacing and wire protocol unchanged. Final exact CI, downstream and hardware acceptance pending. USB blocking driver cancellation and strict parameter parser are not included.

## RC3 follow-up — strict memory arguments and USB full transaction coverage

Baseline 5ca30b11227278207ee31461b6b525a4d97c9c42 passed all eight CI runs (PR benchmark attempt 2 after the pinned v2.5.1 SafeWaitHandle failure). RC3-006: memory/pointer handlers use complete bounded numeric tokens, signed pointer displacements, validated legacy hex/decimal-pair payloads including odd leading digit; malformed read emits empty response, malformed write performs no attach/IO and sends no ACK. Other domains' legacy parsers (including freeze/config/HID) are unchanged and remain a follow-up scope. Host tests cover uint64/int64 boundaries, malformed input before attach, and exact decimal/odd HEX payload bytes. RC3-007: typed USB variable/fixed bounds enforced at response header; public legacy ReadRaw length remains a hint. Cancellable queued requests poll the existing monitor in 25ms intervals; cancel after request header or payload quarantines session, cancellable write pacing retains default delay. Existing driver calls remain synchronous and cannot be interrupted until returning or their existing timeout. RC3-009: complete SDK USB mock endpoint benchmarks use independent commands and frame headers, 512-byte fragmentation, verify every reply and transaction count; 5 additional common cases (344/448/65536 bytes, multi64, pointer32), 5 additional candidate opt-in no-read-delay cases. Common 42, full candidate 51 cases. No actual device throughput claims. New exact SHA CI required; no changes to formal release, upstream snapshots, wire protocol, public CLR signatures or production pacing defaults.
