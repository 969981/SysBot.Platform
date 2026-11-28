"""Schema/aggregation fixtures only, not measured device data."""
import json,pathlib,subprocess,sys,tempfile
from compare_device_benchmarks import PROFILES
with tempfile.TemporaryDirectory() as d:
    root=pathlib.Path(d)
    report={"schema":1,"environment":"device_endpoint_unverified","exit_code":0,"all_cases_passed":True,"read_only":True,"hardware_verified":False,"fixture_sha256":"test-only","title_id":"test","title_version":1,"expected_build_id":"test","warmup_iterations":3,"runtime":"test","os":"test","sdk_build":"test","results":[{"name":"main","bytes":64,"iterations":100,"mean_us":100,"p50_us":80,"p95_us":120,"p99_us":150,"mib_per_second":0.61}]}
    paths=[]
    for profile in PROFILES:
        path=root/(profile+".json");path.write_text(json.dumps(dict(report,profile=profile)));paths.append(str(path))
    def run(items,ok=True):
        out=root/"out"
        p=subprocess.run([sys.executable,"scripts/compare_device_benchmarks.py",*items,"--output",str(out),"--source-kind","synthetic"],capture_output=True,text=True)
        assert (p.returncode==0)==ok,(p.stdout,p.stderr)
        return json.loads((out/"comparison.json").read_text()) if ok else None
    full=run(paths)
    assert not full["missing_profiles"] and len(full["rows"])==7 and not full["hardware_verified"]
    assert full["source_kind_user_declared"]=="synthetic"
    assert len(run(paths[:1])["missing_profiles"])==6
    run([paths[0],paths[0]],False)
    path=pathlib.Path(paths[-1])
    for mutation in ({"fixture_sha256":"different"},{"environment":"other"},{"all_cases_passed":False}):
        path.write_text(json.dumps(dict(report,profile=PROFILES[-1])|mutation));run(paths,False)
    path.write_text(json.dumps(dict(report,profile=PROFILES[-1],results=[dict(report["results"][0],iterations=99)])));run(paths,False)
print("Seven-profile comparison accepts matching reports and rejects inconsistent fixtures")
