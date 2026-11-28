"""Validate candidate-only read profiles and Freeze encode comparisons."""
import json, pathlib, statistics, sys
p=pathlib.Path(sys.argv[1])
r=json.loads(p.read_text())
assert r["environment"]=="offline_loopback" and r["hardware_verified"] is False
assert r["sdk_sha256"].lower()==p.with_name("candidate.sha256").read_text().strip()
rows=r["results"]
assert len(rows)==14 and len({x["scenario"] for x in rows})==14
expected={"default_4k_first","default_4k_last"}|{f"read_{k}k_{mode}" for k in (4,16,32,64) for mode in ("paced","skip_delay")}
assert {x["scenario"] for x in rows if not x["scenario"].startswith("freeze_")}==expected
assert len(r["encoding"])==4 and [x["name"] for x in r["encoding"]]==["legacy","fast","fast","legacy"]
ok=all(x["status"]=="pass" and x["completed_samples"]==x["requested_samples"] for x in rows)
assert all(len(x["samples_us"])==50 and len(x["allocated_bytes"])==50 for x in r["encoding"])
base=[x["p95_us"] for x in rows if x["scenario"].startswith("default_")]
baseline=statistics.median(base) if all(v is not None for v in base) else None
summary=[]
for x in rows:
    is_read=not x["scenario"].startswith("freeze_")
    summary.append(dict(scenario=x["scenario"],status=x["status"],p95_us=x["p95_us"],
                        speedup=baseline/x["p95_us"] if is_read and baseline and x["status"]=="pass" and x["p95_us"] else None))
enc={}
for name in ("legacy","fast"):
    a=[x for x in r["encoding"] if x["name"]==name]
    enc[name]=dict(p95_us=statistics.median(x["p95_us"] for x in a),allocated_bytes=statistics.median(v for x in a for v in x["allocated_bytes"]))
p.with_name("profile-summary.json").write_text(json.dumps(dict(hardware_verified=False,all_scenarios_pass=ok,baseline_p95_us=baseline,results=summary,encoding=enc),indent=2))
for x in summary: print(x)
print("Encoder CPU/allocations:",enc)
sys.exit(0 if ok else 1)
