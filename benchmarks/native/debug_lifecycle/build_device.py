#!/usr/bin/env python3
"""Stage two distinct research sysmodules using the pinned platform build rules."""
import json, shutil, subprocess
from pathlib import Path
root=Path(__file__).resolve().parents[3]
src=Path(__file__).resolve().parent
base=root/"firmware/botbase/sys-botbase"
out=root/"artifacts/debug-lifecycle-device"
for role,tid in (("fixture","0x430000000000D110"),("runner","0x430000000000D111")):
    dest=out/"build"/role
    (dest/"source").mkdir(parents=True,exist_ok=True)
    shutil.copyfile(base/"Makefile",dest/"Makefile")
    config=json.loads((base/"sys-botbase.json").read_text())
    config["name"]="dhl-"+role
    for key in ("program_id","program_id_range_min","program_id_range_max"): config[key]=tid
    config["service_access"]=["fsp-srv","pm:dmnt","set:sys"]
    config["service_host"]=[]
    allowed={0x01,0x02,0x06,0x07,0x08,0x09,0x0A,0x0B,0x0C,0x0D,0x0E,0x0F,0x10,0x16,0x18,0x1A,0x1B,0x1C,0x1D,0x1E,0x1F,0x21,0x22,0x24,0x25,0x26,0x27,0x29,0x34,0x35,0x60,0x6A}
    for cap in config["kernel_capabilities"]:
        if cap["type"]=="kernel_flags" and role=="runner":cap["value"]["lowest_cpu_id"]=2
        if cap["type"]=="syscalls":cap["value"]={k:v for k,v in cap["value"].items() if int(v,16) in allowed and (role=="runner" or int(v,16) not in (0x60,0x6A))}
        if cap["type"]=="debug_flags":cap["value"]={"allow_debug":role=="fixture","force_debug":role=="runner","force_debug_prod":False}
    (dest/"sys-botbase.json").write_text(json.dumps(config,indent=2))
    for name in ("device_common.h","device_init.c",f"device_{role}.c"):
        shutil.copyfile(src/name,dest/"source"/name)
    if role=="runner":
        for name in ("debug_lifecycle_bench.h","debug_lifecycle_bench.c","debug_lifecycle_report.h","debug_lifecycle_report.c","switch_adapter.c","focused_mode.h"):
            shutil.copyfile(src/name,dest/"source"/name)
    subprocess.run(["make","-C",str(dest)],check=True)
    package=out/"package"/"atmosphere"/"contents"/tid[2:]
    package.mkdir(parents=True,exist_ok=True)
    shutil.copyfile(dest/"sys-botbase.nsp",package/"exefs.nsp")
    assert (package/"exefs.nsp").stat().st_size
# No boot flags shipped. Installation is explicit; no production firmware replacement.
