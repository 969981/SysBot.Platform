# TCP / USB 协议源码差异审计 V1

范围：固定的 olliz0r 与 Koi 2.5 两套源代码，以及本次 SDK 快照。下表为正常路径静态审计，不是完整错误契约或实机结果。原版 50、Koi 53 命令；同名命令不保证完全相同。未发送任何实机命令。

## 传输层

| 项目 | TCP | Koi USB |
| --- | --- | --- |
| 请求 | ASCII 命令 + LF（SDK 发送 CRLF；解析器以空格/CR/LF 拆词） | 4 字节 native int 长度头（Switch 小端），SDK 声明 payload.Length + 2；随后只发送 ASCII payload，服务端补 CRLF |
| 响应 | 单行文本或 HEX + LF；部分变更命令无正常响应 | sendUsbResponse 写 response 结构起始 4 字节长度，再写原始数据；整数采用 native LE |
| 事务 | 无请求 ID；一条响应对应一条请求 | 无请求 ID；头、体、命令、响应必须持有同一事务锁 |
| 错误 | 可能空行、无响应、stdout 调试文本；无统一状态码 | 部分错误只 printf，不发送 USB frame，不能假定错误都有长度头 |
| 模式 | 原版 TCP；Koi config.cfg 为 wifi 时 TCP | Koi 默认 USB；启动时二选一，不是同时运行 |

Koi 来源：main.c 的 usbMainLoop、wifiMainLoop、isUSB；commands.c 的 sendUsbResponse。现有 SDK SwitchUSB.SendInternal 使用 length + 2，而接收侧未充分校验长度头和短读；必须通过真实 USB 测试确认 host 与端点行为。TCP 原版输入缓冲区与 Koi 的栈分配边界不同，禁止将 4 KiB SDK 写入分块称作固件最大值。

## 命令逐条正常路径

| 命令 | 参数 | TCP | USB | 副作用 |
| --- | --- | --- | --- | --- |
| `peek` | ADDRESS LENGTH | hex bytes + LF | binary bytes | read |
| `peekAbsolute` | ADDRESS LENGTH | hex bytes + LF | binary bytes | read |
| `peekMain` | ADDRESS LENGTH | hex bytes + LF | binary bytes | read |
| `peekMulti` | ADDRESS LENGTH [ADDRESS LENGTH ...] | concatenated hex + LF | concatenated binary | read |
| `peekAbsoluteMulti` | ADDRESS LENGTH [ADDRESS LENGTH ...] | concatenated hex + LF | concatenated binary | read |
| `peekMainMulti` | ADDRESS LENGTH [ADDRESS LENGTH ...] | concatenated hex + LF | concatenated binary | read |
| `poke` | ADDRESS 0xHEXDATA | no normal ACK | no normal ACK | write |
| `pokeAbsolute` | ADDRESS 0xHEXDATA | no normal ACK | no normal ACK | write |
| `pokeMain` | ADDRESS 0xHEXDATA | no normal ACK | no normal ACK | write |
| `pointer` | JUMP [JUMP ...] | 16 hex + LF | u64 LE | read |
| `pointerAll` | JUMP [JUMP ...] FINAL_OFFSET | 16 hex + LF | u64 LE | read |
| `pointerRelative` | JUMP [JUMP ...] FINAL_OFFSET | 16 hex + LF | u64 LE | read |
| `pointerPeek` | LENGTH JUMP [JUMP ...] FINAL_OFFSET | hex bytes + LF | binary bytes | read |
| `pointerPeekMulti` | LENGTH JUMPS FINAL_OFFSET [* LENGTH JUMPS FINAL_OFFSET ...] | concatenated hex + LF | concatenated binary | read |
| `pointerPoke` | 0xHEXDATA JUMP [JUMP ...] FINAL_OFFSET | no normal ACK | no normal ACK | write |
| `click` | BUTTON | no normal ACK | no normal ACK | input |
| `press` | BUTTON | no normal ACK | no normal ACK | input |
| `release` | BUTTON | no normal ACK | no normal ACK | input |
| `setStick` | LEFT\\|RIGHT X Y | no normal ACK | no normal ACK | input |
| `detachController` | — | no normal ACK | no normal ACK | input |
| `clickCancel` | — | no normal ACK | no normal ACK | input |
| `clickSeq` | SEQUENCE | no normal ACK | no normal ACK | input |
| `key` | KEY [KEY ...] | no normal ACK | no normal ACK | input |
| `keyMulti` | KEY [KEY ...] | no normal ACK | no normal ACK | input |
| `keyMod` | KEY MOD [KEY MOD ...] | no normal ACK | no normal ACK | input |
| `touch` | X Y [X Y ...] | no normal ACK | no normal ACK | input |
| `touchDraw` | X Y [X Y ...] | no normal ACK | no normal ACK | input |
| `touchHold` | X Y MS | no normal ACK | no normal ACK | input |
| `touchCancel` | — | no normal ACK | no normal ACK | input |
| `freeze` | HEAP_OFFSET 0xHEXDATA | no normal ACK | no normal ACK | write |
| `unFreeze` | HEAP_OFFSET | no normal ACK | no normal ACK | write |
| `freezeCount` | — | hex count + LF | stdout only; no USB frame found | read |
| `freezeClear` | — | no normal ACK | no normal ACK | write |
| `freezePause` | — | no normal ACK | no normal ACK | write |
| `freezeUnpause` | — | no normal ACK | no normal ACK | write |
| `pixelPeek` | — | JPEG as hex + LF | JPEG binary | read |
| `screenOff` | — | no normal ACK | no normal ACK | state |
| `screenOn` | — | no normal ACK | no normal ACK | state |
| `getVersion` | — | ASCII version + LF | NUL-terminated version | read |
| `getTitleID` | — | 16 hex + LF | u64 LE | read |
| `getTitleVersion` | — | 16 hex + LF | u64 LE | read |
| `getHeapBase` | — | 16 hex + LF | u64 LE | read |
| `getMainNsoBase` | — | 16 hex + LF | u64 LE | read |
| `getBuildID` | — | 16 hex + LF | one byte (upstream size bug) | read |
| `getSystemLanguage` | — | decimal + LF | native enum (width to verify) | read |
| `isProgramRunning` | PROGRAM_ID | 0/1 + LF | native bool | read |
| `game` | icon\\|version\\|rating\\|author\\|name | subcommand-specific | subcommand-specific | read |
| `charge` | — | decimal + LF | native 32-bit integer | read |
| `fdCount` | — | decimal + LF | native 32-bit integer | read |
| `configure` | PARAM VALUE | no normal ACK | no normal ACK | state |
| `getSwitchTime` | — | Koi only: decimal POSIX or result + LF | native long or u16 result | may modify clock |
| `setSwitchTime` | POSIX_SECONDS | Koi only: decimal result + LF | u16 result; one rejection path int | state |
| `resetSwitchTime` | — | Koi only: decimal result + LF | u16 result | state |

