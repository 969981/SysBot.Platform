# 2026-11-28 — Performance Foundation
Branch: feat/performance-foundation-v2.6. Source baseline: fec33f047e22ebf09426e05001ee964a393f0939.
Added offline CLI benchmarks, deterministic TCP SDK loopback, BDN codec benchmarks, report validation, Windows/Linux performance CI and architecture/phase tracker. Existing firmware, SDK public surface, upstream sources and baseline CI intentionally unchanged. V2.6 is a development milestone only. No real hardware measurements or certification. CI and remaining PLAT tasks require separate acceptance.

## CI correction
Initial Linux PR benchmark executed all 17 cases but report verification failed because SnakeCaseLower serialized MiBPerSecond as mi_b_per_second. Explicit JSON name preserves the schema. Push Linux benchmark also hit a disposed SafeWaitHandle; remove APM wait handle ownership from TCP connection lifecycle, keep existing deadlines and fail-closed framing. Add repeated loopback connection regression. Stack traces now retained for benchmark failures. Fresh CI required; no hardware data.

## Phase 1B
8549511 passed push and PR 9/9 each. Added firmware stage metrics, capability-gated query, opt-in SDK facade metrics, tests and protocol registry validation. No hardware data or performance claim. New CI required.

Added initial device benchmark CLI with explicit profile and expected fixture hashes, main/multi/pointer reads, title/version/build checks, metrics and reports. Added loopback pass/mismatch CI smoke. Actual device comparison not executed.

## V2.6 Phase 2A
1f2b816 passed all 18 push/PR jobs. Consolidated release scope per maintainer. Implemented larger HEX output buffer, bounded reusable read lease, read-only process context, contiguous multi-read planner, single-context pointer read/batch, opt-in portable prefix resolver and one-pass SDK HEX validation. Host test coverage added; legacy prefix reuse disabled. CI and hardware measurements pending.

## V2.6 Phase 3A (prepared increment)
Added independent SBP/2 32-byte framing, generated shared command/status/capability registry, request/response correlation rules, 26 C/C# shared golden vectors and framing specification. Legacy behavior unchanged; no transport advertised or mutation semantics implemented. CI required before advancing.

## V2.6 Phase 3B
b01d51e passed all 18 push/PR jobs. Added portable SBP/2 session state, Hello/capability selection, bounded typed read payload codec, callback-based binary dispatcher, C# client state/correlation and 14 shared payload vectors. Reserved writes remain unsupported; actual TCP/USB integration and physical backend pending. New CI required.

## V2.6 Phase 4A
56f2766 passed all 18 CI jobs. Added explicit wifi2/usb2 device transport candidate, bounded frames, actual read backend and SDK binary profiles/typed facade. Legacy transport remains separate; binary writes/metadata/dual mode unsupported. New CI, loopback and physical testing required.

Phase 4A follow-up: added TCP fragmented loopback and USB raw endpoint simulation tests, read-error versus fault isolation, mutation rejection, transport guide and Docker SDK source archive vectors. Physical USB/TCP validation still pending.

## V2.6 Phase 4B
206e67b passed push 9/9, PR 11/11 including Docker. Added capability-gated binary identity and metrics, checked process snapshot, typed SDK codec and seven-profile CLI path. Added portable C synthetic backend, loopback TCP adapter, end-to-end CLI fixture test and comparable report aggregation. New CI and physical measurements required. Phase 5 not started.

## V2.6 Phase 5A
090df1e passed push 9/9 and PR 11/11. Added portable RequestContext/ResponseContext/DeviceSession ownership, bounded per-request input, response leases, atomic nonwrapping epoch allocation, actual request-local ProcessSession handle and same runtime in C simulator. SDK captures local connection generation before queueing, rejects stale requests, includes queue time in request deadline and tests cancellation/fault isolation. Existing legacy globals/Freeze mutual exclusion retained. No dual mode, writes or physical results. New CI required.

## V2.6 Phase 5B
7f51f9e passed all 20 CI jobs including Docker. Added portable three-slot FIFO scheduler, reservation held until response release, separate TCP/USB workers and explicit dual2 config, atomic epoch reuse prevention, configured-mode capability and bounded SDK admission. Added scheduler state/budget and SDK saturation/cancellation tests. Hardware service initialization, dual concurrency, native USB shutdown and endurance remain pending. No new mutations or main changes. New CI required.

