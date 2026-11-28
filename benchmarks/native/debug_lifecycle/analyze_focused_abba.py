#!/usr/bin/env python3
"""Offline focused-report validation. Never attests a boot or reads a device."""
import argparse,hashlib,json,statistics
from pathlib import Path
from analyze_device_report import require,natural,counter,SIZES,STAGES
from decode_kernel_collector import decode
READS=64
BASELINE="e39005ae7a58b054ae517fec00af1bcdbaea7a4d"
IMAGES={"enabled":"c06413e03dd8ee7200ac0b1e188bc2b96fe389e299e6f128df228bb93d68c125",
"disabled":"88f2b8dc188d6fdbfdc6514b3de080435f026f19eb38c9476ceac96ddff4ffa9"}
def digest(raw):return hashlib.sha256(raw).hexdigest()
def load_report(raw):
    require(len(raw)<=2**20,"report size")
    h,r,f=[json.loads(line) for line in raw.splitlines()]
    require(h["schema"]=="DHL-focused-header-v1" and h["hardware_verified"] is False,"header")
    size,batch,hz=h["size"],h["batch"],h["tick_hz"]
    require(size in SIZES and batch in (1,4,16,64) and h["reads"]==READS,"trial settings")
    require(natural(hz) and hz>0 and natural(h["hos_version"]),"clock")
    require(f=={"schema":"DHL-device-footer","success":True},"incomplete report")
    require(r["schema"]=="DHL2-research" and r["unit"]=="raw_ticks" and r["hardware_verified"] is False and r["success"] is True,"trial status")
    require(r["read_size"]==size and r["batch"]==batch and r["completed"]==r["requested_reads"]==READS and r["verified_bytes"]==size*READS,"fixture counts")
    n=READS//batch
    t=r["stages"]
    require(set(t)==set(STAGES),"stage set")
    for k,c in zip(STAGES,(n,n,n+2*READS,READS,n,1)):counter(t[k],c)
    counter(r["calibration"],128)
    require(t["total"]["ticks"]>0 and sum(t[k]["ticks"] for k in STAGES[:-1])<=t["total"]["ticks"],"stage totals")
    return h,r
def correlate(report,snapshot):
    h,r=report
    k=decode(snapshot,h["tick_hz"],"read")
    require(k["reserved"]==READS and not k["overflow"],"collector saturated/incomplete; fresh boot required")
    user=r["stages"]["read"]["samples"]
    for j,x in enumerate(k["records"]):
        t=x["stages"]
        require(x["success"] and x["total_ticks"]<=user[j],"serial ordinal timing mismatch")
        require(t["debug_lock"]["calls"]==1 and t["page_lock"]["calls"]>=1 and t["traversal"]["calls"]>=1,"missing kernel path")
        require(t["read_cache"]["calls"]>=1 and t["read_copy"]["calls"]>=1,"missing data stages")
        require(t["read_cache"]["attempted_bytes"]==t["read_copy"]["attempted_bytes"]==h["size"],"kernel byte mismatch")
        require(not t["read_cache"]["failed"] and not t["read_copy"]["failed"],"failed kernel data stage")
    return k
def combine(trials,metadata,synthetic=False):
    require([t[0] for t in trials]==["disabled","enabled","enabled","disabled"],"ABBA order")
    require(metadata["baseline"]==BASELINE,"baseline")
    require(all(isinstance(metadata[k],str) and metadata[k].strip() for k in ("device_model","hos","atmosphere","conditions","runner_sha256")),"operator metadata")
    require(len(metadata["runner_sha256"])==64 and all(c in "0123456789abcdef" for c in metadata["runner_sha256"]),"runner hash")
    require(len({t[1] for t in trials})==4 and all(t[1] for t in trials),"distinct boot labels")
    reports=[load_report(t[3]) for t in trials]
    h=reports[0][0]
    require(all(x[0]==h for x in reports),"different trial settings or clocks")
    results=[]
    for (profile,boot,image,raw,snapshot),(header,row) in zip(trials,reports):
        require(image==IMAGES[profile],"wrong claimed kernel image")
        require((snapshot is not None)==(profile=="enabled"),"enabled snapshot required; disabled has none")
        k=correlate((header,row),snapshot) if snapshot is not None else None
        stage=row["stages"];hz=h["tick_hz"]
        us=lambda ticks:ticks*1e6/hz
        result={"profile":profile,"boot_label":boot,"claimed_image_sha256":image,"report_sha256":digest(raw),
            "mean_read_svc_us":us(stage["read"]["ticks"]/READS),"mean_attach_us":us(stage["attach"]["ticks"]/stage["attach"]["calls"]),
            "mean_close_us":us(stage["close"]["ticks"]/stage["close"]["calls"]),"total_trial_us":us(stage["total"]["ticks"])}
        if k:
            result["snapshot_sha256"]=k["sha256"]
            result["kernel_mean_us"]={key:us(statistics.mean(x["stages"][key]["ticks"] for x in k["records"])) for key in k["records"][0]["stages"]}
            result["kernel_total_mean_us"]=us(statistics.mean(x["total_ticks"] for x in k["records"]))
            result["kernel_unattributed_mean_us"]=us(statistics.mean(x["unattributed_ticks"] for x in k["records"]))
            result["kernel_clock_pair_mean_us"]=us(statistics.mean(x["calibration"]["sum"]/8 for x in k["records"]))
        results.append(result)
    if not synthetic:
        require(len({x["report_sha256"] for x in results})==4,"duplicate device reports")
        require(results[1]["snapshot_sha256"]!=results[2]["snapshot_sha256"],"duplicate snapshots")
    a=statistics.mean(results[i]["mean_read_svc_us"] for i in (0,3))
    b=statistics.mean(results[i]["mean_read_svc_us"] for i in (1,2))
    require(a>0,"zero baseline")
    return {"schema":"DHL-focused-abba-v1","hardware_verified":False,"provenance":"synthetic_fixture" if synthetic else "operator_supplied_unattested",
            "metadata":metadata,"settings":h,"runs":results,"read_svc_overhead_ratio":b/a-1,
            "limitations":["Boot and kernel image identity are operator claims, not hardware attestation.",
            "Ordinal matching assumes fresh boot, one serial trial and no other matching requests; no request ID in collector.",
            "Raw ticks not overhead-subtracted; two trials per arm, not statistical significance.",
            "No write, contention or full-matrix kernel profiling in focused mode."]}
def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("manifest",type=Path);p.add_argument("--output",type=Path,required=True);a=p.parse_args()
    try:
        m=json.loads(a.manifest.read_text());base=a.manifest.parent
        def read(path,bound):
            q=base/path
            require(not q.name.endswith(".tmp") and q.stat().st_size<=bound,"temporary/oversized evidence")
            return q.read_bytes()
        trials=[(x["profile"],x["boot_label"],x["image_sha256"],read(x["report"],2**20),
                 read(x["snapshot"],47120) if x.get("snapshot") else None) for x in m["runs"]]
        out=combine(trials,m["metadata"])
    except (ValueError,KeyError,TypeError,IndexError,OSError,ZeroDivisionError) as e:p.error(str(e))
    if a.output.resolve()==a.manifest.resolve() or any(a.output.resolve()==(base/x[k]).resolve() for x in m["runs"] for k in ("report","snapshot") if x.get(k)):
        p.error("cannot overwrite input evidence")
    a.output.write_text(json.dumps(out,indent=2,allow_nan=False)+"\n")
if __name__=="__main__":main()
