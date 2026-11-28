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
