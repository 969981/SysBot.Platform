# Strongly typed client and USB endpoint acceptance

## Baseline
PR #2 previous commit 057faf18cc98d1b70ca0e097a5b63c9b10e84196:
[push CI](https://github.com/969981/SysBot.Platform/actions/runs/46099487273) and
[PR CI](https://github.com/969981/SysBot.Platform/actions/runs/46099490554) both completed successfully.
This change continues the same feature branch; main and original firmware snapshots are unchanged.

## Typed SDK
```csharp
using SysBot.Base;

using var client = new SwitchClient(
    new SwitchConnectionConfig { Protocol = SwitchProtocol.WiFi, IP = "127.0.0.1" },
    BotbaseProfile.OriginalTcp25);
client.Connect();
string version = await client.Device.GetVersionAsync();
ulong title = await client.Device.GetTitleIdAsync();
int battery = await client.Device.GetBatteryPercentAsync();
```

Use a real authorized device address for deployment; the example is loopback.
Select KoiUsb25 with USB configuration for the physical USB driver.
The facade exposes Memory, Pointer, Device, Controller, Keyboard, Touch, Freeze,
Screen, Configuration and Clock. Existing connection interfaces remain available.
Clients default to read-only; allowMutation must be set explicitly for writes,
input, configuration, freeze and clock commands (including getSwitchTime).
One memory write is limited to 4 KiB; no ACK is invented. Readback and identity
verification are caller-owned. Never automatically replay mutations.

## Response contracts
| Semantic type | TCP | USB |
| --- | --- | --- |
| title ID/version, address, pointer | 16 HEX + LF | 8-byte LE |
| build ID | 16 HEX + LF (8 bytes, not full 32-byte BuildID) | known upstream defect: 1 byte; reject |
| language, rating, fdCount, charge | decimal + LF | native 32-bit LE |
| program running | 0 or 1 + LF | 1-byte boolean |
| version and game strings | bounded UTF-8 + LF | NUL-terminated; game fields fixed width 17/257/513 |
| freeze count | HEX + LF | upstream missing response; reject |
| game icon | bounded HEX + LF | reject: original outsize includes NACP, tail not initialized |
| screen image | bounded HEX + LF | binary JPEG |
| time query | decimal POSIX; zero ambiguous | int64 LE or uint16 failure |
| time mutations | 0/1 + LF | uint16 LE; set has 4-byte zero rejection path |

A complete response with wrong type fails decoding, not silently coerced.
TCP screen HEX is checked for odd length; screen facade checks JPEG envelope,
not full image decoding. Game text has separate bounded response sizes.
USB game icon refusal is grounded in Koi main.c: allocated outsize, fills
outsize - sizeof(nacp), sends outsize. Do not use the tail.
USB typed decoding is statically matched and tested in simulation, not hardware-verified.
Firmware error details remain ambiguous (no universal error frame).
TCP getSwitchTime zero cannot distinguish epoch from failure.
 
## USB endpoint
IUsbEndpointChannel abstracts Open, Close, Read, Write. LibUsbEndpointChannel is
the real driver implementation. SwitchUSBAsync/Sync accept an injected endpoint
while retaining existing constructors. FakeUsbEndpoint in the test project
models two request writes (length = payload + 2), one response frame, partial
reads, short writes, timeout, zero progress, disconnect/reset and cancellation.
The production transaction lock and frame codec are exercised without a Switch.
Fake is scripted, not a full firmware or libusb implementation.
Physical endpoint re-enumeration, stale responses after reconnect, driver behavior
and concurrent TCP lifecycle still require device validation. Do not reconnect
automatically after ambiguous writes. Connect/disconnect should be caller-coordinated.

## Remaining
- Physical USB and TCP acceptance, including metadata, screenshots and clock.
- Complete native error semantics and all invalid parameter variants (clickSeq
  grammar remains firmware-specific).
- Firmware capability detection and fixes for USB build ID, freeze count, icon.
- Full lifecycle races and real device identity/session negotiation.
- Common C firmware core, keeping both upstream snapshots unchanged.
