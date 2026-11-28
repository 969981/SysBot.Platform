"""Compare matching offline or device reports; never certify hardware."""
import argparse,json,pathlib,math
p=argparse.ArgumentParser()
p.add_argument("baseline");p.add_argument("candidate");p.add_argument("--output",required=True)
a=p.parse_args()
def load(path): return json.loads(pathlib.Path(path).read_text(encoding="utf-8"))
x,y=load(a.baseline),load(a.candidate)
assert x["schema"]==y["schema"]==1 and x["environment"]==y["environment"]
for k in ("runtime","os","architecture","profile","transport","fixture_sha256","title_id","title_version","expected_build_id"):
    assert x.get(k)==y.get(k),f"Mismatch: {k}"
assert x["read_only"] and y["read_only"]
if x["environment"]!="offline_simulation":
    assert x["all_cases_passed"] and y["all_cases_passed"]
def index(report): return {(r.get("scenario",r.get("name")),r["bytes"]):r for r in report["results"]}
left,right=index(x),index(y)
assert left.keys()==right.keys(),"Scenario sets differ"
rows=[]
for key in sorted(left):
    b,c=left[key],right[key]
    assert b["iterations"]==c["iterations"]
    for r in (b,c):
        assert all(math.isfinite(r[k]) and r[k]>=0 for k in ("p50_us","p95_us","p99_us","mean_us","mib_per_second"))
    rows.append(dict(scenario=key[0],bytes=key[1],baseline_p95_us=b["p95_us"],candidate_p95_us=c["p95_us"],
                     p95_speedup=b["p95_us"]/c["p95_us"] if c["p95_us"] else None,
                     throughput_ratio=c["mib_per_second"]/b["mib_per_second"] if b["mib_per_second"] else None))
out=dict(schema=1,environment=x["environment"],hardware_verified=False,baseline_sdk=x.get("sdk_build"),candidate_sdk=y.get("sdk_build"),baseline_commit=x.get("source_commit"),candidate_commit=y.get("source_commit"),results=rows)
pathlib.Path(a.output).write_text(json.dumps(out,indent=2),encoding="utf-8")
