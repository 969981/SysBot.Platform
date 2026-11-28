# 原生命令兼容性清单 V0.1

静态清单：原版 TCP 50 个顶层命令，Koi 53 个顶层命令，C# 基线具有 30 个专用命令编码（不等同于完整类型化 API 或运行支持）。Koi 的分派器包含命令不代表 TCP 与 USB 两种模式都支持同一响应。实际接口格式、参数边界、响应语义、错误和实机测试待完成。

| 分类 | 命令 | 原版 TCP 2.5 | Koi 2.5 | C# 编码 |
| --- | --- | --- | --- | --- |
| Memory | `peek` | 发现 | 发现 | 已有 |
| Memory | `peekAbsolute` | 发现 | 发现 | 已有 |
| Memory | `peekMain` | 发现 | 发现 | 已有 |
| Memory | `peekMulti` | 发现 | 发现 | 已有 |
| Memory | `peekAbsoluteMulti` | 发现 | 发现 | 已有 |
| Memory | `peekMainMulti` | 发现 | 发现 | 已有 |
| Memory | `poke` | 发现 | 发现 | 已有 |
| Memory | `pokeAbsolute` | 发现 | 发现 | 已有 |
| Memory | `pokeMain` | 发现 | 发现 | 已有 |
| Pointer | `pointer` | 发现 | 发现 | 待补齐 |
| Pointer | `pointerAll` | 发现 | 发现 | 已有 |
| Pointer | `pointerRelative` | 发现 | 发现 | 已有 |
| Pointer | `pointerPeek` | 发现 | 发现 | 已有 |
| Pointer | `pointerPeekMulti` | 发现 | 发现 | 待补齐 |
| Pointer | `pointerPoke` | 发现 | 发现 | 已有 |
| Controller | `click` | 发现 | 发现 | 已有 |
| Controller | `press` | 发现 | 发现 | 已有 |
| Controller | `release` | 发现 | 发现 | 已有 |
| Controller | `setStick` | 发现 | 发现 | 已有 |
| Controller | `detachController` | 发现 | 发现 | 已有 |
| Controller | `clickSeq` | 发现 | 发现 | 待补齐 |
| Controller | `clickCancel` | 发现 | 发现 | 待补齐 |
| Keyboard | `key` | 发现 | 发现 | 已有 |
| Keyboard | `keyMod` | 发现 | 发现 | 待补齐 |
| Keyboard | `keyMulti` | 发现 | 发现 | 待补齐 |
| Touch | `touch` | 发现 | 发现 | 待补齐 |
| Touch | `touchHold` | 发现 | 发现 | 待补齐 |
| Touch | `touchDraw` | 发现 | 发现 | 待补齐 |
| Touch | `touchCancel` | 发现 | 发现 | 待补齐 |
| Freeze | `freeze` | 发现 | 发现 | 待补齐 |
| Freeze | `unFreeze` | 发现 | 发现 | 待补齐 |
| Freeze | `freezeCount` | 发现 | 发现 | 待补齐 |
| Freeze | `freezeClear` | 发现 | 发现 | 待补齐 |
| Freeze | `freezePause` | 发现 | 发现 | 待补齐 |
| Freeze | `freezeUnpause` | 发现 | 发现 | 待补齐 |
| Screen | `pixelPeek` | 发现 | 发现 | 已有 |
| Screen | `screenOn` | 发现 | 发现 | 已有 |
| Screen | `screenOff` | 发现 | 发现 | 已有 |
| DeviceInfo | `getVersion` | 发现 | 发现 | 已有 |
| DeviceInfo | `getTitleID` | 发现 | 发现 | 已有 |
| DeviceInfo | `getTitleVersion` | 发现 | 发现 | 待补齐 |
| DeviceInfo | `getSystemLanguage` | 发现 | 发现 | 待补齐 |
| DeviceInfo | `getBuildID` | 发现 | 发现 | 已有 |
| DeviceInfo | `getHeapBase` | 发现 | 发现 | 已有 |
| DeviceInfo | `getMainNsoBase` | 发现 | 发现 | 已有 |
| DeviceInfo | `isProgramRunning` | 发现 | 发现 | 已有 |
| DeviceInfo | `game` | 发现 | 发现 | 已有 |
| DeviceInfo | `charge` | 发现 | 发现 | 待补齐 |
| DeviceInfo | `fdCount` | 发现 | 发现 | 待补齐 |
| Configuration | `configure` | 发现 | 发现 | 已有 |
| Time | `getSwitchTime` | 无 | 发现 | 待补齐 |
| Time | `setSwitchTime` | 无 | 发现 | 待补齐 |
| Time | `resetSwitchTime` | 无 | 发现 | 待补齐 |

configure 的九项原版参数另行核对：mainLoopSleepTime、buttonClickSleepTime、echoCommands、printDebugResultCodes、keySleepTime、fingerDiameter、pollRate、freezeRate、controllerType。game 的 icon、version、rating、author、name 需要分别定义响应。getReadPerf 等非原版扩展另建 profile。

机器可读清单：[command-inventory.json](../../protocol/command-inventory.json)。来源：[上游基线](../../UPSTREAM.md)。