## V2.6 Phase 5C
 a8249ea passed 20/20 CI jobs. Added opt-in write modes, bounded strong typed WriteMemory/WriteBatch, full expected process identity, non-overlap preflight, sequential item ACK, optional readback and uncertain outcome handling. SDK requires explicit opt-in, never replays, validates ACK structure; Legacy remains unchanged. Portable C and SDK tests added. No physical write or HOME persistence verification. New CI required.

SDK fake USB endpoint tests exercise opt-in acknowledged writes, lost ACK, no replay and missing negotiated write capability. These are synthetic, not physical hardware tests.

## V2.6 Phase 6A
fcbc87c passed 20/20 CI. Added AArch64 NEON encoder, .NET runtime span decoder, inline small requests, reusable SBP/2 headers and pooled TCP packet, TCP chunk/NODELAY, bounded USB reads and condition-variable scheduler wakeups. Added exhaustive invalid HEX tests and expanded offline report (51 cases, same-run scalar A/B, TCP/USB binary synthetic paths, up to 2 MiB). Physical performance, native USB tuning, write/pointer batch and concurrent endurance remain pending. New CI required.

## V2.6 Phase 6B
fca2ddf passed 20/20 CI. PR performance artifacts Windows 15250550744, Linux 15249809526: 2 MiB HEX 5.63x / 3.77x mean speedup, 5 samples only; Windows 8B outlier excluded from interpretation. Raised offline sampling to 100, warmup to 20. Added runtime logical memory high-water counters, native synthetic WriteBatch and PointerPrefixReuse A/B, three logical clients via pthread scheduler (10000 requests each in CI), manual soak workflow. No physical Switch operations or full heap measurements. New CI required.

Phase 6B follow-up: seven-profile aggregation now validates comparison metadata and source-kind declaration; seven synthetic schema fixtures exercise completeness and mismatches without claiming measurements.

## V2.6 Phase 7
61ccf76 passed all 20 jobs; 100-sample HEX Windows/Linux 2 MiB 4.27x/4.07x; native 30000/30000, zero live payload/response allocation failures, peak 2 MiB. Added Windows/Linux unsuppressed ApiCompat with two fixed baselines and public ACNHOrders disposable compile-only integration matrix. ACNH-Platform returned 404; no changes there. No device operations or release/main changes. New CI required.

## V2.6 Phase 8A gate diagnostics
2042771: 24/26 jobs successful, ACNH both failed CS0246 RegionScreenshotComparer. HOME PR 69 candidate and existing matrix fail before visible steps, no artifacts/logs; requested retry 46114151589. Added bundled DLL control, full ACNH-fork directional API delta logs, and PR-triggered 300000-request host soak. Upstream screenshot class found in AGPL fork; no unverified shim or dependency replacement. HID and RuntimeMetrics implementation deferred pending integration evidence. No main/develop merge or physical operations.

## V2.6 Phase 8B
1abcccc: 26/28 jobs passed; original ACNH bundled DLL compile passes; V2.5 and candidate fork ApiCompat and compile fail, same historical gaps (artifacts 15251132858 / 15251167552). Soak artifact 15251013791: 300000/300000, 8.084213 s, zero residual owned bytes/failures, 2 MiB peak. Added optional HID lease core, independent checked HDLS backend, watchdog and typed SDK methods, 144-byte RuntimeMetrics metadata. Tests host/fake USB only; no physical input or release. No changes to app dependency or main. New CI required.

## V2.6 Phase 8C
b427096 24/28 jobs passed; native HID dispatch test failed because prior injected fail_read remained true; reset fixture state, no bypass. Added bounded binary screenshot with variable length, HID sequence (16 steps/1000 ms, neutral + release), typed SDK and explicit read-only CLI diagnostics. ACNH original bundled passes, both historical replacement modes still fail. New CI required; no physical operation.

Phase 8C follow-up: independent ACNH adapter project (explicit JPEG decoder, RGB24 region comparison, typed device and sequence methods) and CLI synthetic binary smoke test. Direct old DLL replacement remains incompatible; no app migration or real device acceptance. All work pending new CI.

