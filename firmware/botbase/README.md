# Platform Botbase V2.5 preview

GPL-3.0 source derived from the pinned Koi USB-Botbase snapshot. See [development guide](../../docs/development/FIRMWARE.md). Not hardware verified.

Package version: `2.5.0-preview.1`; wire `getVersion`: `2.5`; extension protocol: `1`. See [V2.5 changes](../../docs/development/V2.5.md). The package manifest records the independent release version; the legacy wire identity is unchanged.

## V2.6 development candidate: SBP/2
Existing `wifi` and `usb` configurations remain legacy. Opt-in `wifi2` / `usb2` select raw SBP/2 read-only transport (not dual mode). See [binary transport guide](../../docs/protocol/SBP2_TRANSPORT.md). The candidate is not hardware verified; package version remains the accepted V2.5 baseline until V2.6 release.
