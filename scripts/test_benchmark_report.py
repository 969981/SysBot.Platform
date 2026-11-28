import csv
import json
import math
import pathlib
import sys

root = pathlib.Path(sys.argv[1])
report = json.loads((root / "benchmark.json").read_text(encoding="utf-8"))
assert report["schema"] == 1 and report["environment"] == "offline_simulation"
assert report["hardware_verified"] is False and report["read_only"] is True
assert report["warmup_iterations"] == 20
rows = report["results"]
expected = {(scenario, size) for scenario in ("tcp_hex_scalar_reference", "tcp_hex_codec", "tcp_hex_into", "usb_frame_codec", "tcp_sdk_read", "sbp2_tcp_sdk_read", "sbp2_usb_sdk_read") for size in (8, 32, 1024, 4096, 65536, 1048576, 2097152)}
expected |= {("tcp_sdk_multi", 64), ("tcp_sdk_pointer_read", 32)}
assert len(rows) == len(expected)
assert {(r["scenario"], r["bytes"]) for r in rows} == expected
for row in rows:
    assert row["iterations"] > 0
    assert all(math.isfinite(row[k]) and row[k] >= 0 for k in ("p50_us","p95_us","p99_us","mean_us","mib_per_second"))
    assert row["p50_us"] <= row["p95_us"] <= row["p99_us"]
    assert (row["allocated_bytes"] is None) == (row["scenario"].startswith("tcp_sdk_") or row["scenario"].startswith("sbp2_"))
assert len(report["hex_ab"]) == 7
assert all(math.isfinite(x["speedup"]) and x["speedup"] >= 0 for x in report["hex_ab"])
with (root / "benchmark.csv").open(encoding="utf-8", newline="") as f:
    assert len(list(csv.DictReader(f))) == len(rows)
assert "Not hardware verified" in (root / "benchmark.md").read_text(encoding="utf-8")
print("Offline benchmark report validated; no hardware/performance claim.")