## V2.6 RC1
51a5746: 26/28 jobs passed (25/25 core plus ACNH bundled); historical replacement still failed. Added 2.6.0-rc.1 review-only six-target artifact staging, five platform install modes, SDK/CLI versions, ACNH delegate decoder bridge and sequence serialization, read-only device soak CLI. Actual decoder and old bot migration, HOME candidate, hardware and release review remain pending. No main merge or tag/publication.

## ACNH 2026 DLL audit
Actual binary metadata: 87552 bytes, 117 TypeDef, 570 MethodDef, 621 fields, 49 properties. Latest RC1 47 ApiCompat diagnostics unchanged vs V2.5. Added fixed-binary full Cecil inventory + normalized IL comparison and ILSpy project/disassembly workflow; results pending. Additive encoder overloads/offset selection, independent RGB24 imaging module (mean, distance, multi-region, reference pixel compare) and synthetic tests. No legacy transport rollback, no external app changes, no actual device use or publication.

## V2.6 RC2 legacy optimization
9db76dd assembly audit passed (262 files), actual historical RGB mean integer and inclusive boundaries confirmed. Submitted direct ASCII command encoding, legacy TCP direct destination decode, streaming screenshot HEX decoder, experimental USB 0/1ms delay (default unchanged), binary batch descriptor allocation reduction, integer mean RGB mode and adapter entry, actual three DLL encoder benchmark. USB worker, ordered range API, transport and hardware A/B pending. No release/version bump yet; no main merge or consumer dependency change.

## RC2 dedicated worker and ordered range follow-up
a59e8ef 36/38 CI passed; original/V25/RC2 4KiB PokeMain Windows 708.4645/395.1985/23.711 us, Linux 464.2765/204.2865/19.3445 us, allocation 287048/205152/8360 B. Submitted opt-in bounded USB worker with generation isolation, ordered ranges and actual TCP loopback benchmark. No physical device, no default transport change, no merge. New CI pending.

## RC2 host performance evidence
06e81b3 TCP loopback Windows/Linux cleanup timeout, primary error not visible. Fixed harness cleanup and diagnostic stages, restored old isolated dependencies, added 24-row worker A/B per OS and combined exact-commit evidence validation. New CI pending. No physical USB measurement; no default change, version bump, merge or release.

## RC2 USB results and TCP dependency fix
ee0e2fb: 36 passed, 4 failed (two ACNH historical replacement, two TCP benchmark), 1 evidence skipped. Both USB A/B passed. Original TCP seven scenarios passed; V2.5 NLog 5 runtime dependency missing in isolated build output. RC2 TCP not reached. Fixed copy-local runtime dependencies and preflight, added partial checkpoints. USB 4KiB / 8 concurrency / 0ms dedicated throughput +45.1% Windows, +28.7% Linux; sequential slower. Default unchanged. Historical ImageSharp vulnerability warnings confined to isolated benchmark; no decoding. No release/version bump.

## RC2 candidate preparation
bafdf01: 39/41 jobs passed, both TCP/USB benchmark platforms and aggregate evidence gate passed (46119475909). 150 total rows, 20244 formal samples. 16KiB main read Windows old/V25/RC2 24894.788/765.238/440.834 us; Linux 24386.706/462.126/227.898 us. Windows 8B regression vs V25 noted. Package versions now 2.6.0-rc.2, unchanged CLR identity and wire defaults; candidate stage requires exact head host evidence in same run, review-only. No merge, physical validation or publication. HOME-Live matrix still needs actual runnable CI.

## RC2 artifact verification and binary identity gate
1a24039 39/41 jobs passed; RC2 candidate 12/12, artifact 15253311064 downloaded and all checksums including 8 install ZIPs verified. SDK/NuGet/CLI DLL identical hash 4B17315F..., benchmark DLL separately compiled hash 5F3A9130... (same source commit). Tightened candidate workflow to build first and benchmark actual packaged DLL, aggregate and stage require identical hashes. HOME-Live 7281871 three-mode runs had zero runner/steps; no compilation verdict. No main/develop merge, real device testing or release.

## Unified C firmware core — first increment
One platform NSP is packaged in five runtime modes. Extracted shared bounded memory chunk iteration into memory_plan for Legacy and SBP/2 single reads, preserving Legacy absolute unsplit reads and existing MAX_LINE_LENGTH splits. Added host tests for exact order, tail, unsplit, failure stop, invalid sizes, null callbacks and address overflow. No changes to SDK, write/freeze behavior, handle ownership, protocol bytes or upstream trees. CI and physical device acceptance pending; no speedup claimed.

