# Botbase command reference (static draft)

Generated from wire-contract-draft.json. Encoder presence is not hardware verification.

| Command | Arguments | TCP reply | USB reply | Availability |
| --- | --- | --- | --- | --- |
| peek | ADDRESS LENGTH | hex bytes + LF | binary bytes | static candidate |
| peekAbsolute | ADDRESS LENGTH | hex bytes + LF | binary bytes | static candidate |
| peekMain | ADDRESS LENGTH | hex bytes + LF | binary bytes | static candidate |
| peekMulti | ADDRESS LENGTH [ADDRESS LENGTH ...] | concatenated hex + LF | concatenated binary | static candidate |
| peekAbsoluteMulti | ADDRESS LENGTH [ADDRESS LENGTH ...] | concatenated hex + LF | concatenated binary | static candidate |
| peekMainMulti | ADDRESS LENGTH [ADDRESS LENGTH ...] | concatenated hex + LF | concatenated binary | static candidate |
| poke | ADDRESS 0xHEXDATA | no normal ACK | no normal ACK | static candidate |
| pokeAbsolute | ADDRESS 0xHEXDATA | no normal ACK | no normal ACK | static candidate |
| pokeMain | ADDRESS 0xHEXDATA | no normal ACK | no normal ACK | static candidate |
| pointer | JUMP [JUMP ...] | 16 hex + LF | u64 LE | static candidate |
| pointerAll | JUMP [JUMP ...] FINAL_OFFSET | 16 hex + LF | u64 LE | static candidate |
| pointerRelative | JUMP [JUMP ...] FINAL_OFFSET | 16 hex + LF | u64 LE | static candidate |
| pointerPeek | LENGTH JUMP [JUMP ...] FINAL_OFFSET | hex bytes + LF | binary bytes | static candidate |
| pointerPeekMulti | LENGTH JUMPS FINAL_OFFSET [* LENGTH JUMPS FINAL_OFFSET ...] | concatenated hex + LF | concatenated binary | static candidate |
| pointerPoke | 0xHEXDATA JUMP [JUMP ...] FINAL_OFFSET | no normal ACK | no normal ACK | static candidate |
| click | BUTTON | no normal ACK | no normal ACK | static candidate |
| press | BUTTON | no normal ACK | no normal ACK | static candidate |
| release | BUTTON | no normal ACK | no normal ACK | static candidate |
| setStick | LEFT\|RIGHT X Y | no normal ACK | no normal ACK | static candidate |
| detachController | — | no normal ACK | no normal ACK | static candidate |
| clickCancel | — | no normal ACK | no normal ACK | static candidate |
| clickSeq | SEQUENCE | no normal ACK | no normal ACK | static candidate |
| key | KEY [KEY ...] | no normal ACK | no normal ACK | static candidate |
| keyMulti | KEY [KEY ...] | no normal ACK | no normal ACK | static candidate |
| keyMod | KEY MOD [KEY MOD ...] | no normal ACK | no normal ACK | static candidate |
| touch | X Y [X Y ...] | no normal ACK | no normal ACK | static candidate |
| touchDraw | X Y [X Y ...] | no normal ACK | no normal ACK | static candidate |
| touchHold | X Y MS | no normal ACK | no normal ACK | static candidate |
| touchCancel | — | no normal ACK | no normal ACK | static candidate |
| freeze | HEAP_OFFSET 0xHEXDATA | no normal ACK | no normal ACK | static candidate |
| unFreeze | HEAP_OFFSET | no normal ACK | no normal ACK | static candidate |
| freezeCount | — | hex count + LF | stdout only; no USB frame found | Koi USB known defect |
| freezeClear | — | no normal ACK | no normal ACK | static candidate |
| freezePause | — | no normal ACK | no normal ACK | static candidate |
| freezeUnpause | — | no normal ACK | no normal ACK | static candidate |
| pixelPeek | — | JPEG as hex + LF | JPEG binary | static candidate |
| screenOff | — | no normal ACK | no normal ACK | static candidate |
| screenOn | — | no normal ACK | no normal ACK | static candidate |
| getVersion | — | ASCII version + LF | NUL-terminated version | static candidate |
| getTitleID | — | 16 hex + LF | u64 LE | static candidate |
| getTitleVersion | — | 16 hex + LF | u64 LE | static candidate |
| getHeapBase | — | 16 hex + LF | u64 LE | static candidate |
| getMainNsoBase | — | 16 hex + LF | u64 LE | static candidate |
| getBuildID | — | 16 hex + LF | one byte (upstream size bug) | Koi USB known defect |
| getSystemLanguage | — | decimal + LF | native enum (width to verify) | static candidate |
| isProgramRunning | PROGRAM_ID | 0/1 + LF | native bool | static candidate |
| game | icon\|version\|rating\|author\|name | subcommand-specific | subcommand-specific | static candidate |
| charge | — | decimal + LF | native 32-bit integer | static candidate |
| fdCount | — | decimal + LF | native 32-bit integer | static candidate |
| configure | PARAM VALUE | no normal ACK | no normal ACK | static candidate |
| getSwitchTime | — | decimal POSIX or result + LF | native long or u16 result | Koi only |
| setSwitchTime | POSIX_SECONDS | decimal result + LF | u16 result; one rejection path int | Koi only |
| resetSwitchTime | — | decimal result + LF | u16 result | Koi only |
