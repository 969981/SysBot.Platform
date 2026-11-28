#!/usr/bin/env python3
"""Validate full DHL device JSONL and summarize paired trials without certifying hardware."""
import argparse
import hashlib
import json
import statistics
from pathlib import Path

SIZES=(8,344,448,4096,16384,65536)
STAGES=("pid","attach","verify","read","close","total")
def require(ok, message):
    if not ok: raise ValueError(message)
def natural(x):
    return type(x) is int and 0<=x<2**64
def counter(c, calls):
    require(c["calls"]==calls and c["failures"]==0,"counter calls/failures")
    v=c["samples"]
    require(c["sample_count"]==len(v)==calls and c["truncated"] is False,"incomplete samples")
    require(all(natural(x) for x in v) and calls>0,"invalid samples")
    v=sorted(v)
    require(c["ticks"]==sum(v) and c["min"]==v[0] and c["max"]==v[-1],"counter mismatch")
    require(c["quantiles"]=={f"p{p}":v[(p*calls+99)//100-1] for p in (50,95,99)},"quantile mismatch")
def validate_lifecycle(row,size,batch):
    require(row["schema"]=="DHL2-research" and row["unit"]=="raw_ticks","lifecycle schema")
    require(row["hardware_verified"] is False and row["success"] is True,"lifecycle status")
    require(row["read_size"]==size and row["batch"]==batch and row["requested_reads"]==row["completed"]==256 and row["verified_bytes"]==256*size,"fixture counts")
    n=256//batch
    require(set(row["stages"])==set(STAGES),"stage set")
    for key,calls in zip(STAGES,(n,n,n+512,256,n,1)):
        counter(row["stages"][key],calls)
    counter(row["calibration"],128)
    t=row["stages"]
    require(t["total"]["ticks"]>0 and sum(t[k]["ticks"] for k in STAGES[:-1])<=t["total"]["ticks"],"overlapping/impossible stage totals")
def analyze(rows):
    require(len(rows)==104,"expected complete header, 102 trials and footer")
    h=rows[0]
    require(h["schema"]=="DHL-device-header" and h["hardware_verified"] is False,"header")
    hz=h["tick_hz"]
    require(natural(hz) and hz>0 and natural(h["hos_version"]),"clock/header")
    require(rows[-1]=={"schema":"DHL-device-footer","success":True},"missing success footer")
    def us(t):return t*1_000_000/hz
    def average(v):return statistics.mean(v)
    def speed(a,b):return average(a)/average(b)
    def life_summary(group):
        totals=[x["stages"]["total"]["ticks"] for x in group]
        counts={k:sum(x["stages"][k]["calls"] for x in group) for k in STAGES}
        ticks={k:sum(x["stages"][k]["ticks"] for x in group) for k in STAGES}
        return {"mean_trial_us":us(average(totals)),
                "mean_read_svc_us":us(ticks["read"]/counts["read"]),
                "mean_attach_us":us(ticks["attach"]/counts["attach"]),
                "mean_close_us":us(ticks["close"]/counts["close"]),
                "attach_close_share":(ticks["attach"]+ticks["close"])/ticks["total"],
                "verified_mib_s":sum(x["verified_bytes"] for x in group)*hz/ticks["total"]/2**20,
                "read_p95_us_by_trial":[us(x["stages"]["read"]["quantiles"]["p95"]) for x in group]}
    out=[]
    idx=1
    for size in SIZES:
        m=rows[idx];idx+=1
        require(m["schema"]=="DHL-memcpy-control" and m["hardware_verified"] is False and m["size"]==size and m["calls"]==256,"memcpy schema")
        require(all(natural(m[k]) for k in ("min","max","ticks")) and m["min"]*256<=m["ticks"]<=m["max"]*256,"memcpy counters")
        comparisons=[]
        for batch in (4,16,64):
            g=rows[idx:idx+4];idx+=4
            for row,b in zip(g,(1,batch,batch,1)):validate_lifecycle(row,size,b)
            a,b=life_summary([g[0],g[3]]),life_summary(g[1:3])
            comparisons.append({"batch":batch,"baseline":a,"reused":b,"speedup":a["mean_trial_us"]/b["mean_trial_us"]})
        parallel=rows[idx:idx+4];idx+=4
        for q,n in zip(parallel,(1,2,2,1)):
            require(q["schema"]=="DHL-parallel" and q["hardware_verified"] is False and q["success"] is True and q["size"]==size and q["workers"]==n and q["completed"]==256,"parallel trial")
            require(q["cores"]==([3,-1] if n==1 else [3,2]),"core affinity")
            require(natural(q["wall_ticks"]) and q["wall_ticks"]>0,"parallel wall")
            v=q["worker_svc_ticks"]
            require(len(v)==2 and all(natural(x) and x<=q["wall_ticks"] for x in v) and (n==2 or v[1]==0),"worker timing")
        a=[parallel[i]["wall_ticks"] for i in (0,3)]
        b=[parallel[i]["wall_ticks"] for i in (1,2)]
        out.append({"size":size,"memcpy_mean_us":us(m["ticks"]/256),"lifecycle":comparisons,
            "parallel":{"single_mean_wall_us":us(average(a)),"dual_mean_wall_us":us(average(b)),"speedup":speed(a,b),
            "single_mib_s":256*size*hz/average(a)/2**20,"dual_mib_s":256*size*hz/average(b)/2**20}})
    require(idx==len(rows)-1,"unexpected records")
    return {"schema":"DHL-analysis-v1","hardware_verified":False,"tick_hz":hz,"hos_version":h["hos_version"],
            "comparisons":out,"limitations":["No hardware attestation. Raw tick conversion only.",
            "Two trials per ABBA arm; no significance claim. Worker SVC durations overlap.",
            "memcpy is an independent control; never subtract it to infer kernel cache cost."]}
def main():
    p=argparse.ArgumentParser()
    p.add_argument("input",type=Path);p.add_argument("--output",type=Path,required=True)
    p.add_argument("--synthetic-fixture",action="store_true",help="label a synthetic full-format fixture, not device evidence")
    a=p.parse_args()
    if a.input.name.endswith(".tmp"):p.error("incomplete temporary report")
    if a.input.resolve()==a.output.resolve():p.error("input/output must differ")
    if a.input.stat().st_size>16*1024*1024:p.error("report exceeds bound")
    raw=a.input.read_bytes()
    try:
        result=analyze([json.loads(line) for line in raw.splitlines()])
    except (ValueError,KeyError,TypeError,IndexError,ZeroDivisionError) as e:
        p.error(f"invalid report: {e}")
    result["input_sha256"]=hashlib.sha256(raw).hexdigest()
    result["provenance"]="synthetic_fixture" if a.synthetic_fixture else "unattested_device_format"
    a.output.write_text(json.dumps(result,indent=2,allow_nan=False)+"\n",encoding="utf-8")
if __name__=="__main__":main()
