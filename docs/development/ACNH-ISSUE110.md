# ACNH Issue #110 compatibility research

Fixed RC3 production baseline 03d1b9cff2a71d2130c24cb762ef01b9ad833497; research branch from ad5481683ad3cdc7ea2c203926916f766688f162. No SDK or firmware production code changes. No merge or publication.

## Evidence

Upstream [Issue #110](https://github.com/olliz0r/sys-botbase/issues/110), [v2.41...v2.5](https://github.com/olliz0r/sys-botbase/compare/v2.41...v2.5), v2.41 1e1d61f15f1c104165bad2848d294d90ee8c2ce6. 8af8edd checks readMem errors; 31367da emits LF on failed read; dd821e4 returns zero on pointer error; 523cd11 handles metadata failure. V2.41 ignored read result and emitted buffer; V2.5 may emit partial HEX then LF. RC3 buffers before sending, emits LF on read failure, consumes a complete short LF frame without desynchronizing TCP; missing LF/EOF/timeout remain fail-closed. No fabricated successful data.

Public ACNHOrders pinned 11b61e8868752ba8fbd990837f90dd72104d1045 and deps/SysBot.Base.dll Git blob f8847c1a0d7f343fb03b427f6b0520401a1dbb7c. DodoPositionHelper.GetOverworldState(long[], token) resolves PointerAll and calls absolute read at coord+0x20 without a zero guard. Zero pointer can cause read at 0x20; hypothesized, not proven to be the original incident. Public DLL is current repository fixture, not proven identical to original issue reporter's DLL.

## Tasks

- ACNH-001 static audit complete, exact incident cause not yet proven.
- ACNH-002/005: identical actual DLL loopback fixtures valid, LF-only, partial HEX + LF, invalid HEX. Log actual exception/return and assembly hash; no assertion that old DLL must fail in one particular way. Candidate targeted regression verifies clean LF boundary and subsequent read; existing tests cover missing LF, EOF, timeout, cancellation.
- ACNH-003: zero pointer then valid pointer fixture, no dereference of zero. Actual game loading remains unverified.
- ACNH-004: actual public DLL binary probe pending CI, not equivalent to private downstream or issue reporter DLL.
- ACNH-006: proposed bounded read-only re-sampling of fresh pointer; only known complete short frames and zero pointer retryable. Do not treat unknown as loading/overworld, do not retry malformed/ambiguous frames, no mutation replay. Application recovery stays downstream.
- ACNH-007: private downstream integration separate; no private code/logs in this public repository.
- ACNH-008: real airport cycles require device authorization and exact game/firmware identities; not performed.

No production safety regression. All tests offline loopback, synthetic addresses and payloads only.

## Follow-up: V2.5.1 versus RC3, 2026-11-28

Run [46123436114](https://github.com/969981/SysBot.Platform/actions/runs/46123436114) succeeded: 180 regression tests, exact public ACNH DLL SHA256 A76F030516F002E6544079BC6DDCD6D4AC4FA836BF6A27619DEC6ADB0F1631E5. Valid control returned 666606C0 for both old and candidate. LF-only, partial HEX and invalid HEX all reproduced the exact ArgumentOutOfRangeException parameter _0 in the old DLL, including Decoder.DecodeTuple stack. Candidate classified all as InvalidDataException; LF-only/partial frame explicitly consumed with synchronized TCP. This proves the failure mechanism in loopback, not the original device's root pointer cause.

Pinned V2.5.1 5d330cbe85216f04d1fb7389e5f10aacf7240810 already contains the identical complete-short-frame detection and EarlyLfShortFrame_IsConsumedAndNextCommandRemainsSynchronized regression, so the SDK fix is not RC3-exclusive. This follow-up adds actual baseline DLL to the three-way fixture, building both SDK versions from exact commits; pending CI. A drop-in replacement still reports read failure to the application, and does not repair zero pointer dereference or DodoRestoreLoop handling. Original ACNH app references NLog 4.7.6, our SDK NLog 5.4.0 and LibUsbDotNet 2.2.75; application runtime dependency resolution must be checked separately. No production changes, private CI or hardware execution.
