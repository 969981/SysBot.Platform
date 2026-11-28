# 2026-11-28 — V2.5.2 compatibility performance

Start from v2.5.1, isolated development branch. Implement buffered TCP receive, larger HEX chunks, reusable native read buffer, single-pass/direct-target SDK HEX decode, portable regression tests and plan. Default chunk size/pacing, command registry, USB framing, mutation paths, upstream snapshots and release identity unchanged. CI and physical measurements pending. See [plan](../docs/performance/LEGACY_V2.5.2.md).

Phase A latest cb39dff: all three CI runs successful. Phase B: explicit SDK read settings, request-scoped native read context and optional ordered contiguous batching; default native flags OFF, preserve original command dispatch and write behavior. Added portable and SDK loopback tests, CI compile of opt-in firmware followed by clean/default build. New CI and hardware performance evidence pending.