## Unified firmware core — handle and pointer primitives
First increment b9afc111: baseline 46138801087 and performance 46138801095 both completed successfully. Shared native handle open/close and raw read/write calls between Legacy and SBP/2, retaining caller-owned locks, PID checks, timing boundaries, failure and ACK semantics. Legacy standalone pointer traversal now uses common memory_pointer_resolve with prefix reuse explicitly disabled; metadata/attach order unchanged. Added fixed TCP/USB response payload fixtures and pointer no-reuse/invalid tests. Original DLL without modification is a hard compatibility target on Legacy modes; host fixtures alone do not establish actual old-DLL or hardware behavior. No SDK changes, no main merge, no physical test. Full ProcessSession ownership consolidation remains deferred until lock/lifecycle and original-client evidence. New CI required.

## Unified firmware core — borrowed-lock read sessions and original DLL gate
60de027 baseline 46138970449 and performance 46138970456 both passed. Legacy peek, multi and pointer peek now share ProcessSession with SBP/2 via an explicitly borrowed dispatcher lock; session never unlocks a borrowed lock. Preserve wire, Legacy heap main guard, read order, chunk limits and no-ACK writes. Added independent workflow using pinned unchanged ACNH 2026 DLL and actual C response encoder for TCP loopback fixtures, plus V2.5 and RC2 controls. Synthetic only; no actual Switch, no 2021 or Pokemon DLL coverage yet. Legacy global write/freeze and standalone pointer handle paths remain pending. Production SDK untouched. New CI required.

## Unified firmware — mutation and freeze cycle core
f6c8613 performance 46139195499 and original DLL native wire 46139195540 passed; baseline 46139195468 at submission had six successful jobs including candidate firmware, SDK package still in progress. Legacy Poke/PokeMain/PokeAbsolute and PointerPoke resolve and write through one borrowed-lock ProcessSession; SBP/2 uses the same checked write callback. Standalone pointer traversal migrated, pointerRelative heap metadata query retained. No ACK changes; fail closed on overflow, zero root or PID change. Freeze worker now shares request-local handle and portable cycle; preserves 255 slots, order, title, heap-relative offsets, pause/grace/rate, continue on individual write failure. Direct linear clear, portable map/cycle tests. Per-write PID verification may increase cost; no merge/coalescing or real performance claim. No new SBP/2 freeze capability or production SDK change. Native old-DLL gate is synthetic C encoder/TCP only; real writes, freeze, 2021 and Pokemon DLL compatibility pending. New CI required.

## Unified firmware — freeze count and batch feasibility / screenshot capture
5d41308 original DLL 46139350242 passed, candidate firmware job passed in 46139350229; Windows SDK and performance jobs were still running at inspection. Added cached active count, bounded occupied-slot traversal and direct clear/free consistency; no change to slot allocation order, freeze rate, PID checks or production write sequence. Portable contiguous batch estimator: synthetic 255 x 4 KiB, 64 KiB cap predicts 16 groups vs 255 writes; not real ACNH fixture or measured timing. Legacy write coalescing deliberately disabled pending partial-failure and hardware semantics. Added shared screenshot capture helper; Legacy raw/empty and SBP/2 JPEG validation remain separate. HID lifecycle integration deferred. No production DLL, protocol, main or upstream changes. New CI required.

## Unified firmware — freeze experimental executor and HID primitives
14abab8 original DLL 46139479256 passed, platform firmware job passed; remaining Windows jobs pending at inspection. Added shared batch grouping and experimental executor with bounded caller-owned scratch, strict slot order, stop-on-uncertain-write and no replay. Host fixture compares final bytes across 255 individual and 16 grouped callbacks and injects partial failure and stop. Production freeze remains unbatched. Added shared HID native device template, allocation and state submission helpers with original per-mode colors/type, no lifecycle or protocol changes. HID race and lifecycle unification still pending. No production SDK, main or upstream changes. New CI required; no measured device speedup.

