# 统一通讯层与协议开发 V1

## 基线及构建
PR #1 merge a68abbef7fa3c323d072b9aba53bba4c7735b919；push run 46098616136 和 PR run 46098621845 均为 5/5；Windows/Linux 各 16 项测试通过，编译 0 警告/0 错误。原版两套固件保持字节不变。工具链固定 devkitpro/devkita64@sha256:1fc388c3a0d34bd2045a6dadcb1020e069d5f876a187fd705de14b4440c00282。

## SDK
- 现有命名空间与公开连接接口保留。SwitchSocketSync 继承同一 TCP 异步引擎并同步等待，复用事务门和故障隔离；TCP 完整 HEX 帧由 TcpFrameCodec 解码。
- SwitchUSB 以同一锁覆盖请求、响应、生命周期和分块写入。USB 长度头为小端 32 bit，声明 payload + 2；payload 不带 CRLF。短写不尝试补写，断开；短读循环，整帧 5s deadline，响应上限 16 MiB。取消等待中的 USB 事务在获取锁后检查；底层阻塞 I/O 不保证即时取消。写入部分完成不可重放。断开后端点可能残留数据，实机复位/重新枚举与身份验证仍待验证。
- SwitchTransport / ISwitchTransport 是新可选入口，基于显式 OriginalTcp25 / KoiTcp25 / KoiUsb25 profile，不自动探测未知命令。Raw QueryAsync 返回原生文本或二进制；QueryBytesAsync 仅用于固定长度内存读取。变量 metadata、截图继续使用专用旧 API。新入口拒绝未知命令、USB 已知缺陷、混合多行、请求响应模式错误、未经显式授权的状态变更和启用 echo/debug。旧 API 为兼容保留。
- 新增全部 23 个专用命令编码和 3 个 configure 枚举成员；编码存在不等于实机可用。clock 命令包括 getSwitchTime 均需显式授权。profile 不等同运行时检测。
- 地址与长度上限是 SDK 安全策略，不是原版最大规格。原有 4 KiB TCP 写入安全分块及三段稀疏写入保持。

## 错误语义
TCP 完整短 LF 帧可报错后保持同步；不完整帧、超时、尾随数据隔离旧连接。USB 无统一错误帧，长度异常、短写、取消、无进展或错误导致断开；明确重连后才能继续，不自动重试写入。原版 getBuildID USB 1 字节、freezeCount 无 USB 帧和时间命令不一致的缺陷保留在上游并通过 profile 拒绝。
 
## 验收与未闭合项
首轮提交 3cf721de3bb1916cd44f297496092e54ae5e5ea8 的 push CI（46099371217）五项全部通过；后续补强提交需重新验收。新增 codec/USB 分片模拟、TCP 同步 loopback、profile、编码 golden vectors 和安全拒绝测试。USB 测试当前为帧级 fake reader，不是完整 fake endpoint 或实机测试。完整逐命令错误契约、参数类型/边界规范、响应类型强类型化、全量响应/异常 golden vectors、适配器所有非内存命令完整参数验证、统一生命周期竞态审计、真实 USB 重新枚举以及设备端能力查询仍需分阶段闭合。不得将编码覆盖率作为全部功能验收。

补强：53 条命令各自具备 TCP/USB 请求编码 golden vector；统一入口固定长度内存查询会检查请求长度、地址范围、指针链数量/格式及预期响应长度。TCP HEX 解码避免中间字符串分配。旧接口仍保留，完整真实设备语义不由编码测试证明。

## Typed SDK and USB endpoint
See [CLIENT.md](CLIENT.md) for response types, facade, fake USB endpoint and limitations. Previous baseline CI passed; new changes require fresh CI.
