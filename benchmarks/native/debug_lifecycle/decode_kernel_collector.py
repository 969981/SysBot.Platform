#!/usr/bin/env python3
"""Decode an explicitly supplied, quiescent collector-only binary snapshot.
No device access, address discovery, kernel reads, or debugger automation."""
import argparse,hashlib,json,struct
from pathlib import Path
STAGES=("debug_lock","query_info","page_lock","state_check","traversal","read_cache","read_copy","write_copy","write_cache","icache")
N=128
SLOT=368
def decode(raw,hz,kind):
    if len(raw)!=16+N*SLOT or not 0<hz<2**64 or kind not in ("read","write"):
        raise ValueError("invalid size/frequency/operation")
    magic,cap,reserved,overflow=struct.unpack_from("<4I",raw)
    if magic!=0x324C4844 or cap!=N or reserved>N or overflow not in (0,1) or (overflow and reserved!=N):
        raise ValueError("invalid collector header")
    records=[]
    for i in range(N):
        off=16+i*SLOT
        ready,success,total,lo,hi,cal,n,pad=struct.unpack_from("<IIQQQQII",raw,off)
        if i>=reserved:
            if ready:raise ValueError("unexpected ready slot")
            continue
        if ready!=1 or success not in (0,1) or pad or n!=8 or not lo<=hi or not lo*n<=cal<=hi*n:
            raise ValueError("unpublished slot or invalid calibration")
        stages={}
        for j,k in enumerate(STAGES):
            calls,ticks,failed,attempted=struct.unpack_from("<4Q",raw,off+48+j*32)
            if failed>calls or (not calls and (ticks or failed or attempted)):
                raise ValueError("invalid stage")
            if (kind=="read" and j>=7 or kind=="write" and j in (5,6)) and calls:
                raise ValueError("unexpected operation stage")
            stages[k]={"calls":calls,"ticks":ticks,"failed":failed,"attempted_bytes":attempted,"us":ticks*1e6/hz}
        leaf=sum(x["ticks"] for x in stages.values())
        if leaf>total:raise ValueError("overlapping stage totals")
        records.append({"slot":i,"success":bool(success),"total_ticks":total,"total_us":total*1e6/hz,
                        "unattributed_ticks":total-leaf,"calibration":{"count":n,"min":lo,"max":hi,"sum":cal},
                        "stages":stages})
    return {"schema":"DHL-kernel-collector-v2","hardware_verified":False,"operation":kind,"tick_hz":hz,
            "sha256":hashlib.sha256(raw).hexdigest(),"reserved":reserved,"overflow":bool(overflow),
            "sample_policy":"first 128 publication reservations only; not representative; separate from user report",
            "records":records}
def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("snapshot",type=Path);p.add_argument("--tick-hz",type=int,required=True)
    p.add_argument("--operation",choices=("read","write"),required=True)
    p.add_argument("--output",type=Path,required=True)
    a=p.parse_args()
    if a.snapshot.resolve()==a.output.resolve():p.error("input/output must differ")
    if a.snapshot.stat().st_size!=16+N*SLOT:p.error("unexpected snapshot length")
    try: result=decode(a.snapshot.read_bytes(),a.tick_hz,a.operation)
    except ValueError as e:p.error(str(e))
    a.output.write_text(json.dumps(result,indent=2,allow_nan=False)+"\n")
if __name__=="__main__":main()
