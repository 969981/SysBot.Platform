import json, sys
from collections import Counter
from pathlib import Path

rows = [json.loads(line) for line in Path(sys.argv[1]).read_text().splitlines()]
assert len(rows) == 72
sizes = (8, 344, 448, 4096, 16384, 65536)
for i, size in enumerate(sizes):
    for j, batch in enumerate((4, 16, 64)):
        group = rows[(i*3+j)*4:(i*3+j+1)*4]
        assert [r["batch"] for r in group] == [1, batch, batch, 1]
        for r in group:
            assert r["schema"] == "DHL2-research" and r["unit"] == "raw_ticks"
            assert r["hardware_verified"] is False and r["success"] is True
            assert r["read_size"] == size and r["completed"] == r["requested_reads"] == 256
            assert r["verified_bytes"] == 256*size
            calls = (256+r["batch"]-1)//r["batch"]
            stages = r["stages"]
            assert stages["attach"]["calls"] == stages["close"]["calls"] == stages["pid"]["calls"] == calls
            assert stages["verify"]["calls"] == calls+512
            assert stages["read"]["calls"] == 256
            for c in [r["calibration"], *stages.values()]:
                values = sorted(c["samples"])
                assert c["calls"] == len(values) == c["sample_count"]
                assert not c["truncated"] and not c["failures"]
                assert c["ticks"] == sum(values) and c["min"] == values[0] and c["max"] == values[-1]
                assert c["quantiles"] == {f"p{p}":values[(p*len(values)+99)//100-1] for p in (50,95,99)}
assert len(Counter((r["read_size"],r["batch"]) for r in rows)) == 24
print("72 synthetic ABBA trials / 24 size-batch combinations verified; no physical measurements")
