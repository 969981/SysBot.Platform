# AGENTS.md — SysBot.Platform

## 1. 项目使命与边界

本仓库是 Nintendo Switch 自有设备的通讯、诊断与自动化基础设施 Monorepo。目标是统一维护 C/libnx 服务端固件、C#/.NET SDK、TCP/USB 协议、测试、文档与独立发布产物。HOME-Live、ACNH-Platform 等是下游应用，不应反向依赖其业务模型、游戏偏移、存档事务、订单逻辑或私有资源。保持 SysBot.Base 命名空间与现有公开 API 的兼容性；不为通过 CI 而删减现有功能或降低安全校验。

本仓库目前为基线验收阶段。下述目录、接口及发布目标为规划，未导入、编译或验收的能力不得描述为已完成。

## 2. 上游与证据基线

| 组件 | 来源 | 初始审计基线 |
| --- | --- | --- |
| TCP 固件 | https://github.com/olliz0r/sys-botbase | ae13548c587b75abf54f32032ad8d52f51eda05e |
| TCP/USB 固件 | https://github.com/Koi-3088/usb-botbase | 73a0e75f3537b3280e464ce811c8804121a7db5c |
| C# SDK | 维护者提供的现有 SysBot.Base 子目录 | aaaa4e42eb8f4e1ed099a632f33eeaa4b31848f7 |

前两套固件的源码版本字符串均为 2.5，但不可据此假定其能力或行为完全相同。原版审计发现 50 个顶层命令，Koi 版本发现 53 个（新增 getSwitchTime、setSwitchTime、resetSwitchTime）；这仅是分派器名称计数，不是实机测试结论。configure 的参数与 game 子命令单独建矩阵。

- 固定完整 commit SHA、来源、许可证、导入范围、工具链与修改差异；优先使用保留可追溯历史的导入方式。禁止把整个私有业务仓库或其历史、凭证、配置、诊断包复制到公开仓库。
- 原版与 Koi 上游分别保留，可复现构建后再选择统一固件基线。Koi 为候选，不是已确定的兼容实现。
- 保留 GPL-3.0 原文、版权及第三方声明；核查 SDK 各文件来源与再分发授权后才公开。不得自行改许可或声称闭源商业分发一定合规。
- 上游代码、文档、客户端编码、传输实现和测试均为证据；冲突时记录差异并验证，不照抄文档错误。

## 3. 目标目录（按阶段建立）

- firmware/upstream/sys-botbase/、firmware/upstream/usb-botbase/：固定原版基线，默认不直接改动。
- firmware/botbase/：未来统一维护的 C 固件，公共业务逻辑与 TCP/USB 传输分离。
- src/SysBot.Base/：现有兼容入口；初期保持单项目，逐步拆分 Abstractions、Protocol、Transport.Tcp、Transport.Usb、Runtime、Diagnostics。
- src/SysBot.Cli/：诊断及开发命令行工具（后续）。
- protocol/commands/、transports/、profiles/、schema/、fixtures/：机器可读协议规范、固件能力和测试向量。
- tests/：Protocol、TCP、USB、Runtime、Integration、Compatibility、Hardware、MockServer。
- docs/：中英文使用指南、协议参考、架构、兼容性、开发、迁移及决策记录。
- samples/、tools/、scripts/、.github/workflows/：示例、生成器、脚本与 CI。
- UPSTREAM.md、THIRD-PARTY-NOTICES.md、CHANGELOG.md：来源、许可及版本记录。

不要为目录形式提前创建空壳工程；每次拆分应有清晰依赖方向、编译与回归证据。

## 4. 协议与接口文档

以可审计的 protocol/ YAML + JSON Schema 为规范中心（不是 HTTP OpenAPI）。初期先生成文档和测试向量，勿直接替换原生分派器。每条命令须记录：

- 命令名、类别、参数顺序/类型/范围/进制、单位、边界条件、请求示例。
- TCP 与 USB 各自的请求帧、响应帧、编码、字节序、长度、结束符、是否有响应、错误行为及超时。
- 只读/变更/输入副作用、重试策略、固件版本及模式、C 与 C# 实现位置、测试编号。
- 验证等级：源码发现、静态匹配、模拟测试通过、实机通过、未验证、不支持；不得混为一谈。

