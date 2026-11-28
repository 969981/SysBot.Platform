#!/usr/bin/env python3
"""Verify locally supplied laboratory files against frozen build evidence.
No device access, memory acquisition, installation, or boot attestation."""
import argparse
import hashlib
import json
from pathlib import Path

BASELINE=Path(__file__).with_name("frozen_kernel_baseline.json")
METHODS=("KDebugBase::ReadMemory","KDebugBase::WriteMemory","KPageTableBase::ReadDebugMemory","KPageTableBase::WriteDebugMemory")
def require(ok,message):
    if not ok:raise ValueError(message)
def info(path,expected):
    require(path.is_file() and path.stat().st_size==expected["bytes"],f"{path.name}: size mismatch")
    with path.open("rb") as f:
        result={"sha256":hashlib.file_digest(f,"sha256").hexdigest(),"bytes":path.stat().st_size}
    require(result==expected,f"{path.name}: hash mismatch")
    return result
def validate(profile,proof,baseline,image,elf):
    require(profile in ("enabled","disabled"),"invalid profile")
    require(baseline["schema"]=="DHL-frozen-kernel-baseline-v1" and baseline["hardware_verified"] is False,"baseline format")
    require(proof["schema"]=="DHL-kernel-build-proof-v1" and proof["profile"]==profile and proof["hardware_verified"] is False,"proof identity")
    require(proof["upstream"]==baseline["upstream_commit"],"upstream mismatch")
    expected=baseline["profiles"][profile]
    require(proof["image"]==expected["image"] and proof["elf"]==expected["elf"],"proof differs from frozen baseline")
    enabled=profile=="enabled"
    checks=proof["symbol_checks"]
    require(checks["collector_bytes"]=={k:47120 if enabled else 0 for k in ("g_dhl_read_collector","g_dhl_write_collector")},"collector mismatch")
    require(checks["profiled_method_signatures"]=={k:enabled for k in METHODS},"signature mismatch")
    return {"schema":"DHL-lab-bundle-preflight-v1","profile":profile,"baseline":baseline["platform_commit"],
        "upstream":baseline["upstream_commit"],"image":info(image,expected["image"]),"elf":info(elf,expected["elf"]),
        "file_identity_verified":True,"boot_verified":False,"hardware_verified":False,
        "capture_status":"requires_existing_authorized_lab_capture","collector_bytes":47120 if enabled else 0}
def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--profile",choices=("enabled","disabled"),required=True)
    for name in ("proof","image","elf"):p.add_argument("--"+name,type=Path,required=True)
    a=p.parse_args()
    try:
        out=validate(a.profile,json.loads(a.proof.read_text()),json.loads(BASELINE.read_text()),a.image,a.elf)
    except (ValueError,KeyError,TypeError,OSError) as e:p.error(str(e))
    print(json.dumps(out,indent=2))
if __name__=="__main__":main()
