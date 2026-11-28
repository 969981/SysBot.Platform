"""Validate host-only benchmark evidence. Never authorize publication."""
import hashlib,itertools,json,math,re,sys
from pathlib import Path
root,commit,out=Path(sys.argv[1]),sys.argv[2],Path(sys.argv[3])
assert re.fullmatch(r"[a-f0-9]{40}",commit)
versions=("acnh2026","platform-v25","platform-rc2")
old_hash="A76F030516F002E6544079BC6DDCD6D4AC4FA836BF6A27619DEC6ADB0F1631E5"
def sha(s):return isinstance(s,str) and bool(re.fullmatch(r"[0-9A-Fa-f]{64}",s))
def load(folder,name,environment):
    p=root/folder
    assert (p/"commit.txt").read_text().strip()==commit,folder
    report=json.loads((p/name).read_text())
    assert report["schema"]==1 and report["environment"]==environment and report["hardware_verified"] is False
    return report
def number(x):return type(x) in (int,float) and math.isfinite(x) and x>=0
def check(rows,keys,expected,warmup,iters):
    actual=[tuple(r[k] for k in keys) for r in rows]
    assert len(actual)==len(set(actual)) and set(actual)==set(expected)
    for r in rows:
        assert r["verified"] is True and r["warmup"]==warmup and r["iterations"]==iters
        assert all(number(r[k]) for k in ("mean_us","p50_us","p95_us","p99_us"))
        assert r["p50_us"]<=r["p95_us"]<=r["p99_us"]
def same_payload(rows,group_keys,hash_key):
    for _,g in itertools.groupby(sorted(rows,key=lambda r:tuple(r[k] for k in group_keys)),key=lambda r:tuple(r[k] for k in group_keys)):
        hashes={r[hash_key] for r in g}
        assert len(hashes)==1 and sha(next(iter(hashes)))
packaged_hash=hashlib.sha256(Path(sys.argv[4]).read_bytes()).hexdigest().upper() if len(sys.argv)==5 else None
summary=[]
for os in ("windows-latest","ubuntu-latest"):
    enc=load("legacy-rc2-"+os,"encoder-comparison.json","host_offline_command_encoder")
    tcp=load("legacy-rc2-"+os,"tcp-loopback-comparison.json","localhost_tcp_synthetic")
    usb=load("usb-worker-"+os,"comparison.json","synthetic_usb_endpoint")
    check(enc["rows"],("version","payload_bytes","crlf"),itertools.product(versions,(8,32,256,1024,4096),(False,True)),50,200)
    same_payload(enc["rows"],("payload_bytes","crlf"),"wire_sha256")
    assert all(number(r["allocated_bytes"]) for r in enc["rows"])
    assemblies={a["Name"]:a["Sha256"] for a in enc["assemblies"]}
    assert set(assemblies)==set(versions) and all(sha(v) for v in assemblies.values()) and assemblies["acnh2026"].upper()==old_hash
    scenarios=[("main_read",n) for n in (8,256,4096,16384)]+[("multi_read",512),("pointer_read",256),("pixel_peek_synthetic",16384)]
    check(tcp["rows"],("version","scenario","payload_bytes"),((v,s,n) for v in versions for s,n in scenarios),20,50)
    same_payload(tcp["rows"],("scenario","payload_bytes"),"payload_sha256")
    assert tcp["client_chunk_bytes"]==4096 and tcp["base_delay"]==0 and tcp["client_tcp_no_delay"] is True and tcp["server_tcp_no_delay"] is True and tcp["server_response_coalesce"] is False and tcp["native_mode"] is None
    for r in tcp["rows"]:
        assert r["dll_sha256"]==assemblies[r["version"]]
        assert r["commands_per_operation"]==(4 if r["scenario"]=="main_read" and r["payload_bytes"]==16384 else 1)
    check(usb["rows"],("mode","delay_ms","concurrency","payload_bytes"),itertools.product(("dedicated","threadpool"),(0,1),(1,8),(8,256,4096)),16,128)
    assert sha(usb["assembly_sha256"]) and usb["endpoint_fragment_bytes"]==64
    assert usb["assembly_sha256"].upper()==assemblies["platform-rc2"].upper(), "USB and TCP must measure the same candidate bytes"
    if packaged_hash:assert assemblies["platform-rc2"].upper()==packaged_hash, "Candidate benchmark does not use packaged DLL"
    for r in usb["rows"]:
        assert number(r["operations_per_second"]) and r["operations_per_second"]>0 and number(r["mib_per_second"]) and r["mib_per_second"]>0
        assert r["endpoint_thread_count"]>=1
        if r["mode"]=="dedicated":assert r["endpoint_thread_count"]==1
    summary.append({"os":os,"encoder_rows":len(enc["rows"]),"tcp_rows":len(tcp["rows"]),"usb_rows":len(usb["rows"]),"assembly_sha256":assemblies,"usb_assembly_sha256":usb["assembly_sha256"]})
result={"schema":1,"commit":commit,"host_performance_evidence_complete":True,"hardware_verified":False,"publish_allowed":False,"review_only":True,"platforms":summary,"packaged_sdk_sha256":packaged_hash,"packaged_sdk_tested":packaged_hash is not None,"remaining_gates":["review latency and throughput results","core regression and API checks","HOME-Live candidate acceptance","physical USB pacing and worker validation","physical Switch and licensing review"]}
out.write_text(json.dumps(result,indent=2)+"\n");print(out.read_text())
