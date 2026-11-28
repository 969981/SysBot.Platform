# Legacy fast — physical ACNH acceptance (candidate only)

Status: **NOT RUN**. Host evidence is not physical evidence. Keep original ACNHOrders binary and SysBot.Base.dll unchanged. Do not expose botbase to the public Internet.

## Install and rollback
- Obtain platform-fast CI artifact for the exact tested commit. Verify SHA256SUMS, manifest, NSP SHA, and config.cfg `wifi-event-fast`. The standard platform wifi package is the same NSP, with conservative configuration.
- Record Switch model, HOS/Atmosphere, ACNH title/version, sysmodule conflicts, original DLL hash, network type, and configured client pacing. Back up SD module directory and game save, use a disposable test island; do not test on production orders.
- Power off, replace only module directory with the selected install archive, reboot. Roll back by powering off and restoring backup directory; never run two modules with same title ID.

## Sequential gates
1. Read-only: getVersion/title/base, known stable memory reads, repeated pointer reads with byte comparison. Compare wifi and wifi-event-fast at identical workload/client settings. Record actual timestamps, p50/p95/p99, timeout and disconnects. No fabricated readings.
2. On a disposable offline island, verify bounded write/readback of an explicitly approved region and restoration of original bytes. Verify freeze pause/resume/clear and HID neutral/detach; batch freeze remains disabled.
3. Airport transitions: exercise entry, exit and loading, record first failed command and raw response if any, compare old firmware and candidate. Do not mask empty responses or write on invalid pointers.
4. Run controlled test orders and reconnect/recovery, compare island state, bot logs, and final data. Stop on mismatch, crash, unexpected writes, stuck buttons, or repeated timeouts. Roll back.
5. Endurance: record sustained workload duration, completed commands/orders, CPU/memory if available, disconnects and recovery. Repeat on each supported device/network before declaring production-ready.

Only mark hardware_verified=true for a specific observed commit/device/workload with actual evidence. Never infer it from CI. Preserve default wifi until physical safety/compatibility gates pass.
