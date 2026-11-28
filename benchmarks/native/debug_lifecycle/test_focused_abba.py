import copy,json,struct,sys
from pathlib import Path
from analyze_focused_abba import combine,correlate,load_report,IMAGES,BASELINE
raw=Path(sys.argv[1]).read_bytes()
h,r=load_report(raw)
assert h["size"]==344 and h["batch"]==16
def snapshot():
    b=bytearray(47120);struct.pack_into("<4I",b,0,0x324C4844,128,64,0)
    for i in range(64):
        off=16+i*368
        struct.pack_into("<IIQQQQII",b,off,1,1,6,1,1,8,8,0)
        for j in (0,1,2,3,4,5,6):
            struct.pack_into("<4Q",b,off+48+j*32,1,0 if j==3 else 1,0,344 if j in (5,6) else 0)
    return bytes(b)
snap=snapshot()
meta={"baseline":BASELINE,"device_model":"synthetic","hos":"synthetic","atmosphere":"synthetic","conditions":"synthetic","runner_sha256":"0"*64}
trials=[(p,str(i),IMAGES[p],raw,snap if p=="enabled" else None) for i,p in enumerate(("disabled","enabled","enabled","disabled"))]
out=combine(trials,meta,synthetic=True)
assert out["hardware_verified"] is False and out["read_svc_overhead_ratio"]==0
assert out["runs"][1]["kernel_total_mean_us"]==6
for off,value in ((8,63),(12,1),(16+48+6*32+24,343),(16+8,100000)):
    bad=bytearray(snap);struct.pack_into("<I",bad,off,value)
    try:correlate(load_report(raw),bad)
    except ValueError:pass
    else:raise AssertionError("invalid kernel correlation accepted")
for bad in ([trials[1],trials[0],*trials[2:]],[(trials[0][0],trials[0][1],"0"*64,raw,None),*trials[1:]]):
    try:combine(bad,meta,synthetic=True)
    except ValueError:pass
    else:raise AssertionError("wrong ABBA order/image accepted")
try:combine(trials,meta)
except ValueError:pass
else:raise AssertionError("duplicate reports accepted")
Path(sys.argv[2]).write_text(json.dumps(out,indent=2)+"\n")
print("focused ABBA: 64 serial records, paired kernel stages, seven negative cases passed; synthetic only")
