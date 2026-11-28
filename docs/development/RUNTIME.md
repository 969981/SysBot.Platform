# Runtime Core 与 ResponseSink V1

稳定基线：PR #3 已通过两轮 6/6 CI（46100779698、46100786173），合并 main 17658a229c5f08d02c35016cfb5ca489a616ed7b。当前开发分支 feat/runtime-response-sink；候选固件修改不影响两个原版快照。

## Runtime Core
runtime.c 集中四个 worker 的创建、启动、退出及逆序资源清理。每个线程分别记录 created/started，部分启动失败只等待已启动线程并关闭已创建对象。worker_hid.c 管理 touch/key/click 的待处理对象及锁，替换未消费对象时释放旧对象，原子取消标志不再跨线程无锁读写。worker_freeze.c 在互斥锁内读写冻结状态及字典；发现 PID/title 变化或进程消失后重新等待启动宽限期，并在下一轮重新取身份和 heap，不沿用等待前旧地址。runtime_sleep 将等待切片以便退出。debughandle attach 失败不继续操作，detach 后清零；冻结字典区分空槽和地址 0，满槽释放未接收的数据。

## ResponseSink
response.h 定义 ResponseSink（binary、write callback、context），每个串行命令绑定一个输出目标，返回后解绑。TCP 直接 send 完整片段，不再使用 dup2/stdout 作为协议通道；诊断 printf 不会被重定向到客户端。USB 使用独立帧写入 callback；数字以显式小端编码，TCP HEX 大小写与格式保持。重复响应与输出失败使 sink 进入失败状态，不自动重试；TCP 关闭失败连接，USB 保持原候选故障锁定。无 ACK mutation 仍不发 ACK。echo 为兼容选项，可额外发送内容；debug 输出不再进入 TCP 协议。

## 验收
保留六项 CI、55 条命令和原有 SDK 测试。宿主机 dispatch_response_tests 改为注入 fake sink，验证 TCP/USB 编码、错误隔离、重复响应拒绝和失败后新 sink 独立。编译与 host stub 不能证明真实 libnx 线程生命周期、驱动或写入行为。当前提交须重新验收。

## 待闭环
- HID backend 的共享 controller 状态及跨 worker 互斥仍需深入审计；普通取消在 sleep 中的及时性不保证，停止等待仍受 libnx 阻塞调用影响。
- Runtime stop 在传输循环返回或启动失败时执行，尚无外部 graceful stop 控制，USB 阻塞和异常恢复仍需实机验证。
- Freeze 的进程身份检查缩小但未消除 OS 进程切换竞态；不得宣称设备内存写入原子性或成功确认。
- 通用错误码、增强协议、完整命令参数审计、实机回归、可复现发布包与 NuGet 发布尚未完成。不得以构建通过代替硬件验收。

## 验收更新
修复提交 dec18a7 的 Push 46101751551 / PR 46101755165 均 6/6 成功。下一阶段固件打包见 [PACKAGING.md](PACKAGING.md)；仍未完成真实设备验收。