## Unified firmware — freeze opt-in/metrics and HDLS lifecycle
71a5ffd baseline 46139614646, performance 46139614636, original DLL 46139614928 all passed. Added cumulative FreezeWorkerStats with local diagnostic output only, explicit default-off configure freezeBatchExperimental, fault latch and pause after allocation/uncertain write, freezeClear required to reset. No protocol reply changes; no production island validation. Shared staged HidNativeLease open/close, partial cleanup, no release of driver-owned memory on failure, separate Legacy/Binary ownership and Legacy per-call lifecycle mutex. Added runtime shutdown cleanup. Touch/key generation and controller-type transition concurrency remain pending. No production DLL or main changes. New CI required.

## Unified firmware — scratch reuse, HID fault injection and buffered Legacy TCP
c8b4aee original DLL 46140068197 and performance 46140068209 passed; baseline 46140068198 six jobs passed including actual firmware build, package job pending at inspection. Reuse one lazy 64 KiB experimental freeze scratch across cycles; release on disable/clear/fault/runtime stop. Added actual hid_native.h mock failure tests and preserve fault latch on repeated close. Legacy TCP now reads 4096-byte chunks, retains per-connection tails and services buffered commands even without new poll events; unchanged CRLF/LF, line limit, one command per poll round and configured sleep. Added portable parser tests; socket and physical performance evidence pending. No production SDK, main or upstream changes. New CI required.

## Unified firmware — actual native TCP loopback and pacing study
2f7f571 original DLL 46140233865 and performance 46140233886 passed; baseline 46140233896 six successful jobs including platform firmware, packaging pending at inspection. Extracted actual buffered TCP reader into shared C source; added receive calls/bytes/line/failure counters and Linux IPv4 socket benchmark using bytewise control, exact data validation, client isolation, incomplete EOF and invalid payload. Pacing sweep 50/5/0 ms uses a synthetic server response; no device claim. Default 50 ms and USB timing unchanged. No production SDK, main or upstream changes. New CI required.

## Unified firmware — native TCP measured evidence and event scheduler
7ab40ce performance 46140403169 and original DLL 46140403213 passed; baseline 46140403146 queued at inspection. Linux job 140964833133 / artifact 15261174055: 34 B bytewise/buffered mean RTT 56.498/26.000 us, recv calls 3400/100 per 100; 8194 B 7387.672/34.030 us, calls 819400/300 per 100; 50/5/0 ms buffered pacing 20.926/206.515/35440.825 commands/s (21 samples each). Actual host sockets and C reader, synthetic responses, hardware_verified=false. Added opt-in wifi-event boot mode: default pacing 0 only in this mode, configure override preserved, per-client partial buffers, bounded nonblocking receive step, five-second idle partial timeout, one command per client per round. Existing wifi/usb unchanged. Host event-step tests added. Synchronous response and dispatch still limit isolation; no physical claims. No production DLL, main or upstream changes. New CI required.

## Unified firmware — direct original assembly to production C TCP loop
7366960 performance 46140591104 and original DLL 46140591085 passed, baseline 46140591078 six jobs passed with package job pending at inspection. Added host harness compiling actual transport_tcp.c, reader, wire and response; substitute only host clock/listener and synthetic command response backend. Exact sequence validates 700 commands per assembly/mode (20 warmups + 50 iterations per scenario), 3 actual assemblies and wifi 50 ms / wifi-event 0 ms. C# benchmark preserves original fixture test, produces two new reports with SHA256 and latency percentiles. No production DLL or firmware changes; synthetic reads only, not hardware or full ACNH dispatch. New CI required.

## Unified firmware — original DLL mutation wire gate
28d5d39 baseline 46140728166 and performance 46140728137 passed; direct DLL job 46140728160 still running, C host service compiled, full reports not yet available. Extended native loopback with 20 untimed commands per assembly/mode: actual DLL WriteBytesMainAsync, 4 KiB exact readback; SendAsync original freeze/HID commands, actual FreezeMap and freezeCount raw response, final DLL read barrier; command registry verifies no ACK classification. Synthetic memory and HID, not production dispatch or hardware. Report mutation section separate from read performance. No production DLL, firmware, main or upstream changes. New CI required.

## Unified firmware — server NODELAY and final LF coalescing
9c31868 baseline 46141064364 and performance 46141064368 passed; original DLL 46141064415 pending at inspection. Added independently opt-in wifi-event-nodelay, wifi-event-coalesce and wifi-event-fast, preserving baseline wifi and event control. Coalesce final HEX/LF in a single bounded 8193-byte buffer and small text <=256 B; binary and empty responses preserved. Host regression covers chunk boundaries, case, count/empty/USB and sink failure. Extend original DLL native service to all 5 profiles; report actual flag settings. No production DLL/main/upstream changes. Root cause of ~41 ms remains a hypothesis until controlled A/B results; hardware_verified=false.

