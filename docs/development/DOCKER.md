# Docker 本地构建与发布

## 快速开始（Windows Docker Desktop / Linux containers）

安装 Docker Desktop（Linux containers）和 PowerShell 7，克隆仓库并进入根目录。无需在 Windows 安装 devkitPro 或 .NET SDK。

```powershell
& ./scripts/docker-build.ps1 -Target all
& ./scripts/docker-build.ps1 -Target platform,sdk,docs -OutputDirectory dist/my-release
& ./scripts/docker-build.ps1 -Target dll -OutputDirectory dist/my-dll
& ./scripts/docker-build.ps1 -Target latest-tcp,latest-koi -OutputDirectory dist/latest
& ./scripts/docker-build.ps1 -Target cli-win-x64 -OutputDirectory dist/windows
& ./scripts/docker-build.ps1 -Target cli-run -CliArguments profiles
```

每个目标创建独立输出目录；已有同名目录时拒绝覆盖，换一个 OutputDirectory。all 默认运行测试、三套固定/自研固件、SDK、CLI 和文档；最新上游需显式选择。可用 -SkipImageBuild 复用已有镜像。脚本使用 HEAD 已提交内容的独立临时 Git clone，不包含本地未提交改动；先提交需要构建的修改。源码只读挂载，构建不会污染宿主源码。Linux 使用 root 容器时输出文件可能属于 root。Windows 使用普通 Git checkout（非链接 worktree）；容器需要能够读取仓库及 Git 对象。

## 目标及产物

| 目标 | 本地输出 |
| --- | --- |
| legacy-tcp | 固定原版 TCP 安装 ZIP、调试/源码 ZIP、manifest、SHA256SUMS |
| legacy-koi | 固定 Koi Wi-Fi/USB 两个安装 ZIP，调试/源码及校验 |
| platform | 自研统一固件 Wi-Fi/USB 两个安装 ZIP |
| latest-tcp / latest-koi | 最新同步快照对应安装包；manifest 附真实上游 SHA |
| dll | SysBot.Base.dll、运行时依赖、SDK source ZIP |
| nuget | SDK / CLI 两个 nupkg、对应源代码 |
| sdk | dll + nuget，DLL 直接从该次 SDK 包提取并与 publish 输出比对 |
| cli | Linux 容器构建的 framework-dependent CLI |
| cli-win-x64 | Windows x64 framework-dependent CLI，运行需 .NET 10 Runtime |
| docs | 全部 Markdown、生成的命令参考、协议 JSON、SDK XML 注释导出 |
| test | SDK TRX、协议和 Python 回归 |
| cli-run | 容器内临时编译运行 CLI（默认 profiles，不生成发布目录） |

DLL/NuGet/CLI/文档目录含 commit 和版本 manifest 与 SHA256SUMS；固件沿用严格的现有打包器。SDK XML 注释只覆盖已写注释的成员，非完整 API 手册；文档生成时仅关闭缺少 XML 注释的 CS1591 提示。固件不是 Linux 可执行程序，应安装至授权 Switch；同一 Title ID 只能选一个安装包。CLI 容器默认不映射 USB、不访问设备，TCP 诊断需要用户提供明确 profile、地址及网络配置。默认本地发布，不推送 NuGet.org 或 GitHub Releases。

## Docker CLI（无需 PowerShell）

```bash
docker build --target firmware -t sysbot-platform-builder:firmware .
docker build --target sdk -t sysbot-platform-builder:sdk .
mkdir -p dist/docker
docker run --rm --mount "type=bind,source=$PWD,target=/source,readonly" --mount "type=bind,source=$PWD/dist/docker,target=/out" sysbot-platform-builder:firmware platform
docker run --rm --mount "type=bind,source=$PWD,target=/source,readonly" --mount "type=bind,source=$PWD/dist/docker,target=/out" sysbot-platform-builder:sdk sdk
docker run --rm --mount "type=bind,source=$PWD,target=/source,readonly" --mount "type=bind,source=$PWD/dist/docker,target=/out" sysbot-platform-builder:sdk docs
```

容器采用现有 CI 固定的 devkitA64 镜像 digest；.NET 镜像使用 10.0 通道，实际 SDK 版本记录在 manifest，未声称完全可复现。首次镜像构建及 NuGet restore 需要网络。Windows Docker Desktop 应切换 Linux containers。GitHub Actions 的 Docker local build acceptance 独立验证两类镜像及所有构建目标；不替代实机认证。发布正式版本仍按 [RELEASE.md](RELEASE.md)。

SDK 与 NuGet 目标额外验证本地包消费者、已安装 CLI 的模拟 loopback；test 目标独立运行 SDK、协议、固件打包和发布门禁回归。多个 Target 在 PowerShell 7 会话内用数组传递，如上所示。
