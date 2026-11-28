"""Validate complete paired host-only USB variant reports against built DLL."""
import hashlib
import itertools
import json
import math
import sys
from pathlib import Path

root, profile, dll = Path(sys.argv[1]), sys.argv[2], Path(sys.argv[3])
assert profile in {"modern-v26", "legacy-v252", "acnh-legacy-rc4", "rc4-modern-diagnostic"}
digest = hashlib.sha256(dll.read_bytes()).hexdigest().upper()
scenarios = [("main_read", n) for n in (8, 256, 4096, 16384, 65536)]
scenarios += [("multi_read", 256), ("pointer_read", 256), ("pixel_peek_synthetic", 16384)]
expected = {(mode, skip, frag, name, size)
            for mode, skip, frag, (name, size) in itertools.product(
                ("usb", "usb-fast"), (False, True), (64, 4096), scenarios)}
assert len(expected) == 64
paired = {}
for copy_mode in ("copy", "direct"):
    report = json.loads((root / f"report-{copy_mode}.json").read_text())
    assert report["schema"] == 1
    assert report["environment"] == "host_native_legacy_usb_frame_synthetic_endpoint"
    assert report["profile"] == profile and report["assembly_sha256"] == digest
    assert report["endpoint_copy_mode"] == copy_mode
    assert report["hardware_verified"] is False and report["firmware_sleep_executed"] is False
    assert report["mutation_profiles"] == 8
    rows = {}
    for r in report["rows"]:
        key = (r["mode"], r["sdk_skip_read_delay"], r["fragment_bytes"],
               r["scenario"], r["payload_bytes"])
        assert key not in rows and key in expected
        assert r["profile"] == profile and r["verified"] is True
        assert r["warmup"] == 8 and r["iterations"] == 32
        assert r["host_write_calls"] == 80
        assert r["host_read_calls"] == 40 * (1 + math.ceil(r["payload_bytes"] / r["fragment_bytes"]))
        assert r["planned_firmware_sleep_ns"] == (0 if r["mode"] == "usb-fast" else 2_000_000_000)
        for field in ("mean_us", "p50_us", "p95_us", "process_allocated_bytes_per_measured_operation"):
            assert type(r[field]) in (int, float) and math.isfinite(r[field]) and r[field] >= 0
        assert r["p50_us"] <= r["p95_us"]
        rows[key] = r
    assert set(rows) == expected
    paired[copy_mode] = rows
print(f"{profile}: 128 rows, exact DLL {digest}, both endpoint copy modes verified; hardware_verified=false")
