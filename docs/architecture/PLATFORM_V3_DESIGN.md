# SysBot.Platform Next — V3 architecture (proposal)
Baseline commit: fec33f047e22ebf09426e05001ee964a393f0939. V2.6 is the consolidated engineering milestone for phases 1–5; package versions remain separate until release.
Keep SysBot.Base public API and assembly compatibility; preserve both upstream snapshots and all existing command semantics. No package version bump or hardware certification in this stage.

## Layers
Application (HOME-Live / ACNH-Platform) -> typed SDK -> operation planner -> session/scheduler -> protocol engine -> TCP/USB -> firmware dispatcher -> runtime/backend.
Application owns game semantics, dirty state, persistence and recovery. Platform owns transport, capability negotiation, bounded memory and device identity. Never replay ambiguous writes; no claim of atomic game transactions.

## Milestones
1. V2.6: baseline, offline benchmark/report, instrumentation, simulator, physical read-only acceptance.
2. V2.6 Phase 2: measured buffer/HEX, peekMulti and pointer improvements; preserve correctness on failures.
3. V2.6 Phases 3–4: SBP/2 specification, C/C# shared golden vectors, binary TCP/USB behind explicit profile.
4. V2.6 Phase 5: request-local response state, bounded fair scheduler, dual transport serialized execution, explicit mutation outcomes.
5. V3 alpha/beta: compatible SDK, optional multi-device manager, application integration.
6. Stable: real device compatibility and 72h endurance; release manifest distinguishes simulated vs real evidence.

## SBP/2 framing core
32-byte little-endian header: magic 4, version 2, flags 2, request ID 4, command 2, status 2, payload length 4, session epoch 4, reserved 8. Phase 3A framing contract is defined in [SBP_V2_SPECIFICATION.md](../protocol/SBP_V2_SPECIFICATION.md); transport and payload negotiation are not implemented yet. Specify handshake, reserved bits, unknown commands, limits, malformed frames, session rollover and errors before implementation. Single in-flight request first; no blind extension probe against original firmware. No exposure of unauthenticated services to the public internet.

## Gates
Baseline workflow remains unchanged. Add offline performance correctness checks; no wall-time thresholds on shared runners. Collect comparable hardware results before tuning targets. Runtime changes require resource ownership and failure-path tests; no automatic mutation replay. Real device results must include exact firmware/SDK commit, OS, transport, and authorized test fixture.
