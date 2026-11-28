# Upstream baselines

| Component | Repository | Commit | State |
| --- | --- | --- | --- |
| TCP firmware | [olliz0r/sys-botbase](https://github.com/olliz0r/sys-botbase) | `ae13548c587b75abf54f32032ad8d52f51eda05e` | Pinned reference; import pending |
| TCP/USB firmware | [Koi-3088/usb-botbase](https://github.com/Koi-3088/usb-botbase) | `73a0e75f3537b3280e464ce811c8804121a7db5c` | Pinned reference; import pending |
| C# SDK | Maintainer-provided SysBot.Base source | Record approved commit at import | Pending export / license review |

Both public firmware sources identify themselves as 2.5 and use GPL-3.0. Preserve their original license files and notices on import. Koi is a candidate for a unified firmware, not an established replacement. Do not publish private downstream repository contents or history without checking the intended export scope. Record exact file hashes and omissions; distinguish source snapshots from history-preserving imports. Build toolchain, dependencies, behavior parity and hardware compatibility are pending verification.
