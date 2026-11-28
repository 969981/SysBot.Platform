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
