# SysBot.Platform

面向 Nintendo Switch 自有设备的统一通讯、诊断与自动化基础设施。计划在同一仓库内维护 TCP/USB 固件、C# SDK、机器可读协议与中英文接口文档。

**当前候选版本：V2.6-RC2（2.6.0-rc.2）。统一固件、SDK、CLI、Docker 构建与宿主机性能证据已建立；本分支候选包及实机验收仍待确认，未正式发布。**

- [V2.5 变更及兼容性说明](docs/development/V2.5.md)
- [版本变更记录](CHANGELOG.md)

- [AI 开发规范](AGENTS.md)
- [上游来源与导入状态](UPSTREAM.md)
- [开发路线图](docs/ROADMAP.md)
- [原生命令兼容性清单](docs/protocol/command-matrix.md)
- [机器可读命令清单](protocol/command-inventory.json)

目标为兼容原版 sys-botbase 与 Koi USB-Botbase，保留两种传输的独立分帧规则。C# SDK 保留 SysBot.Base 命名空间。游戏业务、资源、存档事务和订单系统留在下游应用。

两套公开固件的文本源码快照已导入 firmware/upstream/，42 个文件与上游 Git blob SHA 一致。SDK 50 个文本文件已迁移，旧 UI PNG 待补齐；两份 TCP 回归测试已移植，CI 已建立，具体版本验收见变更记录。未通过实机验证的能力不宣称已支持。仅用于授权设备；原版无认证端口不得暴露公网。

- [TCP / USB 协议审计](docs/protocol/tcp-usb-audit.md)
- [开发与构建指南](docs/development/BUILD.md)

- [统一通讯层与协议开发](docs/development/TRANSPORT.md)
- [生成的命令参考](docs/protocol/reference.md)

- [Typed SwitchClient and USB endpoint guide](docs/development/CLIENT.md)

- [统一固件候选版开发指南](docs/development/FIRMWARE.md)

- [公共固件模块化开发指南](docs/development/FIRMWARE_MODULES.md)

- [Runtime Core 与 ResponseSink 开发指南](docs/development/RUNTIME.md)

- [固件打包与实机验收指南](docs/development/PACKAGING.md)

- [SDK、CLI 与预览发布指南](docs/development/RELEASE.md)

- [Docker 本地构建、发布与文档生成](docs/development/DOCKER.md)

## C# SDK variants

Modern SDK stays in `src/SysBot.Base`. Separate RC3 Legacy and ACNH RC4 SDKs and tests live in [`sdk-variants/`](sdk-variants/README.md). Select one `SysBot.Base.dll` flavor per consumer. Unified C firmware remains unchanged.
