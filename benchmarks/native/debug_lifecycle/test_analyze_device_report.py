import copy,json,sys
from pathlib import Path
from analyze_device_report import analyze,SIZES
rows=[json.loads(l) for l in Path(sys.argv[1]).read_text().splitlines()]
out=[{"schema":"DHL-device-header","hardware_verified":False,"tick_hz":1000000,"hos_version":1}]
for i,size in enumerate(SIZES):
    out.append({"schema":"DHL-memcpy-control","hardware_verified":False,"size":size,"calls":256,"ticks":512,"min":2,"max":2})
    out.extend(rows[i*12:(i+1)*12])
    for n in (1,2,2,1):
        out.append({"schema":"DHL-parallel","hardware_verified":False,"size":size,"workers":n,"completed":256,
                    "wall_ticks":1024 if n==1 else 512,"worker_svc_ticks":[512,0] if n==1 else [256,256],
                    "cores":[3,-1] if n==1 else [3,2],"success":True})
out.append({"schema":"DHL-device-footer","success":True})
result=analyze(out)
assert len(result["comparisons"])==6 and result["hardware_verified"] is False
assert all(x["parallel"]["speedup"]==2 and x["memcpy_mean_us"]==2 for x in result["comparisons"])
for mutate in (
    lambda x:x.pop(),
    lambda x:x[2]["stages"]["read"].update(ticks=0),
    lambda x:x[2]["stages"]["read"].update(truncated=True),
    lambda x:x[2].update(batch=4),
    lambda x:x[14].update(cores=[3,3]),
    lambda x:x[0].update(tick_hz=0),
    lambda x:x[-1].update(success=False)):
    bad=copy.deepcopy(out);mutate(bad)
    try:analyze(bad)
    except ValueError:pass
    else:raise AssertionError("malformed report accepted")
Path(sys.argv[2]).write_text("".join(json.dumps(x)+"\n" for x in out))
print("full-format synthetic fixture validated; 7 corrupt reports rejected")
