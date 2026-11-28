# V2.6 Phase 4A — SBP/2 transport candidate

Only install the candidate on an authorized Switch. Back up the old sysmodule and config. Do not expose the unauthenticated TCP endpoint to the public network.

Choose exactly one line in sdmc:/atmosphere/contents/430000000000000B/config.cfg and restart the module:
- wifi (existing TCP ASCII/HEX, port 6000)
- usb (existing USB legacy frames)
- wifi2 (SBP/2 TCP, port 6000)
- usb2 (SBP/2 raw header/payload on the existing USB endpoint)

No autodetection or fallbacks. TCP currently allows one connected client; no idle-session timeout or fair scheduling yet. USB requires module restart between sessions including after disconnect; usbComms does not reliably expose host generation changes. Endpoint operations may exceed deadline if native driver blocks; real-device validation required. Software checks are bounded per transfer stage on firmware and per request in SDK, not a guarantee of hard real-time cancellation. Existing legacy transport is unchanged.

Typed SDK: construct SwitchClient(config, BotbaseProfile.PlatformTcp2) or PlatformUsb2 (USB device address as Port); call Connect(), inspect BinaryNegotiation, then Memory.ReadMainAsync/ReadHeapAsync/ReadAbsoluteAsync/ReadMultiAsync or Pointer.ReadAsync/ReadMultiAsync. For explicit prefix reuse use Pointer.ReadBinaryBatchAsync(chains, reusePrefix:true). Supply only verified addresses and stable known fixtures. Successful response contains raw read bytes in request order; no write commands or device metadata queries yet. This is not a drop-in binary replacement for all existing HOME/ACNH application operations. Old profiles retain their full existing API.

TCP reads exact header and payload using NetworkStream; USB uses endpoint reads with bounded progress and rejects short writes. No retransmission after an ambiguous failure. Explicit read error status preserves valid session; mismatched frame or transport failure closes. SDK metrics cover typed binary read requests. Firmware uses the Phase 2 read planner with one attach and PID recheck, request-local prefix reuse and a bounded response lease, under freezeMutex.

Tests: SDK TCP loopback fragments header/payload, mock USB raw frame, read failure, wrong epoch, short write, mutation rejection. Shared C dispatcher tests remain in baseline CI. These are not hardware tests. Real Switch firmware/driver validation, cross-profile benchmarks, device identity/metrics payload, fair scheduling, dual mode, write ACK and readback remain pending.

Phase 4B adds GetBinaryIdentityAsync, binary GetPerformanceMetricsAsync and seven-profile CLI diagnose/benchmark-device. Battery, language, HID, writes and game-info remain unsupported in binary mode. Binary benchmarks check full identity across cases and use the legacy-compatible 8-byte BuildID prefix for fixture comparison. No physical evidence yet.

Phase 5A: request/response ownership is now explicit and the C simulator uses the same request runtime. Binary process handles are request-local and protected by the existing Freeze mutex; legacy globals remain separate. SDK captures the local connection generation before waiting, and one 5-second software deadline covers queue plus I/O. See [runtime ownership](../architecture/REQUEST_RUNTIME.md). Actual dual-mode scheduling, USB generation detection and write ACK remain pending.

## Phase 5B — dual2 development candidate
`dual2` initializes both TCP and USB and creates two TCP client workers plus one USB worker. `wifi2` uses two TCP workers, `usb2` one USB worker; legacy wifi/usb remain unchanged. TCP uses port 6000 and reclaims idle sessions after 30 seconds; socket operations retain stage deadlines. USB fault remains isolated until module restart. The DualTransport bit is offered only with dual2 configured; it describes configured mode, not live health of both links. No automatic failover/replay. Firmware thread creation and service initialization must pass physical validation, including native USB shutdown behavior. See [scheduler design](../architecture/REQUEST_SCHEDULER.md).

Phase 5C candidate: wifi2-write, usb2-write and dual2-write explicitly enable SBP/2 write capabilities; normal wifi2/usb2/dual2 remain read-only. Do not expose these unauthenticated endpoints; use only authorized isolated devices. `SwitchClient(...,allowMutation:true)` plus `Memory.WriteAcknowledgedAsync(expected,items,verify:true)` is the explicit SDK entry. Existing unacknowledged binary write APIs still reject. ACK covers memory only, not application persistence. No physical write acceptance yet.

Phase 8B adds opt-in suffixes -hid and -write-hid to wifi2/usb2/dual2. Existing -write does not enable HID. SDK allowMutation true requests HID capability but requires negotiation. Use Controller.AcquireBinaryAsync, SetBinaryStateAsync, ResetBinaryAsync, ReleaseBinaryAsync; existing legacy Click/Press/Release methods remain legacy-only. Device.GetRuntimeMetricsAsync is read-only. Native USB blocking does not stop the main watchdog from attempting lease expiry; hardware calls can still fail or block, no hard real-time release guarantee. No actual physical controller tests yet.

Phase 8C: screenshot uses negotiated capability, variable-length bounded JPEG envelope; `Screen.CaptureAsync` now handles SBP/2, no implicit capture. `Controller.SequenceBinaryAsync` requires a current lease, max 16 steps / 1000 ms, automatically neutralizes and releases upon completion; DeviceFault may mean partial execution. `diagnose --screenshot` reports size/hash only, not image contents. Hardware service and real JPEG decoding remain unverified.

## Experimental Freeze ownership (ACNH research branch)
Explicit firmware config suffix `-write-freeze` or `-write-hid-freeze` after wifi2/usb2/dual2; SDK transport constructor requires allowWrites and allowFreeze. Capability 8192 also requires DeviceIdentity and WriteAck and max payload at least 69664. Default configurations do not expose Freeze.
Commands 64 Identity, 65 Ownership, 66 Map, 67 Snapshot. Identity bind is explicit and only once on an empty idle map, observe never binds. Ownership and map operations use shared generation CAS. Snapshot is a fixed 69664-byte response: 48-byte map ACK, 255 16-byte metadata slots and 65536-byte packed data, unused bytes zero. All operations run under freezeMutex. Mutating request with lost/malformed ACK faults the connection; observe before considering any subsequent mutation. No automatic replay or Legacy fallback. Experimental, not hardware validated.
