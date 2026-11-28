# 统一固件候选版 Phase 1

## 来源、构建与部署边界
main 稳定基线：07b45e05758a41074c0d593b6d6f08b33dc8a59a（PR #2 双 CI 通过）。
候选目录 firmware/botbase 以 Koi-3088/usb-botbase 73a0e75f3537b3280e464ce811c8804121a7db5c 为基线，保留 GPL-3.0、原构建结构、NPDM/title ID 及命令语义；两个 firmware/upstream 快照不修改。候选尚未实机验收，不建议替换正式使用的固件。使用相同 title ID，不能与旧固件并行安装为不同模块。

```sh
make -C firmware/botbase
```

config.cfg 沿用原版 wifi / usb 启动选择，默认 USB；不是同时运行。getVersion 仍返回 2.5，以兼容旧客户端。新客户端仅在明确安装候选固件后选择 PlatformTcp1 / PlatformUsb1；绝不向原版盲发扩展查询。

## 模块
| 文件 | 职责 |
| --- | --- |
| main.c | 共有 argmain 分派、服务状态、业务线程 |
| transport_tcp.c | 有界 TCP 行接收、客户端管理、stdout 路由 |
| transport_usb.c | USB header/payload、响应长度头、故障隔离 |
| wire.c / wire.h | 可宿主机测试的分帧边界、reply command 分类 |
| args.c | 独立可重入 token 解析，保留原请求用于 echo |
| commands.c | 原业务操作及部分内存大小校验 |

## 协议修复
| 命令 | 旧 Koi USB | 候选 USB |
| --- | --- | --- |
| getBuildID | 1 byte | 8 bytes，与原 TCP 16 HEX 对应 |
| freezeCount | 无 USB 帧 | uint32 LE |
| game icon | outsize 含 NACP 尾部 | 仅实际 icon 字节 |
| getCapabilities | 不支持 | NUL 终止 ASCII capability 字符串 |
| getProtocolVersion | 不支持 | NUL 终止 ASCII 1 |

候选 TCP 扩展以 LF 终止。原 53 条顶层命令保留，另增 2 条显式扩展命令（共 55）。已知 USB 查询未产生响应时发送长度为 0 的完整错误帧；没有统一错误码，也没有把旧写入命令变为 ACK。USB 头错误、短传输、响应发送错误会锁定该服务直至 sysmodule 重启，不能依赖普通客户端重连恢复。真实端点短传输及驱动 behavior 仍须实机验证。

## 限制与风险
- USB 请求长度为 payload + 2，实际 payload 不含 CRLF；使用固定缓冲并验证实际长度。TCP 拒绝过长/非法行，最多16个客户端，socket I/O 设5秒超时（不是整个命令绝对期限）。原全局共享状态仍存在。
- 候选内存响应最多 2 MiB（资源保护策略，不是上游极限）；SDK 候选 profile 对单次读取做对应限制。未经验证的读写不可自动重放。
- 两套原版的 freeze worker 使用 heap_base + offset；候选保持原语义。此前协议文档中 absolute 的描述已修正。
- 去除异步 clickSeq 完成时的 unsolicited done 行，避免污染下一请求。echo/debug 仍为原版兼容选项，正常事务客户端应关闭。
- 通用响应输出仍部分依赖 stdout；命令级参数边界、TCP 错误帧、资源生命周期和并发仍需进一步审计。
- 本阶段不新增公网暴露、鉴权绕过或实机操作。

## 验收
宿主机 wire_tests.c 覆盖 USB header、最大长度、空响应、命令分类和 tokenizer；SDK PlatformFirmwareProfileTests 覆盖显式 profile、三项修复的模拟 USB 响应及扩展查询。CI 增加候选固件 Job，必须通过宿主机测试、devkitA64 编译、非空 NSP 检查。结果只证明构建和模拟通过；实机 TCP/USB 需独立记录系统版本、驱动、读取及授权测试结果。

## Phase 2 模块拆分
见 [FIRMWARE_MODULES.md](FIRMWARE_MODULES.md)。55 条命令改由单一注册表分派，9 个 domain、4 个 backend 及公共 response 层；完整 worker/transport sink 和实机验收待完成。
