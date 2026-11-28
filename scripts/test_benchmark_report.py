import csv
import json
import math
import pathlib
import sys

root = pathlib.Path(sys.argv[1])
report = json.loads((root / "benchmark.json").read_text(encoding="utf-8"))
assert report["schema"] == 1 and report["environment"] == "offline_simulation"
assert report["hardware_verified"] is False and report["read_only"] is True
rows = report["results"]
expected = {(scenario, size) for scenario in ("tcp_hex_codec", "usb_frame_codec", "tcp_sdk_read") for size in (8, 16, 17, 32, 64, 344, 448, 1024, 4096, 65536)}
expected |= {("tcp_sdk_multi", 64), ("tcp_sdk_pointer_read", 32), ("tcp_nodelay", 4096), ("tcp_nodelay_256k", 4096), ("command_encode_only", len("pokeMain 0x0000000000000100 0x")+8192+2)}
expected |= {("multi_encode_only", len("peekMainMulti"+ "".join(f" 0x{x:016X} 16" for x in (0x100,0x200,0x300,0x400))+"\r\n")), ("pointer_encode_only", len("pointerPeek 32 16 32 48\r\n"))}
expected |= {(scenario, size) for scenario in ("tcp_legacy_chunk_default", "tcp_legacy_chunk_optin") for size in (5000, 8193)}
expected |= {(scenario, size) for scenario in ("usb_sdk_read", "usb_sdk_read_optin") for size in (344, 448, 65536)}
expected |= {(scenario, size) for scenario, size in (("usb_sdk_multi", 64), ("usb_sdk_pointer", 32), ("usb_sdk_multi_optin", 64), ("usb_sdk_pointer_optin", 32))}
assert len(rows) == len(expected)
assert {(r["scenario"], r["bytes"]) for r in rows} == expected
for row in rows:
    assert row["iterations"] > 0
    assert all(math.isfinite(row[k]) and row[k] >= 0 for k in ("p50_us","p95_us","p99_us","mean_us","mib_per_second"))
    assert row["p50_us"] <= row["p95_us"] <= row["p99_us"]
    assert (row["allocated_bytes"] is None) == row["scenario"].startswith(("tcp_sdk_", "tcp_nodelay", "tcp_legacy_chunk_", "usb_sdk_"))
with (root / "benchmark.csv").open(encoding="utf-8", newline="") as f:
    assert len(list(csv.DictReader(f))) == len(rows)
assert "Not hardware verified" in (root / "benchmark.md").read_text(encoding="utf-8")
print("Offline benchmark report validated; no hardware/performance claim.")
