# Unified Platform Botbase — V2.6 candidate

GPL-3.0 source derived from the pinned Koi USB-Botbase snapshot. The upstream trees are retained for comparison, not separate platform implementations. See [development guide](../../docs/development/FIRMWARE.md). Not hardware verified.

One C source tree, one sysmodule program ID (430000000000000B), one build of `exefs.nsp`. The platform packager reuses those same NSP bytes for all five installation ZIPs. Select exactly one runtime mode in `config.cfg`:

| Mode | Protocol | Transport |
| --- | --- | --- |
| wifi | Legacy 1 | TCP |
| usb | Legacy 1 | USB |
| wifi2 | SBP/2 | TCP |
| usb2 | SBP/2 | USB |
| dual2 | SBP/2 | TCP and USB |

The package version is recorded in versions.json; legacy wire getVersion remains 2.5 and getProtocolVersion remains 1. SBP/2 modes are read-only by default; explicit write/HID suffixes are separate opt-ins and are not preconfigured installation packages. Dual2 does not simultaneously serve the legacy protocol. See [binary transport guide](../../docs/protocol/SBP2_TRANSPORT.md).

## Common core and compatibility boundaries

Runtime, memory planner, response pool, contiguous span merging and bounded single-span chunk iteration are shared. Protocol framing and response semantics remain separate. Legacy keeps its global debug handle under the dispatcher/freeze mutex; SBP/2 uses a request-owned ProcessSession with the same exclusion lock. Do not merge handle ownership or enable pointer prefix reuse in Legacy without independent compatibility and hardware evidence. Legacy freeze, writes without ACK and existing command semantics are preserved. No new protocol, SDK API or package version change is introduced by the shared chunk helper.