## Unified firmware — Legacy fast stress and opt-in package
355a63a baseline 46141251477, performance 46141251504, direct DLL 46141251414 all passed; artifact 15262015386. Original ACNH DLL mean 8 B wifi/event/fast 50.160616/40.998996/0.050952 ms; 16 KiB 200.617624/164.017608/33.674780 ms. 105 read rows and 300 mutation commands passed, hardware_verified=false. Added independent platform-fast install candidate, identical NSP and explicit config, no release/default change. Linux production TCP loop stress targets 1,000,000 checked commands across 8 clients, partial timeout/isolation, invalid frames, reconnect, slot cap. Added physical ACNH acceptance checklist; not run on hardware. New CI required; no production C firmware or DLL change.

## Merge V2.6 to main and reviewed branch cleanup
User requested merge and cleanup. 26cb51f baseline 46141812730 and million-command stress 46141812727 passed; stress 1,000,000 verified / 8 clients / 8.745064 s / 114350.22 commands/s, partial timeout/invalid frames/reconnect/16-slot cap passed; Fast artifact 15261753980 and standard artifact 15262615302 verified same NSP. Latest original DLL rerun 46141812706 still running at merge inspection; preceding production-identical 355a63a five-mode 46141251414 passed. PR #13 merged at 0e253e6688e4a7deeb4064a0bf56d0d6326d6e56, PR #7 merged at 09b7f9aa79cce860067cf2e5736e70a22ce4b891. PR #11 retargeted to main to retain independent research. Reviewed exact-head cleanup of three ancestor branches only; seven divergent branches retained (independent RC4/2.5.2, ACNH and DebugHandle work). hardware_verified=false; no release, default mode or upstream mutation. Cleanup workflow and post-merge CI pending.

## C# SDK variants
Imported exact RC3 ad548168 and RC4 37caff25 src/test/solution/license snapshots under sdk-variants, preserving Modern V2.6 and unified C firmware. Independent four-profile CI; separate package IDs and artifact folders, same CLR identity. No publication or hardware claim. Original branch non-C# work retained.

## RC3/RC4 C core reconciliation
Audited identical historical C trees; existing planner/pool/TCP reader supersede older modules. Migrated checked decimal/hex/signed/payload parsing and bounded heap arrays for Legacy multi-read; restored per-read active PID guard and one-session pointerRelative, ported historical native access tests against production unified session/backend with fake libnx boundary. No SBP/2 read-policy changes, no old firmware tree import. CI pending, hardware_verified=false. Historical branches remain until remaining non-C# evidence reviewed.

## RC3/RC4 reconciliation CI follow-up
2d60519 baseline (both), performance (both), API compatibility and runtime soak passed; RC2 staging failed on stale tcp_no_delay key, ACNH candidate/v25 direct source compile failed on missing RegionScreenshotComparer (bundled passed). Updated evidence validation to explicitly require client/server NODELAY and non-native/non-coalesced loopback. Preserve Modern/V25 ACNH negative diagnostics as manual workflow; add actual RC4 legacy original consumer source and binary replacement gates using imported source. Freeze worker now stops on active PID change as in RC3, retains per-write guard and experimental batching. New four-SDK fast production TCP host wire test (28 read rows + 80 mutation commands), synthetic backend not hardware. New CI pending.

## Final RC3/RC4 reconciliation acceptance and merge
All 12 ae9bb15 CI runs passed. Exact-head variant wire 46144145450 artifact 15262288471 and PR wire 46144150922 artifact 15263250537 verified 28 rows and 80 mutation commands, production C TCP loop with synthetic backend. RC4 original consumer 46144150908 passed on Windows/Linux including unchanged source build and original compiled app/test IL with candidate dependency closure (not bare DLL-only dependency compatibility). RC2 review-only staging 46144150907 passed, artifact 15263117346. PR #15 merged into main at ed73f3a5660b2d9135bd7a488782507653f023f2. Cleanup reviewed exact heads of merged SDK/C reconciliation branches; archive RC3 and RC4 complete historical tips under refs/tags/archive/legacy-v252-rc3-ad548168 and refs/tags/archive/acnh-rc4-37caff25 before atomic branch deletion. Independent research/docs/tag CI branches remain. No hardware verification or Release publication. Cleanup pending.

