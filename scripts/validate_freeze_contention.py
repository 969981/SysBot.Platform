"""Strict validation of the host-only Freeze contention matrix."""
import hashlib
import itertools
import json
import math
import sys
from pathlib import Path

path, profile, dll = Path(sys.argv[1]), sys.argv[2], Path(sys.argv[3])
r = json.loads(path.read_text())
assert r["schema"] == 1 and r["profile"] == profile
assert r["environment"] == "host_tcp_pthread_freeze_contention_synthetic_memory"
assert r["hardware_verified"] is False and r["production_runtime_dispatch_verified"] is False
assert r["assembly_sha256"] == hashlib.sha256(dll.read_bytes()).hexdigest().upper()
assert r["freeze_blocks"] == 255 and r["freeze_block_bytes"] == 4096
assert r["worker_requested_sleep_us"] == 1000
expected = set(itertools.product((False,True),(False,True),(0,2000),(16384,65536,262144)))
seen = set()
for row in r["rows"]:
    key = (row["batch"],row["unlock"],row["sink_delay_us"],row["payload_bytes"])
    assert key in expected and key not in seen
    seen.add(key)
    assert row["profile"] == profile and row["verified"] is True
    assert row["warmup"] == 8 and row["iterations"] == 32
    assert all(math.isfinite(row[k]) and row[k] >= 0 for k in ("mean_us","p50_us","p95_us","p99_us"))
    assert row["p50_us"] <= row["p95_us"] <= row["p99_us"]
    s = row["server"]
    assert s["verified"] is True and s["commands"] == 40 and s["elapsed_ns"] > 0
    assert s["freeze_cycles"] > 0 and s["live_response_bytes"] == 0
    assert s["freeze_write_callbacks"] == s["freeze_cycles"] * (16 if row["batch"] else 255)
    assert s["freeze_bytes"] == s["freeze_cycles"] * 255 * 4096
    for who in ("worker","read"):
        assert 0 <= s[f"{who}_max_wait_ns"] <= s[f"{who}_wait_ns"]
        assert s[f"{who}_hold_ns"] >= 0
    assert 0 <= s["read_max_hold_ns"] <= s["read_hold_ns"]
assert seen == expected and len(r["rows"]) == 24
print(f"{profile}: 24 exact rows; 960 read snapshots; all freeze callbacks/bytes and buffer release verified; hardware_verified=false")
