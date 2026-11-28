"""Compare seven explicit profile reports. No missing data or hardware claims invented."""
import argparse,csv,json,math,pathlib
PROFILES=("OriginalTcp25","KoiTcp25","KoiUsb25","PlatformTcp1","PlatformUsb1","PlatformTcp2","PlatformUsb2")
def main():
    p=argparse.ArgumentParser();p.add_argument("reports",nargs="+",type=pathlib.Path);p.add_argument("--output",required=True,type=pathlib.Path)
    a=p.parse_args();reports={}
    for path in a.reports:
        r=json.loads(path.read_text(encoding="utf-8")); profile=r["profile"]
        if profile not in PROFILES or profile in reports or r.get("schema")!=1 or r.get("exit_code")!=0 or r.get("all_cases_passed") is not True or r.get("read_only") is not True:raise ValueError("Invalid, duplicate or failed report: "+str(path))
        reports[profile]=r
    if "OriginalTcp25" not in reports:raise ValueError("OriginalTcp25 reference required")
    baseline=reports["OriginalTcp25"]
    keys=("fixture_sha256","title_id","title_version","expected_build_id","warmup_iterations","runtime","os","sdk_build")
    def rows(r):
        result={x["name"]:x for x in r["results"]}
        if not result or len(result)!=len(r["results"]):raise ValueError("Duplicate or empty cases")
        for x in result.values():
            for k in ("mean_us","p50_us","p95_us","p99_us","mib_per_second"):
                if not isinstance(x[k],(int,float)) or not math.isfinite(x[k]) or x[k]<=0:raise ValueError("Invalid measured value")
        return result
    base=rows(baseline);out=[]
    for profile in PROFILES:
        if profile not in reports:continue
        r=reports[profile];cases=rows(r)
        if any(r.get(k)!=baseline.get(k) for k in keys) or cases.keys()!=base.keys():raise ValueError("Non-comparable report: "+profile)
        for name,x in cases.items():
            b=base[name]
            if (x["bytes"],x["iterations"])!=(b["bytes"],b["iterations"]):raise ValueError("Case size/iterations differ")
            out.append({"profile":profile,"case":name,"bytes":x["bytes"],"iterations":x["iterations"],"p50_us":x["p50_us"],"p95_us":x["p95_us"],"p99_us":x["p99_us"],"mean_us":x["mean_us"],"mib_per_second":x["mib_per_second"],"mean_speedup_vs_original":b["mean_us"]/x["mean_us"]})
    a.output.mkdir(parents=True,exist_ok=True)
    missing=[p for p in PROFILES if p not in reports]
    (a.output/"comparison.json").write_text(json.dumps({"schema":1,"hardware_verified":False,"fixture_sha256":baseline["fixture_sha256"],"missing_profiles":missing,"rows":out},indent=2),encoding="utf-8")
    with (a.output/"comparison.csv").open("w",newline="",encoding="utf-8") as f:
        w=csv.DictWriter(f,fieldnames=list(out[0]));w.writeheader();w.writerows(out)
    print("Profiles compared:",len(reports),"missing:",",".join(missing) or "none","; hardware not certified.")
if __name__=="__main__":main()
