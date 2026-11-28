# Upstream baselines

| Component | Repository | Commit | State |
| --- | --- | --- | --- |
| TCP firmware | [olliz0r/sys-botbase](https://github.com/olliz0r/sys-botbase) | `ae13548c587b75abf54f32032ad8d52f51eda05e` | Text source snapshot imported; blob SHA verified |
| TCP/USB firmware | [Koi-3088/usb-botbase](https://github.com/Koi-3088/usb-botbase) | `73a0e75f3537b3280e464ce811c8804121a7db5c` | Text source snapshot imported; blob SHA verified |
| C# SDK | Maintainer-provided SysBot.Base source | aaaa4e42eb8f4e1ed099a632f33eeaa4b31848f7 | 50 text files imported and blob SHA verified; one PNG pending |

Both public firmware sources identify themselves as 2.5 and use GPL-3.0. Preserve their original license files and notices on import. Koi is a candidate for a unified firmware, not an established replacement. Do not publish private downstream repository contents or history without checking the intended export scope. Record exact file hashes and omissions; distinguish source snapshots from history-preserving imports. Build toolchain, dependencies, behavior parity and hardware compatibility are pending verification.

## Snapshot verification

42 text files (20 TCP, 22 USB) matched upstream Git blob SHA exactly. The two copies of the upstream documentation-only joycon-glow.gif were omitted due to binary transfer limits; use the original repository links to view it. These are pinned snapshots, not a history-preserving subtree import. The original .gitmodules is retained as evidence; nested .gitmodules does not initialize a submodule in this monorepo. No gitlink was present in either audited tree. Compilation, packaging, toolchain and hardware acceptance remain pending.

## SDK snapshot

Source: maintainer-approved SysBot.Base directory of HOME-Live-Plugin-CHS at the commit above; no private repository history, workflow, credentials or business source imported. 50/51 files match original Git blob SHA. Omitted Resources/themes_box_outline.png (blob d58541045d50afd93f276e8db35755e907341ce3) because binary retrieval is unavailable; existing resx contains no reference. Root GPL-3.0 matches the existing source repository license text in scope, but complete per-file/third-party provenance review is pending. Two TCP tests adapted only to remove HOME identity dependency. No source-level SDK changes were made.

## Automatic upstream tracking

The [Sync upstream botbase snapshots](.github/workflows/sync-upstream-botbase.yml) workflow tracks both public master branches daily at 01:17 UTC (09:17 China/Singapore time), and supports manual dispatch. It writes exact upstream regular-file snapshots, including binary assets and licenses, under `firmware/upstream-latest/{sys-botbase,usb-botbase}/`; `manifest.json` records the full commits, Git tree IDs, file counts and comparison with the pinned baseline.

The initial audited snapshots in `firmware/upstream/` and the maintained implementation in `firmware/botbase/` are never modified by this workflow. No upstream scripts or workflows run. Git blob hashes and executable bits are verified before committing; unsupported entries (including new gitlinks or symlinks), missing licenses and concurrent push conflicts fail closed. Unchanged snapshots produce no commit. A changed upstream head is a tracking update only, not a compatibility or release decision. Review diffs, protocol changes, licenses, build and hardware evidence before adopting upstream changes into the maintained firmware.
