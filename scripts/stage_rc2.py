"""Stage hardware-unverified RC2 artifacts from one exact candidate build."""
import argparse, hashlib, json, pathlib, re, zipfile, shutil, xml.etree.ElementTree as ET
from package_firmware import PLATFORM_VARIANTS, verify_nsp, PREFIX, archive
P=pathlib.Path
def digest(p): return hashlib.sha256(p.read_bytes()).hexdigest()
def require(value,msg):
    if not value: raise ValueError(msg)
def check_sums(root):
    sums=root/"SHA256SUMS"
    seen=set()
    for line in sums.read_text().splitlines():
        h,n=line.split("  ",1); rel=P(n)
        require(re.fullmatch(r"[0-9a-f]{64}",h) and not rel.is_absolute() and ".." not in rel.parts and "\\" not in n,"bad checksum entry")
        key=rel.as_posix()
        require(key not in seen and (root/rel).is_file() and not (root/rel).is_symlink() and digest(root/rel)==h,"checksum mismatch: "+n)
        seen.add(key)
    actual={p.relative_to(root).as_posix() for p in root.rglob("*") if p.is_file() and p!=sums}
    require(seen==actual,"checksum coverage mismatch")
def pack(root,dest):
    archive(dest,{p.relative_to(root).as_posix():p.read_bytes() for p in root.rglob("*") if p.is_file()})
def stage(incoming,out,sha,run,versions):
    require(re.fullmatch(r"[0-9a-f]{40}",sha),"bad sha")
    require(versions=={"sdk":"2.5.2-rc.2","cli":"2.5.2-rc.2","firmware":"2.5.2-rc.2","protocol":"1","channel":"rc","hardware_verified":False},"wrong RC versions")
    names={"rc-sdk-"+sha,*("rc-firmware-"+v+"-"+sha for v in PLATFORM_VARIANTS)}
    require({p.name for p in incoming.iterdir()}==names,"missing/unexpected build artifact")
    out.mkdir(parents=True,exist_ok=False)
    sdk=incoming/("rc-sdk-"+sha)
    require({p.name for p in sdk.iterdir()}=={"sdk","cli","cli-win-x64"},"unexpected SDK bundle shape")
    for target in ("sdk","cli","cli-win-x64"):
        root=sdk/target
        check_sums(root)
        m=json.loads((root/"manifest.json").read_text())
        require(m["target"]==target and m["commit"]==sha and m["sdk_version"]==versions["sdk"] and m["cli_version"]==versions["cli"] and m["hardware_verified"] is False and m["release"] is False,"SDK manifest mismatch")
    lib=sdk/"sdk"
    require(json.loads((lib/"versions.json").read_text())==versions,"SDK versions mismatch")
    for name,key in (("SysBot.Platform.Sdk","sdk"),("SysBot.Platform.Cli","cli")):
        path=lib/"nuget"/(name+"."+versions[key]+".nupkg")
        with zipfile.ZipFile(path) as z:
            require(z.testzip() is None,"NuGet CRC mismatch")
            nuspec=ET.fromstring(z.read(next(n for n in z.namelist() if n.endswith(".nuspec"))))
            meta=nuspec.find("{*}metadata")
            require(meta.findtext("{*}id")==name and meta.findtext("{*}version")==versions[key],"NuGet identity mismatch")
            if key=="sdk":
                require(z.read("lib/net10.0/SysBot.Base.dll")== (lib/"dll/SysBot.Base.dll").read_bytes(),"DLL package mismatch")
        shutil.copyfile(path,out/path.name)
    for name in ("SysBot.Base.dll","NLog.dll","LibUsbDotNet.LibUsbDotNet.dll"):
        require((lib/"dll"/name).read_bytes().startswith(b"MZ"),"missing DLL "+name)
    pack(lib,out/"SysBot.Platform.SDK-2.5.2-rc.2-bundle.zip")
    pack(sdk/"cli",out/"SysBot.Platform.CLI-2.5.2-rc.2-portable.zip")
    pack(sdk/"cli-win-x64",out/"SysBot.Platform.CLI-2.5.2-rc.2-win-x64.zip")
    variants=[]
    for variant,(fast,merge) in PLATFORM_VARIANTS.items():
        root=incoming/("rc-firmware-"+variant+"-"+sha)
        check_sums(root)
        require(all((root/name).is_file() for name in ("manifest.json","LICENSE","INSTALL.txt")) and len(list(root.glob("*-source.zip")))==1 and len(list(root.glob("*-debug.zip")))==1,"missing firmware source/debug/license")
        m=json.loads((root/"manifest.json").read_text())
        require(m["commit"]==sha and str(m["actions_run"])==str(run) and m["target"]=="platform" and m["build_variant"]==variant and m["build_flags"]=={"LEGACY_FAST_READS":fast,"LEGACY_MERGE_READS":merge},"firmware build identity mismatch")
        require(m["firmware_version"]==versions["firmware"] and m["protocol_version"]=="1" and m["channel"]=="rc" and m["hardware_verified"] is False and m["release"] is False,"firmware version mismatch")
        require(m["program_id"]=="430000000000000B" and len(m["installations"])==2 and {i["mode"] for i in m["installations"]}=={"wifi","usb"},"firmware mode mismatch")
        for i in m["installations"]:
            path=root/i["file"]
            require(P(i["file"]).name==i["file"] and digest(path)==i["sha256"],"install checksum mismatch")
            with zipfile.ZipFile(path) as z:
                require(z.testzip() is None and set(z.namelist())=={PREFIX+x for x in ("exefs.nsp","flags/boot2.flag","toolbox.json","config.cfg")} and len(z.namelist())==4,"install layout mismatch")
                nsp=z.read(PREFIX+"exefs.nsp");verify_nsp(nsp)
                require(hashlib.sha256(nsp).hexdigest()==m["nsp_sha256"] and z.read(PREFIX+"config.cfg")== (i["mode"]+"\n").encode(),"NSP/mode mismatch")
            shutil.copyfile(path,out/f"SysBot.Platform-2.5.2-rc.2-{variant}-{i['mode']}-install.zip")
        pack(root,out/f"SysBot.Platform-2.5.2-rc.2-{variant}-bundle.zip")
        variants.append({"variant":variant,"flags":m["build_flags"],"nsp_sha256":m["nsp_sha256"],"experimental":variant!="legacy"})
    require(len({v["nsp_sha256"] for v in variants})==3,"expected distinct firmware variant binaries")
    manifest={"schema":1,"commit":sha,"actions_run":str(run),"versions":versions,"hardware_verified":False,"release":False,"qualification":"build_only_pending_exact_ci_gate","profiles":["OriginalTcp25","KoiTcp25","KoiUsb25","PlatformTcp1","PlatformUsb1"],"wire_version":"2.5","assembly_version":"1.0.0.0","recommended_variant":"legacy","variants":variants}
    (out/"compatibility.json").write_text(json.dumps(manifest,indent=2)+"\n")
    (out/"SHA256SUMS").write_text("".join(f"{digest(p)}  {p.name}\n" for p in sorted(out.iterdir())))
    check_sums(out)
if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("incoming",type=P);p.add_argument("output",type=P);p.add_argument("commit");p.add_argument("run_id")
    a=p.parse_args();stage(a.incoming,a.output,a.commit,a.run_id,json.loads(P("versions.json").read_text()))
