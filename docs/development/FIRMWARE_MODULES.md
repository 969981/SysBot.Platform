# 公共固件模块化开发（Phase 2）

基线：PR #3 commit 2b1f8bd25dda33720ec2a1d6aab212232dfcc78e 的 push 46100368668 和 PR 46100377286 均 6/6 通过。此次继续 PR #3，main 不变。

## 分层与职责

- command_registry.def：55 条唯一命令、所属 domain、是否应答；dispatcher.c 与 wire.c 共用注册表。
- domain_memory / pointer / hid / freeze / device / screen / config / clock / platform.c：9 个命令域，全部 55 个独立 handler。
- backend_memory / pointer / hid / device.c：从 commands.c 提取的 libnx 实现；freeze.c 保留冻结字典。
- response.c / response.h：公共输出层，8 字节 HEX/LE、32 位整数、布尔值、固定文本、原始字节、冻结计数、时间结果及空错误帧。
- main.c：启动与退出、共享运行时、线程状态、dispatch lock。runtime.h 明确共享符号；尚未独立拆分 worker 生命周期。
- transport_tcp.c / transport_usb.c：保留上一阶段的 TCP/USB 传输层，USB 负责物理分帧，TCP 暂时通过 stdout 路由输出。

## 命令与响应不变量

注册表中的查询，在 handler 未发出响应时由分派器补一个空错误帧：TCP LF、USB 长度 0。无应答 mutation 不补帧，发送完成不是写入成功。原版两份快照及 legacy Profile 不变。候选 USB 已修复的三条命令及扩展协议保持不变。

本阶段另修复：读取先完整缓冲，任何后续 chunk 失败不输出部分成功；pointer 解析拒绝空链、超限链、空地址及有符号偏移溢出；时钟重置失败后立即结束，避免连续发失败和成功；HID 分配空指针检查、键盘位移限制和 modifier 配对；C 序列分隔符使用 NUL 终止字符串；无 ACK mutation 缺少游戏时不发送额外空行。读取仍受 2 MiB 资源策略限制。上述均为候选行为变化，须做实机回归。

## 验收

CI 保留原来的六项 Job。候选固件新增两个宿主机测试程序中的 dispatcher/response tests：使用真实 dispatcher、registry、wire 和 response.c，libnx handler 用 stub 代替；55 条命令分别验证路由及应答分类，检查 USB 二进制宽度、TCP 文本、空错误及无 ACK；wire tests 增加带符号地址溢出边界。Python 交叉核对 registry 与全部 domain handler、原版命令清单和 reply flags。新提交仍需实际 CI 验收。

## 尚未闭环

- 真实 libnx 读写、HID、冻结、TCP/USB 端点及系统版本的实机验证；宿主机 stub 不能替代。
- 线程生命周期、全局状态和冻结对象所有权；HID 取消/恢复与 debughandle 管理。
- 完整参数语法与所有异常路径；echo/debug 仍可能造成额外 stdout 内容。
- 响应层目前保留 stdout 路由，尚非彻底独立的 transport sink；无统一错误码或请求 ID。
- 内存写入仍无 ACK，不提供原子事务或自动重放。

## Runtime / ResponseSink V1
见 [RUNTIME.md](RUNTIME.md)。公共响应不再通过 stdout；worker 生命周期由 runtime.c 管理，实机及共享状态竞态待验证。
