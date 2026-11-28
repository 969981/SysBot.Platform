# V2.6 device diagnostics

Read-only CLI examples (replace IP, USB address and title with your own authorized device):
    sysbot diagnose --profile PlatformTcp2 --ip 192.0.2.10 --json
    sysbot diagnose --profile PlatformUsb2 --usb-address 1 --json --screenshot
CLI requests identity, negotiated capabilities, supported performance/runtime metrics and identity recheck. Optional screenshot reports JPEG byte length and SHA256 only; does not save or print image. Firmware capssc service may reject capture on an unpatched device; report failure, no bypass. Reports include hardware_certified=false. Do not expose unauthenticated device ports. Use existing benchmark-device with a verified fixture for latency/throughput; no automatic mutation or HID test. Physical dual2, sustained duration, controller neutralization, JPEG decode, write acknowledgement and persistence must be independently tested. Host-only CLI loopback smoke test exercises binary identity, metrics, screenshot and no mutation capability requests.

RC1 adds `sysbot soak-device --profile PlatformTcp2 --ip 192.0.2.10 --expected-title 0100000000000001 --duration-seconds 3600 --interval-ms 1000 --json` (replace example address/title). Polls identity and runtime metrics, optional explicit screenshot, records wall duration, sample latency percentiles, first/last counters and failure. No writes, HID, reconnect or retry. No whole-process hard timeout on a blocked USB driver; hardware_verified remains false. Use independently controlled authorized test hardware; no physical test executed in CI.