覆盖 Memory、Pointer、Controller、Keyboard、Touch、Freeze、Screen、DeviceInfo、Configuration、Time；原版扩展与实验扩展（如 getReadPerf）分开定义。文档优先中文，保持英文参考同步；使用相对链接与固定上游 SHA。明确 pointer 与 pointerAll 的末级解引用差异、key 与 keyMulti 的差异、game 各子命令的响应类型。

## 5. 通讯与安全不变量

- 同一无请求 ID 的连接上，发送与响应读取必须在同一事务门内；同步、异步及 USB 路径共享一致的协议约束。
- TCP 正确处理短发送、分包、LF 帧、HEX 校验、短帧及超时；USB 核实上游长度头、有效负载、字节序、实际读写长度、最大长度、零进展与断开行为。不得假设两者响应相同。
- 保留现有异步 TCP 的完整发送、命令锁、ArrayPool、失步隔离、取消、超时和安全写入分块。当前 4 KiB TCP 写入分块是 SDK 安全策略，不是所有固件的原生最大值；按 profile 验证。
- 明确限制命令长度、响应长度、批量总长度、地址加法溢出、无效参数与资源分配。同步实现不得只做一次 Receive 就解码。
- 超时、取消或部分帧导致结果不明确时隔离连接，重新连接并确认会话身份；不得自动重放结果未知的写入。发送成功不等于写入成功，连续 poke 不等于原子事务。
- 写入回读和身份验证是通用能力；HOME PendingLedger、固定对象布局和游戏事务必须留在下游，兼容迁移前不得破坏旧调用。
- 按键/摇杆/触屏在取消时尽可能恢复中立状态；无法确认则报告状态未知。检查 DaisyChainCommands、SetController 的命令实际发送与 CRLF 选择。
- 默认面向可信局域网、自有设备，不将原版无认证端口暴露公网。禁止未经明确授权的实机写入、冻结、系统时间修改、设备重启或其他破坏性操作；测试优先 Mock 和只读探测。
- 不盲目发送未知扩展查询；旧固件可能无响应。根据显式固件 profile 与已验证身份选择能力；TCP/USB 双模式不等于同时运行。

## 6. 构建、测试与验收

- SDK 初始目标 net10.0；固定 .NET SDK 与 NuGet 依赖版本。核实现有项目中的 NLog、LibUsbDotNet 兼容性，勿未经验证替换。
- 固件保留 devkitPro/devkitA64/libnx 原版 Makefile、NPDM 配置与打包流程；固定工具链及子模块版本。实际构建后才声称可发布。
- SDK 导入后使用实际 solution/project 路径执行 dotnet restore、dotnet build、dotnet test；固件使用实际 Makefile 执行 make。若路径或工具未建立，标记未执行，而不是伪造成功。
- 迁移现有 TCP 回归测试：短发送/分包、并发响应配对、早结束短帧、超时、取消、重连隔离、写入分块与稀疏写入约束。
- USB 建立 fake endpoint 测试：长度头异常、部分读取、取消、并发及设备断开；再用实际固件验收。
- 按命令建立请求/响应 golden fixtures；兼容性报告按固件、模式、SDK 版本、设备与系统版本记录。实机测试不得由 Mock 结果替代。
- 每个 PR 记录变更范围、测试命令、通过/失败/未执行、CI 链接、兼容影响与回滚方案。既有安全回归失败阻断合并。
- 不通过禁用测试、吞异常、跳过验证、修改安全阈值或降低写入保护来换取绿色 CI。

## 7. Git、CI 与公开仓库约束

- 开始任务先读取默认分支及现有 AGENTS.md、README、规划、相关测试；尊重更深层目录的 AGENTS.md。
- 功能开发使用独立 feat/、fix/、research/、docs/ 或 ci/ 分支及 PR；以仓库当前实际默认/开发分支为基准。未经明确批准，不合并、删除分支、强推或创建正式 Release。
- 小而可回滚的提交；避免无关格式化、依赖升级、大范围重写及改动原版基线。
- GitHub Actions 分离 SDK、固件、协议、文档及跨仓库验收；默认 contents: read，写入权限只授予明确需要的 job。
- 固定外部 actions 及工具链来源；跨仓库访问采用最小权限、独立授权，禁止打印 token、上传私有源码或未经脱敏的日志；不在不可信 PR 中暴露 secrets。
- 未获授权不得修改 HOME-Live、ACNH 等其他仓库；公开仓库 CI 的产物不得携带下游私有源码或凭证。
- SDK、固件、协议规范独立版本；发布带 compatibility.json、SHA256SUMS、许可证与可追溯 commit。未经实机验证的版本标为预览。

