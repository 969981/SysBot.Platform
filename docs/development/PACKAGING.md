# 固件自动打包与实机验收指南

## 基线
PR #4 commit dec18a7c6d38048430a443526bfc1a5404d6c059 的 Push CI 46101751551 和 PR CI 46101755165 均六项通过。候选包在每次成功的固件构建后上传到该次 Actions run，而非 GitHub Releases。正式发布须另行审批；未实机验证。

## 产物与安装选择

| Actions Artifact | 安装 ZIP | SDK profile |
| --- | --- | --- |
| firmware-sys-botbase-<sha> | legacy-tcp-<sha>-wifi-install.zip | OriginalTcp25 |
| firmware-usb-botbase-<sha> | legacy-koi-<sha>-wifi-install.zip | KoiTcp25 |
| 同上 | legacy-koi-<sha>-usb-install.zip | KoiUsb25 |
| firmware-platform-<sha> | platform-<sha>-wifi-install.zip | PlatformTcp1 |
| 同上 | platform-<sha>-usb-install.zip | PlatformUsb1 |

所有安装包共用 Title ID 430000000000000B，仅选一个，不得叠加安装。候选固件 TCP/USB 为同一个二进制的不同启动配置，不同时运行。原版 TCP 包不携带 config.cfg；Koi 和候选明确写入 wifi 或 usb。

安装 ZIP 目录：

```text
atmosphere/
  contents/
    430000000000000B/
      exefs.nsp
      flags/
        boot2.flag
      toolbox.json
      config.cfg   # Koi / Platform only
```

每个 Artifact 还包含 debug.zip（ELF/NSO/NPDM）、source.zip（构建所对应的跟踪源码及许可证）、LICENSE、INSTALL.txt、manifest.json、SHA256SUMS。安装 ZIP 只含 SD 部署目录；不要把外层 Actions ZIP 或调试/源码 ZIP 整体解压到 SD。Artifact 14 天保留，下载前核对该 run 全部六项成功；单个固件 job 成功不等于整个 run 通过。PR 构建可能使用 GitHub 生成的合并提交；manifest 记录实际 checkout 完整 SHA。

## 本地构建与验证
先按 BUILD.md 使用固定 devkitA64 镜像构建相应目录。仓库根目录执行（输出目录必须不存在）：

```sh
python3 scripts/package_firmware.py --target platform --output dist/platform --commit "$(git rev-parse HEAD)"
(cd dist/platform && sha256sum -c SHA256SUMS)
python3 -m unittest discover -s scripts -p test_package_firmware.py -v
```

Windows PowerShell 可用 Get-FileHash -Algorithm SHA256 比对 SHA256SUMS。脚本验证 PFS0 容器边界与 main/main.npdm 魔数、非空 ELF/NSO/NPDM、配置 Title ID、安装 ZIP 路径及 CRC/字节一致性。ZIP 固定文件顺序、权限和时间戳；并不宣称编译二进制跨构建可复现或经过签名验证。源码包与 CI commit 对应；本地使用干净 checkout 和新构建，不应使用旧构建产物。

## 实机验收（人工执行）
1. 记录 Switch 型号、HOS、Atmosphere、USB 驱动版本及现有模块版本；关机备份旧模块目录和相关数据。
2. 核对 SHA256，移走旧模块目录后解压一个安装 ZIP 到 SD 根，重启。不要在公网暴露 TCP 服务。
3. 先进行只读验证：连接、getVersion、明确候选 Profile 下 getProtocolVersion/getCapabilities、TitleID、BuildID、内存只读查询及截图，记录请求/响应与日志。
4. 分别验证 TCP 和 USB 模式；每次切换配置后重启。旧 Profile 不应盲发平台扩展命令。
5. 后续仅在明确授权、测试存档备份及身份检查下执行可控写入、HID、Freeze 测试。无 ACK 不等于成功，不自动重放。
6. 如启动或通信异常，关机移除候选目录并恢复备份；保留日志及 manifest。尚未验证实际重启恢复、HID 竞态和驱动行为。

## 发布门禁
CI Artifacts 不是正式 Release。后续正式发布需独立版本、构建验证、实机验收记录、完整对应源代码和许可证、发布授权。NuGet 和 GitHub Releases 不在本阶段自动执行。

## Preview release
See [RELEASE.md](RELEASE.md) for the manual exact-SHA CI artifact staging and optional draft release. Stable hardware certification remains open.
