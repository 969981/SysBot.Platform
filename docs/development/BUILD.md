# 开发与构建指南

## SDK
安装 .NET 10 SDK。仓库根目录：
```sh
dotnet restore SysBot.Platform.slnx
dotnet build SysBot.Platform.slnx -c Release --no-restore
dotnet test SysBot.Platform.slnx -c Release --no-build --logger "trx"
```
SDK 仍使用 net10.0、NLog 5.4.0、LibUsbDotNet 2.2.75；测试使用原 NUnit 依赖。两个 TCP 测试文件迁移时仅去除 HOME 业务依赖、改命名空间、使用 synthetic identity fixture，保留断言与测试流程。HOME DeviceExecutor 专用兼容测试留在下游。缺少旧 UI PNG，原 resx 未引用它，后续核查资源用途并按原哈希补齐。

## 固件
安装 devkitPro/devkitA64/libnx，设置 DEVKITPRO。分别执行：
```sh
make -C firmware/upstream/sys-botbase
make -C firmware/upstream/usb-botbase
```
CI 使用 devkitPro 官方 devkita64 容器执行两个独立 job。容器固定已验收的 digest：`devkitpro/devkita64@sha256:1fc388c3a0d34bd2045a6dadcb1020e069d5f876a187fd705de14b4440c00282`。CI 输出镜像 ID。原始 Makefile 不改动。检查 .nsp/.nso/.npdm/.elf 产物；编译成功不代表可在所有系统版本运行。

## 验收
PR 工作流 baseline-acceptance.yml 包含 SDK Windows/Linux、两套固件构建及协议清单验证；任何失败应排查真实原因，不得降低安全校验或跳过测试。硬件操作与下游仓库构建不在本次公开 CI 执行范围内。实机 USB/TCP 兼容性仍待验证。先读 AGENTS.md，再读协议审计和路线图。

## 发布
尚未发布任何可用固件或 NuGet；三套构建都成功、协议回归全部通过才可认为基础编译验收通过。后续再迁移真实设备兼容测试、完整错误规范及统一固件。

参见 [统一通讯层与协议开发](TRANSPORT.md) 了解新接口与测试。

## Unified candidate
Run `make -C firmware/botbase` with the same pinned devkitA64 environment. Candidate CI also compiles portable wire/tokenizer tests using host cc. The three firmware builds are independent. See [FIRMWARE.md](FIRMWARE.md).

## Firmware artifacts
After each successful firmware build, scripts/package_firmware.py validates and creates mode-specific Atmosphere install ZIPs plus debug/source ZIP and checksums. CI uploads per-target artifacts (14 days). See [PACKAGING.md](PACKAGING.md). No automatic formal release.

## SDK packages and CLI
See [RELEASE.md](RELEASE.md); CI packs SDK/tool from versions.json and verifies a local consumer and installed CLI. No automatic NuGet publication.

## Docker 本地构建
参见 [DOCKER.md](DOCKER.md)：Windows PowerShell 7 或 Docker CLI 可选择固件、DLL、NuGet、CLI、文档及测试，输出到本地，不自动公开发布。