## 关键语义

- Heap / Main / Absolute：偏移基准不同；地址解析接受十进制或 0x 十六进制，长度应限制为非负并检查溢出。Multi 按请求顺序拼接数据，SDK 不能依赖未定义的排序或重复地址字典行为。
- pointer 将所有 jump 解引用；pointerAll、pointerRelative、pointerPeek、pointerPoke 最后一个 offset 只相加；pointerRelative 再减 heap 基址。pointerPeekMulti 上游数组容量 40 且缺充分验证，客户端应限制链数和输入长度。
- game icon：TCP HEX，USB 原始 icon（长度计算须继续核对）；version/name/author：TCP 文本，USB 固定长度字符串缓冲；rating：TCP 十进制，USB native rating 类型。不能用单一 ASCII 字符串接口处理全部子命令；长名称需 UTF-8 与长度限制。
- configure 九个参数：mainLoopSleepTime、buttonClickSleepTime、echoCommands、printDebugResultCodes、keySleepTime、fingerDiameter、pollRate、freezeRate、controllerType。echo/debug 会改变响应流；初始化时必须明确关闭，不能默默改变其他客户端共享状态。
- clickSeq 为服务端序列；clickCancel 中止序列；key 为顺序键，keyMulti 同时键，keyMod 键与 modifier 成对；touch 为顺序点，touchHold 至少 15 ms，touchDraw 连续点；坐标范围 0–1280、0–720，摇杆 signed short。
- freeze 是 heap-relative offset 持续重写（两个上游的 sub_freeze 实际调用 writeMem(heap_base + freezes[j].address, ...)；原文档绝对地址描述有误）；freezeCount 两套 freeze.c 均使用 printf("%02X")，Koi 未找到 USB 长度帧，故标记 USB 查询不兼容风险。
- Koi getBuildID USB 分支设置 response.size = sizeof(u8)，但 TCP 输出八字节的 16 位 HEX；不得将一字节响应当作有效 BuildID。
- Koi getSwitchTime 并非无条件只读：年份达到阈值时会尝试重设网络时钟。setSwitchTime 一处拒绝路径返回 native int，常规 sendResult 使用 uint16_t。时间命令默认禁止自动探测、实机测试须明确授权。
- 固件共享控制、冻结及配置状态；同一服务端多个客户端的状态隔离不应被假定。
- C# 现有异步 TCP 命令锁、分片、失步隔离与安全写入策略保持；同步 TCP 单次 Receive、USB 请求响应分离、USB 长度校验和 Connected 状态、GetGameInfo 编码与长帧、DaisyChainCommands/SetController/取消时释放输入列为后续修复。

## 证据与未完成项

- [原版 main.c](../../firmware/upstream/sys-botbase/sys-botbase/source/main.c)
- [Koi main.c](../../firmware/upstream/usb-botbase/sys-botbase/source/main.c)
- [Koi commands.c](../../firmware/upstream/usb-botbase/sys-botbase/source/commands.c)
- [Koi freeze.c](../../firmware/upstream/usb-botbase/sys-botbase/source/freeze.c)
- [SDK USB](../../src/SysBot.Base/Connection/Switch/USB/SwitchUSB.cs)
- [SDK TCP](../../src/SysBot.Base/Connection/Switch/Wireless/SwitchSocketAsync.cs)

待补齐逐条异常路径、精确 native 类型宽度、各模式固件版本测试及可执行 golden fixtures；本报告仅标记静态证据。禁止宣称 53 条 USB 命令均已运行验证。

## Koi USB game icon additional defect
The game icon branch allocates outsize, fills outsize - sizeof(nacp), then sends outsize bytes. Typed SDK rejects USB game icon requests. This is a source-level finding, not a hardware observation.
