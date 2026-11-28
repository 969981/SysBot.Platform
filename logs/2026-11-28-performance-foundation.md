# 2026-11-28 — Performance Foundation
Branch: feat/performance-foundation-v2.6. Source baseline: fec33f047e22ebf09426e05001ee964a393f0939.
Added offline CLI benchmarks, deterministic TCP SDK loopback, BDN codec benchmarks, report validation, Windows/Linux performance CI and architecture/phase tracker. Existing firmware, SDK public surface, upstream sources and baseline CI intentionally unchanged. V2.6 is a development milestone only. No real hardware measurements or certification. CI and remaining PLAT tasks require separate acceptance.

## CI correction
Initial Linux PR benchmark executed all 17 cases but report verification failed because SnakeCaseLower serialized MiBPerSecond as mi_b_per_second. Explicit JSON name preserves the schema. Push Linux benchmark also hit a disposed SafeWaitHandle; remove APM wait handle ownership from TCP connection lifecycle, keep existing deadlines and fail-closed framing. Add repeated loopback connection regression. Stack traces now retained for benchmark failures. Fresh CI required; no hardware data.
