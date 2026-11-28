# Read-only SBP/2 synthetic device
On Linux, from repository root:
```bash
cc -std=c11 -Wall -Wextra -Werror -I firmware/botbase/sys-botbase/source simulator/sbp2_simulator.c firmware/botbase/sys-botbase/source/{sbp2_frame,sbp2_session,request_runtime,memory_plan,wire,performance_metrics}.c -o /tmp/sbp2-simulator
python3 simulator/serve_sbp2.py /tmp/sbp2-simulator --port 6001
```
Only listens on loopback. Reuses actual C frame/session/dispatcher and memory planner with synthetic read-only memory and two pointer slots. Fixed synthetic PID 42, title 0100000000000001, version 7, build prefix 0123456789ABCDEF, main 0x10000000, heap 0x20000000; both mappings 4 MiB. Address low byte pattern, pointer overlays at main+16 -> main+0x1000 and main+0x1010 -> heap+0x1000. No Switch, USB driver, HID, writes, save operations or legacy simulator. Use PlatformTcp2 at 127.0.0.1:6001. CI smoke runs three known-hash fixtures. Synthetic measurements are not device results.
