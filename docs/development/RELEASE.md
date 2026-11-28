# SDK、CLI 与预览发布

## 基线
PR #4 commit 196e8c47a88a9f2099a9cda8de83d68cbbfb947b 的 Push 46102020970、PR 46102024943 均 6/6 成功，合并 main b2840da7111eded2013f15fc28be834ae3d99b0f。新工作分支 feat/sdk-release-cli。固件上游、SDK 命名空间、现有接口均不改动。

## 独立版本
versions.json 分别记录 SDK、CLI、候选固件（V2.5 均为 2.5.0-preview.1）及协议版本 1。原版及自研固件 getVersion 2.5 保持原义，不是发布包版本。SDK/CLI 项目 Version 与 versions.json 对齐；CLR AssemblyVersion 保持 1.0.0.0，以维持既有程序集身份，FileVersion 为 2.5.0.0。候选固件 manifest 记录 firmware_version，发布门禁验证一致性。预览版本仅为构建版本，硬件未认证。SDK package ID SysBot.Platform.Sdk 保持程序集 SysBot.Base；CLI package ID SysBot.Platform.Cli，.NET tool 命令 sysbot。两者目标 net10.0。暂不发布到 NuGet.org；包名可用性及 SDK 逐文件授权仍需正式发布前核查。

## 安装和诊断
下载通过七项 CI 的 sdk-cli-<sha> Artifact，解压到本地目录，核对 SHA256SUMS：
```powershell
dotnet add package SysBot.Platform.Sdk --version 2.5.0-preview.1 --source C:\Packages\SysBot
dotnet tool install SysBot.Platform.Cli --tool-path .\tools --version 2.5.0-preview.1 --add-source C:\Packages\SysBot
.\tools\sysbot profiles
.\tools\sysbot diagnose --profile PlatformTcp1 --ip 192.168.1.100 --port 6000 --timeout 5 --json
.\tools\sysbot diagnose --profile PlatformUsb1 --usb-address 1 --json
```
SDK 的第三方依赖需要本地缓存或配置 NuGet 源。USB address 为驱动枚举地址，不是 TCP 端口或序列号；具体依赖现有 LibUsbDotNet/libusbK 支持。示例地址必须替换为自有设备实际值。不要公网暴露服务。CLI 明确选择固件 profile，旧版不探测平台扩展。平台查询验证协议版本和传输模式；可选 --expected-title HEX16，身份不符即停止。默认只读，不提供任意地址读取、写入、冻结、时钟、按键或重启。诊断输出包含游戏标识和响应耗时，不含指定 IP；错误消息可能含环境信息，分享前检查。单次查询超时非完整进程时限，USB connect/driver 阻塞和 cleanup 仍依赖 SDK。退出 0 表示本次检查成功，不表示硬件认证；2 参数错误、3 连接失败、4 诊断错误、130 取消。CLI 测试包括已安装工具 loopback、旧版/平台、身份不符、参数拒绝。

## CI
baseline-acceptance.yml 新增第七个 job：打包两个 NuGet 包、对应源代码、版本、commit、license、SHA256SUMS，使用本地 SDK 包完成独立 consumer 编译，安装 CLI tool 后用 Python loopback 模拟器验证。实际 USB 测试沿用 SDK fake endpoint，不等于 CLI 实机验收。SDK/CLI Artifact 与三个固件 Artifacts 独立。

## GitHub Releases
prepare-preview-release.yml 仅允许 main workflow_dispatch；run_id 必须是当前 main 同一 SHA 的成功 push baseline CI。默认 create_draft=false，只校验四份 artifacts、对应 SHA 与内部校验清单，生成待审核 bundle。显式 create_draft=true 才创建 draft prerelease，拒绝覆盖既有 Release/tag。不会自动公开 Release 或上传 NuGet.org。正式公开前核查第三方授权、源码对应关系、版本冲突、硬件回归和发布说明。Stable 发布门禁尚未实现，不应手动将未验证版本设为 stable。

## 待办
真实 Windows USB 驱动和 HOS/Atmosphere 矩阵、HID 竞态、完整诊断超时、可选诊断报告落盘、稳定发布门禁和下游跨仓库 SDK 验收。当前未操作设备、未发布正式包。

Release staging also emits standalone SDK/CLI `.nupkg` assets and `compatibility.json`. The gate has synthetic positive and negative tests for wrong SHA/branch/event, invalid artifact checksums and missing bundles. The CLI disables inherited file logging to keep default diagnostics local to stdout/stderr; JSON may still contain device identifiers and errors.

## V2.6 RC1 candidate (branch only)
SDK, CLI and platform firmware packaging use 2.6.0-rc.1. CLR AssemblyVersion stays 1.0.0.0. Legacy getVersion/getProtocolVersion remain 2.5/1; supported_protocols separately records 1,2. Platform install archives now include wifi, usb, wifi2, usb2, dual2. Binary defaults read-only; -write/-hid suffixes are not preconfigured installers. Candidate workflow rc1-candidate.yml builds six targets (SDK DLL/NuGet/source, Windows CLI, docs, platform and two fixed legacy firmwares), validates SHA and checksums and emits review-only bundles. It does not create tags, releases or NuGet publications. Main-only draft gate remains explicit. Cross-repo, hardware and license review still required.

## V2.6 RC2 candidate
Bafdf01 host benchmark evidence run 46119475909 passed, including 42 TCP rows, 48 USB rows and 60 encoder rows across Windows/Linux. SDK/CLI/platform firmware package version advances to 2.6.0-rc.2, CLR AssemblyVersion remains 1.0.0.0; legacy wire version and modes are unchanged. The existing candidate workflow file rc1-candidate.yml and staging script stage_rc1.py retain historical filenames but now emit rc2-build-* and V2.6-RC2-review-only. The performance workflow is called as a reusable job in the same candidate run, builds and evidence pin PR head SHA, staging requires the full matching host report and includes its hash. Build artifacts may exist before evidence passes; the final review bundle cannot. No tag/release/NuGet publication; physical device, HOME-Live and license review remain outstanding. Historical ACNH direct replacement remains a diagnostic rather than a requirement to migrate old bots.

### RC2 binary identity review
1a24039 candidate run 46119917392 (12/12) produced the six review bundles, artifact 15253311064. Independent archive verification checked all outer and inner SHA256 entries and eight installation archives; SDK DLL, NuGet DLL and Windows CLI SDK DLL matched 4B17315FE7FE533A216703C5F5CDE565287481E305E1F6C16A6B8095D24D3BFE. Host benchmark DLL from same commit was separately built, hash 5F3A91307F864A572B2775C8BE956E572EA001A01ADF4A31885E5787B75BB32E. This is not evidence of changed behavior, but same commit alone is insufficient for binary-identical benchmarking. Candidate workflow now builds first, downloads the exact SDK output into TCP/encoder and USB benchmarks, then requires packaged SDK hash equality across all four jobs, NuGet and CLI before final staging. Standalone benchmarks remain available as source-build diagnostics but cannot satisfy packaged evidence gate. New CI required; no version bump or publication.
