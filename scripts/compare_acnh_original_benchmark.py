"""Compare exact DLL ABBA rounds. Failure and missing samples are never speedups."""
import json, pathlib, statistics, sys
root = pathlib.Path(sys.argv[1])
rounds = [json.loads((root / f"{i:02d}-{name}.json").read_text()) for i,name in enumerate(("original","candidate","candidate","original"),1)]
assert all(r["environment"] == "offline_loopback" and r["hardware_verified"] is False for r in rounds)
assert rounds[0]["sdk_sha256"] == rounds[3]["sdk_sha256"] and rounds[1]["sdk_sha256"] == rounds[2]["sdk_sha256"]
assert rounds[0]["sdk_sha256"] != rounds[1]["sdk_sha256"]
index = [{r["scenario"]:r for r in x["results"]} for x in rounds]
assert all(x.keys() == index[0].keys() for x in index)
rows = []
for name in index[0]:
    rs = [x[name] for x in index]
    valid = all(r["status"] == "pass" and r["completed_samples"] == r["requested_samples"] for r in rs)
    old = statistics.median([rs[i]["p95_us"] for i in (0,3)]) if valid else None
    new = statistics.median([rs[i]["p95_us"] for i in (1,2)]) if valid else None
    rows.append(dict(scenario=name, bytes=rs[0]["bytes"], comparable=valid, original_p95_us=old, candidate_p95_us=new, speedup=old/new if valid and new else None, rounds=rs))
report = dict(schema=1,hardware_verified=False,original_sha256=rounds[0]["sdk_sha256"],candidate_sha256=rounds[1]["sdk_sha256"],aggregation="median of two round p95 summaries",results=rows)
(root/"compare.json").write_text(json.dumps(report,indent=2))
for r in rows: print(r["scenario"],r["comparable"],r["speedup"])
# A completed diagnostic may contain failures; never declare performance acceptance.
print("All scenarios comparable:", all(r["comparable"] for r in rows))
