#!/usr/bin/env python3
"""Build verified Atmosphere install ZIPs from an already compiled firmware."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import struct
import subprocess
import zipfile

ROOT = Path(__file__).resolve().parents[1]
TITLE = "430000000000000B"
PREFIX = f"atmosphere/contents/{TITLE}/"
IMAGE = "devkitpro/devkita64@sha256:1fc388c3a0d34bd2045a6dadcb1020e069d5f876a187fd705de14b4440c00282"
TARGETS = {
    "legacy-tcp": ("firmware/upstream/sys-botbase", ("wifi",)),
    "legacy-koi": ("firmware/upstream/usb-botbase", ("wifi", "usb")),
    "platform": ("firmware/botbase", ("wifi", "usb", "wifi2", "usb2", "dual2")),
    "platform-fast": ("firmware/botbase", ("wifi-event-fast",)),
    "platform-usb-fast": ("firmware/botbase", ("usb-fast",)),
    "platform-native-freeze": ("firmware/botbase", ("wifi2-write-freeze", "usb2-write-freeze", "dual2-write-freeze")),
    "latest-tcp": ("firmware/upstream-latest/sys-botbase", ("wifi",)),
    "latest-koi": ("firmware/upstream-latest/usb-botbase", ("wifi", "usb")),
}

def sha(data):
    return hashlib.sha256(data).hexdigest()

def verify_nsp(data):
    if len(data) < 16 or data[:4] != b"PFS0":
        raise ValueError("NSP is not a PFS0 container")
    count, strings, _ = struct.unpack_from("<III", data, 4)
    if not 1 <= count <= 64:
        raise ValueError("Invalid PFS0 file count")
    start = 16 + count * 24
    end = start + strings
    if end > len(data):
        raise ValueError("Truncated PFS0 header")
    names = {}
    ranges = []
    for i in range(count):
        offset, size, name_offset, _ = struct.unpack_from("<QQII", data, 16 + 24*i)
        if name_offset >= strings:
            raise ValueError("Invalid filename offset")
        stop = data.find(b"\0", start + name_offset, end)
        if stop < 0:
            raise ValueError("Missing filename terminator")
        name = data[start+name_offset:stop].decode("ascii")
        if not name or "/" in name or "\\" in name or name in names or not size or offset+size > len(data)-end:
            raise ValueError("Invalid PFS0 entry")
        names[name] = data[end+offset:end+offset+size]
        ranges.append((offset, offset+size))
    ranges.sort()
    if any(a[1] > b[0] for a,b in zip(ranges,ranges[1:])):
        raise ValueError("Overlapping PFS0 entries")
    if not names.get("main", b"").startswith(b"NSO0") or not names.get("main.npdm", b"").startswith(b"META"):
        raise ValueError("Missing main NSO or NPDM metadata")
    return sorted(names)

def archive(path, entries):
    # Stable ordering, timestamp and permissions; compiler reproducibility is separate.
    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for name, value in sorted(entries.items()):
            info = zipfile.ZipInfo(name, (1980,1,1,0,0,0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o100644 << 16
            z.writestr(info, value, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)

def installation_entries(kind, mode, nsp, toolbox):
    if kind not in TARGETS or mode not in TARGETS[kind][1]:
        raise ValueError("Unsupported firmware/mode pair")
    config = json.loads(toolbox)
    if config["tid"].upper() != TITLE:
        raise ValueError("Toolbox title mismatch")
    entries = {PREFIX+"exefs.nsp": nsp, PREFIX+"flags/boot2.flag": b"",
               PREFIX+"toolbox.json": toolbox}
    if kind not in ("legacy-tcp", "latest-tcp"):
        entries[PREFIX+"config.cfg"] = (mode+"\n").encode("ascii")
    return entries

def verify_install(path, entries):
    with zipfile.ZipFile(path) as z:
        if z.testzip() is not None or len(z.namelist()) != len(entries) or set(z.namelist()) != set(entries):
            raise ValueError("Installation ZIP layout/CRC mismatch")
        for name, data in entries.items():
            if z.read(name) != data:
                raise ValueError("Installation ZIP data mismatch")

def package(kind, out, commit, run_id):
    if not re.fullmatch(r"[0-9a-f]{40}", commit):
        raise ValueError("Full commit SHA required")
    actual = subprocess.check_output(["git","rev-parse","HEAD"], cwd=ROOT, text=True).strip()
    if actual != commit:
        raise ValueError("Commit differs from checkout")
    rel, modes = TARGETS[kind]
    src = ROOT / rel
    out.mkdir(parents=True, exist_ok=False)
    target = src / "sys-botbase"
    payloads = {ext: (target / ("sys-botbase."+ext)).read_bytes() for ext in ("nsp","nso","npdm","elf")}
    if not all(payloads.values()):
        raise ValueError("Empty build output")
    contents = verify_nsp(payloads["nsp"])
    if not payloads["nso"].startswith(b"NSO0") or not payloads["npdm"].startswith(b"META") or not payloads["elf"].startswith(b"\x7fELF"):
        raise ValueError("Invalid NSO, NPDM or ELF")
    cfg = json.loads((target/"sys-botbase.json").read_text())
    if int(cfg["program_id"],16) != int(TITLE,16):
        raise ValueError("Unexpected configured program ID")
    toolbox = (src/"toolbox.json").read_bytes()
    license_bytes = (src/"LICENSE").read_bytes()
    if b"GNU GENERAL PUBLIC LICENSE" not in license_bytes:
        raise ValueError("Missing GPL license")
    stem = f"{kind}-{commit[:12]}"
    installs = []
    for mode in modes:
        entries = installation_entries(kind, mode, payloads["nsp"], toolbox)
        dest = out / f"{stem}-{mode}-install.zip"
        archive(dest, entries)
        verify_install(dest, entries)
        installs.append({"mode": mode, "file": dest.name, "sha256": sha(dest.read_bytes()),
                         "entries": [{"path": k, "size": len(v), "sha256": sha(v)} for k,v in sorted(entries.items())]})
    archive(out/f"{stem}-debug.zip", {f"sys-botbase.{ext}":payloads[ext] for ext in ("elf","nso","npdm")})
    # Exact tracked source of the built tree, including corresponding build rules and license.
    subprocess.run(["git","archive","--format=zip","--prefix="+kind+"-source/","-o",
                    str((out/f"{stem}-source.zip").resolve()),commit+":"+rel],cwd=ROOT,check=True)
    (out/"LICENSE").write_bytes(license_bytes)
    (out/"INSTALL.txt").write_text(
        "CI candidate; not hardware-verified or an official release.\n"
        "Select exactly ONE install ZIP. All packages share program ID "+TITLE+".\n"
        "Power off, back up the existing module directory, remove the old module directory,\n"
        "extract the selected install ZIP into the SD root, then restart.\n"
        "Rollback: power off, remove the candidate module and restore the backup.\n"
        "Use only a trusted private network; no public exposure. Begin with read-only queries.\n"
        "Debug/source ZIPs are not SD installation packages.\n",encoding="utf-8")
    if kind == "platform-native-freeze":
        with (out/"INSTALL.txt").open("a",encoding="utf-8") as f:
            f.write("EXPERIMENTAL native Freeze; disposable offline test state only. No production island.\n"
                    "Requires explicit write + Freeze SDK opt-ins. Owner token is not network authentication.\n"
                    "USB frame fault may require sysmodule restart; old nonce/generation cannot be reused.\n")
    metadata = {"schema":1,"target":kind,"commit":commit,"actions_run":run_id,"program_id":TITLE,
                "toolchain_image":IMAGE,"hardware_verified":False,"release":False,
                "nsp_entries":contents,"nsp_sha256":sha(payloads["nsp"]),"installations":installs}
    if kind in ("platform", "platform-fast", "platform-usb-fast", "platform-native-freeze"):
        versions = json.loads((ROOT/"versions.json").read_text())
        metadata["firmware_version"] = versions["firmware"]
        metadata["protocol_version"] = versions["protocol"]
        metadata["supported_protocols"] = versions.get("supported_protocols",[1])
        metadata["channel"] = versions["channel"]
    if kind == "platform-fast":
        metadata["experimental"] = True
        metadata["profile"] = "legacy_tcp_event_nodelay_coalesce"
    if kind == "platform-usb-fast":
        metadata["experimental"] = True
        metadata["profile"] = "legacy_usb_zero_command_pacing"
    if kind == "platform-native-freeze":
        metadata["experimental"] = True
        metadata["profile"] = "sbp2_native_freeze_opt_in"
        metadata["production_transport_loop_verified"] = False
        metadata["warning"] = "Host-only candidate. No physical recovery or authentication guarantee."
    if kind in ("latest-tcp", "latest-koi"):
        upstream = json.loads((ROOT/"firmware/upstream-latest/manifest.json").read_text())
        name = "sys-botbase" if kind == "latest-tcp" else "usb-botbase"
        metadata["upstream_source"] = upstream["sources"][name]
    (out/"manifest.json").write_text(json.dumps(metadata,indent=2)+"\n",encoding="utf-8")
    (out/"SHA256SUMS").write_text("".join(f"{sha(p.read_bytes())}  {p.name}\n" for p in sorted(out.iterdir()) if p.is_file() and p.name!="SHA256SUMS"),encoding="utf-8")
    print(f"Verified {len(installs)} install ZIP(s) for {kind}; source/debug and SHA256SUMS included")

def main():
    p=argparse.ArgumentParser()
    p.add_argument("--target",choices=TARGETS,required=True)
    p.add_argument("--output",type=Path,required=True)
    p.add_argument("--commit",required=True)
    p.add_argument("--run-id",default="local")
    a=p.parse_args()
    package(a.target,a.output,a.commit,a.run_id)

if __name__=="__main__":
    main()
