# RC2 legacy optimization development

Base 9db76dd: assembly audit run 46117350896 succeeded; original DLL SHA256 A76F030516F002E6544079BC6DDCD6D4AC4FA836BF6A27619DEC6ADB0F1631E5. Actual decompiled RegionScreenshotComparer.GetColorOfRect returns integer channel means; Compare uses inclusive lower/upper bounds, CompareRange is integer Manhattan distance. MultiRangeCompare short-circuits on first failure. New independent legacy RGB mode uses truncation, inclusive bounds, same-frame short-circuit and no Clone/Crop. Valid regions only; intentional 1..64 rule bound, tolerance validation, no old ImageSharp ABI or alpha semantics guarantee. Float/reference-pixel modes remain unchanged.

OPT-001/002: direct ASCII encoding of Poke/PokeMain/PokeAbsolute/PointerPoke; ToHex helper uses Convert.ToHexString. Existing signatures and wire text preserved. Offline benchmark uses actual fixed ACNH 2026, V2.5 and current candidate assemblies in separate load contexts; 5 sizes x 2 CRLF settings x 3 versions, 50 warmups and 200 samples per row, validates every command byte, allocation + latency report. Not a full transport or hardware benchmark.
OPT-003: chunked legacy TCP read writes decoded bytes directly into final destination; keeps existing chunk sizes, pacing, frame validation, deadline and gate. No extra per-chunk result copy.
OPT-004: explicit experimental InitialReadDelayMilliseconds 0/1 for legacy USB; default 1 unchanged; mock fragmented read and fault tests for both. Physical comparison pending.
OPT-005: dedicated USB worker deferred; requires lifetime/cancellation/queue ownership and driver tests.
OPT-006: binary batch encoder writes records into final buffer instead of temporary 12-byte arrays. Public ordered ranges API and dictionary replacement deferred.
OPT-007/008: incremental HEX screenshot decoding with carried odd digit, pooled 8KiB receive buffer cleared on return, binary accumulator and one final exact output copy; preserves wire cap, LF/hex validation and fault isolation. Accumulator still grows; no claim of zero-copy. Existing pre-capture delay unchanged.
OPT-009: integer RGB mean + inclusive bounds + distance + multi-region match implemented and adapter entry point added.
OPT-010: true three-DLL command encoder benchmark submitted; transport loopback/device A/B pending.

This is RC2 development on existing V2.6 branch. Package version still 2.6.0-rc.1 until RC2 gates and versioned packaging migration; no new release or tag, no device writes, no ACNH consumer DLL replacement. New CI must pass.
