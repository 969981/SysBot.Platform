# Changelog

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
