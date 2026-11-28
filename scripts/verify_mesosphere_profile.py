#!/usr/bin/env python3
"""Check final linked profile, emit only boolean/size/hash evidence (no symbol addresses)."""
import argparse
import hashlib
import json
from pathlib import Path

PIN="3e8915011e1de89f595462d929c1cc3294470896"
COLLECTOR_SIZE=16+128*368
COLLECTORS=("g_dhl_read_collector","g_dhl_write_collector")
PATHS=("KDebugBase::ReadMemory(","KDebugBase::WriteMemory(","KPageTableBase::ReadDebugMemory(","KPageTableBase::WriteDebugMemory(")
def require(ok,msg):
    if not ok:raise ValueError(msg)
def verify(profile,lines):
    entries=[]
    for line in lines:
        p=line.strip().split(None,3)
        if len(p)==4:
            try:size=int(p[1],16)
            except ValueError:continue
            entries.append((p[3],size))
    enabled=profile=="enabled"
    require(profile in ("enabled","disabled"),"bad profile")
    sizes={}
    for c in COLLECTORS:
        matches=[size for name,size in entries if name=="ams::kern::dhl_probe::"+c]
        require(matches==([COLLECTOR_SIZE] if enabled else []),f"{profile}: unexpected collector {c} sizes {matches}")
        sizes[c]=matches[0] if matches else 0
    signatures={}
    for prefix in PATHS:
        matches=[name for name,_ in entries if ("ams::kern::"+prefix) in name]
        require(matches,f"{profile}: absent required kernel method {prefix}")
        require(all(("dhl_probe::Profile" in name)==enabled for name in matches),f"{profile}: method profile mismatch {prefix}")
        signatures[prefix.rstrip("(")]=enabled
    return {"collector_bytes":sizes,"profiled_method_signatures":signatures}
def main():
    p=argparse.ArgumentParser()
    for key in ("symbols","elf","image","overlay"):p.add_argument("--"+key,type=Path,required=True)
    p.add_argument("--profile",choices=("enabled","disabled"),required=True);a=p.parse_args()
    overlay=json.loads(a.overlay.read_text())
    require(overlay["upstream"]==PIN and overlay["profile"]==a.profile and overlay["default_enabled"] is False,"overlay profile mismatch")
    proof=verify(a.profile,a.symbols.read_text().splitlines())
    def info(path):
        raw=path.read_bytes();require(bool(raw),"empty build artifact")
        return {"sha256":hashlib.sha256(raw).hexdigest(),"bytes":len(raw)}
    print(json.dumps({"schema":"DHL-kernel-build-proof-v1","profile":a.profile,"upstream":PIN,
        "elf":info(a.elf),"image":info(a.image),"symbol_checks":proof,"hardware_verified":False},indent=2))
if __name__=="__main__":main()
