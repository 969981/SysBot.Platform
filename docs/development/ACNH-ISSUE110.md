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
