import json, math, pathlib, sys
r=json.loads(pathlib.Path(sys.argv[1]).read_text())
assert r["environment"]=="native_synthetic" and r["hardware_verified"] is False
assert len(r["write_batch"])==6 and {x["items"] for x in r["write_batch"]}=={1,4,40}
a,b=r["pointer_prefix"]
assert (a["reuse"],b["reuse"])==(False,True) and (a["dereferences_per_batch"],b["dereferences_per_batch"])==(120,42)
c=r["concurrency"];m=r["memory"]
assert c["clients"]==3 and c["admitted"]==c["completed"]==3*c["iterations_per_client"] and c["cancelled"]==0
assert 1<=c["peak_outstanding"]<=3 and 0<c["peak_reserved_bytes"]<=2097152
assert 0<m["peak_response_bytes"]<=2097152 and 0<m["peak_heap_response_bytes"]<=2097152
assert 0<m["peak_heap_request_bytes"]<=63384
assert all(m[k]==0 for k in ("live_response_bytes","live_heap_response_bytes","live_heap_request_bytes","response_allocation_failures"))
for x in r["write_batch"]+r["pointer_prefix"]+c["workers"]:
    assert all(math.isfinite(x[k]) and x[k]>=0 for k in ("mean_us","p50_us","p95_us","p99_us"))
    assert x["p50_us"]<=x["p95_us"]<=x["p99_us"]
for x in c["workers"]:
    assert x["reads"]+x["writes"]==c["iterations_per_client"] and x["writes"]>0
print("Native synthetic write/pointer/concurrency/lease report validated")
