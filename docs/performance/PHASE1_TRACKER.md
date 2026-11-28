# V2.6 Performance Foundation tracker

| Task | Status at first implementation |
|---|---|
| PLAT-001 | source baseline pinned; measured baseline pending |
| PLAT-002 | V3 architecture proposal |
| PLAT-003 | pending firmware metrics instrumentation |
| PLAT-004 | pending SDK runtime metrics |
| PLAT-005–007 | BDN project and HEX/USB codec benchmarks; build validation pending |
| PLAT-008–010 | SDK loopback read, pointer-read and multi-read benchmarks; no hardware timing |
| PLAT-011 | scripted TCP loopback; general simulator pending |
| PLAT-012 | existing FakeUsbEndpoint regression tests retained; standalone simulator pending |
| PLAT-013–014 | offline CLI benchmark, JSON/CSV/Markdown, report verifier |
| PLAT-015 | existing Docker SDK invocation documented; execution pending |
| PLAT-016 | offline Windows/Linux CI; no noisy hard timing threshold |
| PLAT-017 | existing baseline compatibility jobs retained; new run pending |
| PLAT-018–019 | pending application scenario fixtures |
| PLAT-020 | read-only test requirements documented; real device runner and execution pending |

No firmware changes, protocol changes, new writes or SDK API changes in this increment. Next: CI acceptance, instrument runtime by phase, then complete device test runner and establish measurements before tuning.

## Phase 1B metrics increment
Phase 1A 8549511 accepted in push and PR (9/9 each). PLAT-003/004: initial stage counters and opt-in facade metrics implemented, pending CI and hardware overhead measurement. Fine-grained SDK queue/network timing, buffer counters and real-device benchmark remain pending. See METRICS.md.

Device benchmark runner: PLAT-008/009/010/020 initial implementation for all five explicit profiles, main/multi_main/pointer read fixtures, hash and identity checks, JSON/CSV. Loopback smoke pending CI; no actual Switch measurements. Remaining: real device comparison, firmware overhead measurement, fine-grained SDK timings and standalone simulator.

Phase 1 code acceptance: 1f2b816, Push/PR each 9/9. Actual Switch measurements pending. Phase 2A started; see PHASE2_MEMORY_CORE.md. All phases 1–5 now belong to V2.6.