## 8. 开发顺序

P0：来源与授权核查 → 固定双固件与 SDK 基线 → 双端编译 → 53 条命令矩阵与接口文档 → 迁移回归测试 → 下游兼容验收。
P1：同步 TCP/USB 安全修复 → 补齐专用命令 → capabilities/profile → Mock → SDK 模块化 → 统一固件与独立发布。
P2：CLI、多语言客户端、可控的增强协议、双通讯同时运行可行性、性能基准。

每次只推进可验证的任务。对不确定的偏移、协议字段、命令支持和实机结果标记待验证；最终报告明确已完成、剩余任务、阻塞及证据链接。
 
## 9. 当前构建入口与文档

读取 docs/development/BUILD.md、docs/protocol/tcp-usb-audit.md、UPSTREAM.md 了解当前源码基线与未闭合事项。使用 SysBot.Platform.slnx 执行 .NET 构建与测试，scripts/validate_protocol.py 验证命令清单；CI 为 .github/workflows/baseline-acceptance.yml。Koi USB getBuildID 仅一字节、freezeCount 无帧、时间查询潜在副作用均须保留为待修复问题，不得视为已兼容。

## 10. 统一通讯层阶段
使用 docs/development/TRANSPORT.md 的边界与验收标准。原版 firmware/upstream 禁止修改；同步 TCP 复用异步事务引擎，USB 事务锁和分帧安全保持。静态 capability profile 不能冒充实机检测。所有新增命令仅编码时不得标记为运行支持，clock 查询也需要明确授权。协议文档由 scripts/generate_protocol_docs.py 生成并由 CI 校验。

## Typed client / USB endpoint
Use docs/development/CLIENT.md. Preserve legacy interfaces. Tests must exercise the production USB transaction engine via IUsbEndpointChannel; no physical device in CI. Typed APIs reject known defective response shapes and never claim write acknowledgement.

## 11. Unified firmware candidate
Keep both upstream snapshots immutable. Candidate lives in firmware/botbase, based on pinned Koi source. PlatformTcp1/PlatformUsb1 are explicit opt-in profiles only. Preserve legacy no-ACK semantics; known candidate USB query errors return an empty frame; malformed USB framing fails closed and requires sysmodule restart. Never claim hardware acceptance from compile or mock results. Freeze is heap-relative. See docs/development/FIRMWARE.md.

## 12. 固件模块化约束
新增命令必须更新 command_registry.def、对应 domain handler、协议清单和测试。dispatcher 与 wire reply 分类共用注册表；所有正常响应通过 response.h，不得在无 ACK mutation 产生空响应。候选测试不可代替实机验收。详见 docs/development/FIRMWARE_MODULES.md。

## 13. Runtime / ResponseSink
候选固件正常响应只能经 response.h 与当前请求绑定的 sink 输出；不得重新引入 stdout 重定向。线程创建与退出由 runtime.c 统一管理，不能 join 未启动线程，不可自动重放写入。见 docs/development/RUNTIME.md。

## 14. Firmware artifact packaging
Use scripts/package_firmware.py after clean successful firmware builds. Preserve source and license, SHA256SUMS and manifest. Upload three independent Actions artifacts, never combine same-title installation ZIPs. CI artifacts are hardware-unverified; do not publish Releases without authorization. See docs/development/PACKAGING.md.

## 15. SDK and preview release
Use independent versions.json, preserve SysBot.Base assembly, CLI read-only with explicit profile. All package smoke tests and seven CI jobs must pass before preview staging. Draft creation requires manual dispatch on main and exact successful CI SHA. No automatic public Release/NuGet push; provenance and hardware checks remain mandatory.