## Legacy USB pacing candidate
Main 7260d16 five CI runs passed, RC3/RC4 branch archive tags verified at original SHAs and four integration/history branches absent. Started opt-in Legacy usb-fast profile; 50 ms default pacing removed only for opt-in, 1 ms idle zero-read backoff, separate portable USB frame IO preserving header/payload boundaries and terminal fault on short or malformed transfers, no automatic replay or coalescing. Baseline tests 100k synthetic verified transfers per profile plus zero/short/invalid frame/no-ACK cases; separate candidate installer same NSP as platform. Physical USB, freeze timing and ACNH airport tests remain pending. No production SDK edits or SBP/2 changes.

## Legacy USB native variant gate
954dabe performance 46146178342 passed; baseline 46146178308 firmware/protocol/SDK builds passed, package job still running at inspection. 100k each usb/usb-fast verified, 200k read and write callbacks per mode, scheduled sleep 5e12 ns/0 (not elapsed), USB fast artifact 15263965985. Added isolated four-SDK host benchmark using production LegacyUsbIo and ResponseSink via synthetic P/Invoke endpoint, 64 planned rows per SDK, 8 mutation combinations, 0/1 ms SDK delay and 64/4096 endpoint fragments. Firmware sleep is counted only, no hardware throughput claim. Main unchanged; new CI pending.

## USB native cross-SDK results and allocation follow-up
b773a2c CI 46146422384 all four profiles passed (256 rows, 10240 reads including warmups, 32 mutation profiles). USB-fast simulated 4096-fragment 4 KiB mean us with 1/0 ms SDK wait: Modern 1071.5375/2.6625, RC3 1071.19375/5.228125, RC4 Legacy 1093.4375/2.06875, RC4 diagnostic 1084.5875/2.184375. 64 KiB skip wait 64/4096 fragment: Modern 83.178125/25.60625, RC3 118.15/66.94375, RC4 Legacy 60.990625/17.003125, RC4 diagnostic 98.9375/18.390625 us. Bridge allocates/copies per fragment, so not pure SDK or physical throughput. Ported existing RC3 reusable header/delegate/timestamp and staged raw read patterns to Modern with early typed and raw length bounds, added failure tests, and separate copy/direct test-only endpoint reports with process allocation counters. Default SDK pacing unchanged, no RC3/RC4 or C firmware edits. New CI pending; main not merged.

## USB paired benchmark repair and worker audit
04c05be 13/15 CI runs passed; paired USB 46146610945 and 46146615377 failed all four profiles with CS0136 test-only variable n collision at Program.cs:101. Renamed locals; build once and run both endpoint modes with same DLL, strict validator for 128 rows per SDK, SHA, exact coverage, call counts and finite allocations/latency. No production changes. Existing packaged Modern USB worker results from 46146615435: 4 KiB, zero SDK delay, 1/8 concurrent Linux threadpool 33579.94/42670.93 and dedicated 25317.46/56830.80 ops/s; Windows threadpool 37785.98/43754.70 and dedicated 16345.92/62126.87. Single-request throughput lower; concurrent gains synthetic only. Keep RC3/RC4 default worker model unchanged pending cross-SDK experiments. No physical USB or main merge. Latest CI pending.

## Cross SDK USB worker opt-in
00985bb USB pair CI 46147074757 and performance 46147074789 passed; base 46147074793 firmware passed, Windows/packaging pending at inspection. 512 rows / 20480 reads, exact DLLs. Fast 64 KiB/4096 fragments/skip wait copy/direct allocations Modern 132056/66104 B, other variants 132120/66168 B; copy/direct mean us Modern 87.51875/63.10625, RC3 24.66875/35.040625, RC4 Legacy 23.675/29.615625, RC4 Modern 28.834375/14.709375. Fixture allocation reduction, not production driver change. Ported optional bounded Worker to RC3/RC4, original constructors unchanged, modern ThreadPool session generation guard, copied worker fault/cancel/queue tests plus stale queued write after reconnect, linked ACNH Legacy suite. 8-job synthetic worker benchmark, no default change or hardware claim. New CI pending; main unchanged.
