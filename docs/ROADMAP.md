# 开发路线图

当前阶段：项目初始化。双固件与 SDK 文本快照、53 条命令静态审计、测试迁移及统一 CI 定义已建立；原始图片、完整错误语义、编译结果与实机验收待闭合。

| ID | 任务 | 优先级 | 验收条件 |
| --- | --- | --- | --- |
| PLATFORM-001 | 仓库与 AGENTS.md | P0 | 根目录规范提交 |
| PLATFORM-002 | 双固件源代码导入 | P0 | 固定 SHA、许可证、完整性与导入记录 |
| PLATFORM-003 | SDK 定向导出 | P0 | 仅批准的通用文件，保留 API，核查许可证 |
| PLATFORM-004 | 构建基线 | P0 | .NET 10 与 devkitPro/libnx 独立编译 |
| PLATFORM-005 | 原生命令清单 | P0 | 50 TCP、53 Koi 分派器名称 |
| PLATFORM-006 | 逐条协议语义审计 | P0 | TCP/USB 各自参数、响应、错误与字节序 |
| PLATFORM-007 | 迁移协议回归测试 | P0 | 不降低既有安全验证 |
| PLATFORM-008 | 双端 CI | P0 | 可复现构建，日志及测试证据 |
| PLATFORM-009 | 下游兼容验收 | P0 | HOME 与 ACNH 按独立授权进行 |
| PLATFORM-010 | 完整双语协议文档 | P1 | 机器可读 schema、测试向量、生成文档 |
| PLATFORM-011 | TCP/USB 可靠性统一 | P1 | 事务锁、分帧、取消、超时、状态 |
| PLATFORM-012 | 补齐缺失命令 | P1 | 强类型接口与 profile |
| PLATFORM-013 | Mock Server | P1 | 异常和并发协议测试 |
| PLATFORM-014 | 统一固件 | P1 | 与原版分别对照，实机验收 |
| PLATFORM-015 | 独立发布 | P1 | NuGet、固件、协议、文档与校验和 |
| PLATFORM-016 | CLI 与扩展 | P2 | 独立测试、能力声明、可控权限 |

禁止将静态命令匹配视为实机支持。先保留原版，再分阶段重构。版本独立，增强协议不破坏原版。

## 本次开发状态

- PLATFORM-003：50/51 SDK 文件已按 blob SHA 验证；PNG 补齐与完整授权审计待办。
- PLATFORM-006：53 条正常路径协议静态审计完成，USB 异常与类型宽度待验证。
- PLATFORM-007：迁移两份 TCP 回归测试，未删除断言；HOME 专用测试保留于下游。
- PLATFORM-004 / 008：建立 solution 与统一 CI，结果以 Actions 实际状态为准。

## Phase 2 — 统一通讯层与协议
PR #1 已合并。TRANSPORT-001/004/005/006/007/008：已实现首版；002/003/009/010/011/012：已有 adapter、事务复用、生命周期修复、显式 profile 和帧级测试，完整抽象/生命周期/实机仍待完善。PROTOCOL-005/006/007/008：新增编码、配置、生成器和文档；001–004：静态规范和样例已扩展，完整参数、错误契约、强类型响应与全量测试向量待闭合。CI 结果以实际 Job 为准。

## Phase 2 continuation
- Typed response codec and SwitchClient domain facade implemented; all 53 command names represented by typed methods/encoder paths, with profile-specific refusals.
- USB driver separated behind injectable endpoint; scripted full transaction simulator and integration tests added.
- Physical device verification, complete error contracts and lifecycle races remain open.
- Latest commit requires CI acceptance; no automatic merge.

## Phase 3 — Unified firmware candidate
PR #2 merged at 07b45e05758a41074c0d593b6d6f08b33dc8a59a. FIRMWARE-001–009/011–014 first implementation: candidate snapshot, shared dispatcher entry, TCP/USB modules, portable wire codec, three USB response fixes, bounded framing, explicit extension discovery and portable tests. FIRMWARE-005/010/013 remain partial: common response abstraction and generic errors are not fully migrated, hardware compatibility not verified. FIRMWARE-015 remains open. CI has six jobs; no release or hardware claim.

## Phase 3 continuation — 公共 C 模块
首版拆分已实现：55 命令注册表、9 domain、4 backend、统一响应及宿主机分派测试。保留 main.c 运行时及业务线程，后续继续 worker 生命周期、错误协议和实机验收。CI 以最新提交为准。

## Phase 4 — Runtime and ResponseSink
PR #3 已合并 main 17658a2；新分支 feat/runtime-response-sink 实现 Runtime Core、Freeze/HID worker 独立文件、线程部分启动失败回收、显式响应 sink 和 DebugHandle 清理。共享 HID 状态、真实设备生命周期与增强错误协议尚未闭合，须重新 CI 验收。

## Phase 5 — Candidate packaging
PR #4 Runtime baseline 6/6 in both CI runs. Added three firmware artifact bundles with five selectable install ZIPs, corresponding sources/debug symbols, SHA256 and manifest, and package tests. Latest packaging CI still needs acceptance. Hardware, full HID races, formal Release and NuGet pending.

## Phase 6 — SDK and preview release
PR #4 merged. Added SDK/CLI package metadata, independent version manifest, read-only diagnostic tool, package consumer/loopback tests, and manual preview draft workflow. CI and release workflow require separate acceptance; stable release, hardware and redistribution review pending.
