# 开发路线图

当前阶段：项目初始化。仓库规范、上游引用、命令清单及双固件文本快照已建立；源码完整历史、文档 GIF、SDK、构建及验收仍待完成。

| ID | 任务 | 优先级 | 验收条件 |
| --- | --- | --- | --- |
| PLATFORM-001 | 仓库与 AGENTS.md | P0 | 根目录规范提交 |
| PLATFORM-002 | 双固件源代码导入 | P0 | 固定 SHA、许可证、完整性与导入记录 |
| PLATFORM-003 | SDK 定向导出 | P0 | 仅批准的通用文件，保留 API，核查许可证 |
| PLATFORM-004 | 构建基线 | P0 | .NET 10 与 devkitPro/libnx 独立编译 |
| PLATFORM-005 | 原生命令清单 | P0 | 50 TCP、53 Koi 分派器名称 |
| PLATFORM-006 | 逐条协议语义审计 | P0 | TCP/USB 各自参数、响应、错误与字节序 |
| PLATFORM-007 | 迁移协议回归测试 | P0 | 不降低既有安全验证 |
| PLATFORM-008 | 双端 CI | P0 | 可复现构建，日志及测试证据 |
| PLATFORM-009 | 下游兼容验收 | P0 | HOME 与 ACNH 按独立授权进行 |
| PLATFORM-010 | 完整双语协议文档 | P1 | 机器可读 schema、测试向量、生成文档 |
| PLATFORM-011 | TCP/USB 可靠性统一 | P1 | 事务锁、分帧、取消、超时、状态 |
| PLATFORM-012 | 补齐缺失命令 | P1 | 强类型接口与 profile |
| PLATFORM-013 | Mock Server | P1 | 异常和并发协议测试 |
| PLATFORM-014 | 统一固件 | P1 | 与原版分别对照，实机验收 |
| PLATFORM-015 | 独立发布 | P1 | NuGet、固件、协议、文档与校验和 |
| PLATFORM-016 | CLI 与扩展 | P2 | 独立测试、能力声明、可控权限 |

禁止将静态命令匹配视为实机支持。先保留原版，再分阶段重构。版本独立，增强协议不破坏原版。
