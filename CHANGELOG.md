# Changelog

## V2.5.2-RC3 — 2.5.2-rc.3 (2026-11-28)

RC3-001/002: USB queued operations capture session generation and validate under endpoint lock. RC3-003: public raw command snapshots before validation; private typed encoders avoid a redundant copy; legacy async mutation data snapshotted. RC3-004/005: memory/pointer handlers use one PID/debug handle with checked address arithmetic; freeze worker uses explicit observed PID. RC3-008: production memory/pointer handlers execute against fake libnx process/handle/IO in three firmware variants. No ACK or automatic replay; public CLR signatures, default pacing and wire protocol unchanged. Final exact CI, downstream and hardware acceptance pending. USB blocking driver cancellation and strict parameter parser are not included.

[RC3 guide](docs/development/V2.5.2-RC3.md).

## V2.5.2-RC2 — 2.5.2-rc.2 (2026-11-28)

- CS-001/002: correct final legacy TCP chunk and validate destination before sending. Boundary matrix uses independent expected addresses/lengths and verifies every byte.
- CS-003/004: pin commands and whole chunked reads/writes to a socket generation, serialize lifecycle, abort active old sockets without replay, reject queued mutations after reconnect, isolate transport fault state.
- CS-008: common ABBA harness adds legacy 5000/8193-byte reads at 448-byte chunks; candidate full harness adds 4096-byte opt-in, 1000 samples. Explicit zero pacing only in benchmark, not production.
- Retain wire protocol 1, getVersion 2.5, AssemblyVersion 1.0.0.0 and default pacing; new exact RC2 artifacts require all eight CI plus downstream/hardware acceptance. No formal release. [RC2 guide](docs/development/V2.5.2-RC2.md).

## V2.5.2-RC1 — 2.5.2-rc.1 (2026-11-28)

- PERF-01–34: buffered TCP, bounded read context, optional adjacent merge and larger reads, USB buffer reuse, NEON/runtime HEX, low-allocation commands and small-frame fast path; legacy protocol/CLR identity retained.
- c28260e 7/7 CI, 1000-sample ABBA shows improved five priority TCP scenarios; some USB/isolated pointer encoding metrics remain mixed. No physical certification.
- Candidate SDK/CLI and Legacy/Fast Core/Merge firmware packaging and exact-SHA qualification; no public release. See [RC1 guide](docs/development/V2.5.2-RC1.md).

## V2.5 — 2.5.0-preview.1 (2026-11-28)

- 统一 Koi 派生固件：55 个命令，独立 TCP/USB transport、公共 registry/dispatcher、9 domain/4 backend、Runtime Core 与 ResponseSink。
- 修复候选 USB BuildID、freezeCount、game icon 响应；保留旧 wire version 2.5 和 protocol 1；无 ACK 写入语义不变。
- 统一 SDK 事务与 framing，新增强类型 SwitchClient、显式 profile、USB endpoint 模拟测试，恢复旧 protected CLR overload。
- 增加固件安装/源码/调试包、SDK NuGet、只读 CLI、Docker 可选构建目标和每日上游快照同步。
- 包版本统一为 2.5.0-preview.1，保留 CLR AssemblyVersion 1.0.0.0；候选固件 manifest 与预览发布门禁核对版本。
- 基线 CI 和 Docker CI 已通过功能提交 fec33f0；本次版本提交需重新验收。未完成实机认证，不是正式发布。

详细变更、上游来源、兼容性与未闭合事项：[V2.5 技术说明](docs/development/V2.5.md)。

## RC3 follow-up — strict memory arguments and USB full transaction coverage

Baseline 5ca30b11227278207ee31461b6b525a4d97c9c42 passed all eight CI runs (PR benchmark attempt 2 after the pinned v2.5.1 SafeWaitHandle failure). RC3-006: memory/pointer handlers use complete bounded numeric tokens, signed pointer displacements, validated legacy hex/decimal-pair payloads including odd leading digit; malformed read emits empty response, malformed write performs no attach/IO and sends no ACK. Other domains' legacy parsers (including freeze/config/HID) are unchanged and remain a follow-up scope. Host tests cover uint64/int64 boundaries, malformed input before attach, and exact decimal/odd HEX payload bytes. RC3-007: typed USB variable/fixed bounds enforced at response header; public legacy ReadRaw length remains a hint. Cancellable queued requests poll the existing monitor in 25ms intervals; cancel after request header or payload quarantines session, cancellable write pacing retains default delay. Existing driver calls remain synchronous and cannot be interrupted until returning or their existing timeout. RC3-009: complete SDK USB mock endpoint benchmarks use independent commands and frame headers, 512-byte fragmentation, verify every reply and transaction count; 5 additional common cases (344/448/65536 bytes, multi64, pointer32), 5 additional candidate opt-in no-read-delay cases. Common 42, full candidate 51 cases. No actual device throughput claims. New exact SHA CI required; no changes to formal release, upstream snapshots, wire protocol, public CLR signatures or production pacing defaults.
