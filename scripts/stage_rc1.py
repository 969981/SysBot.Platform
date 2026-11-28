"""Artifact-only RC stage. No tag, release, package upload or hardware claim."""
import hashlib,json,re,sys,zipfile
from pathlib import Path
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def main(incoming,out,sha,evidence_path):
    assert re.fullmatch(r"[0-9a-f]{40}",sha)
    modes={"platform":{"wifi","usb","wifi2","usb2","dual2"},"legacy-tcp":{"wifi"},"legacy-koi":{"wifi","usb"}}
    targets={"sdk","cli-win-x64","docs",*modes}
    versions=json.loads(Path("versions.json").read_text())
    version=versions["sdk"]
    assert version==versions["cli"]==versions["firmware"]=="2.6.0-rc.2"
    assert versions["channel"]=="rc" and versions["hardware_verified"] is False
    assert {p.name for p in incoming.iterdir()}=={"rc2-build-"+t for t in targets}
    evidence=json.loads(evidence_path.read_text())
    assert evidence["schema"]==1 and evidence["commit"]==sha
    assert evidence["host_performance_evidence_complete"] is True and evidence["hardware_verified"] is False
    assert evidence["publish_allowed"] is False and evidence["review_only"] is True
    assert len(evidence["platforms"])==2 and {p["os"] for p in evidence["platforms"]}=={"windows-latest","ubuntu-latest"}
    assert all(p["encoder_rows"]==30 and p["tcp_rows"]==21 and p["usb_rows"]==24 for p in evidence["platforms"])
    sdk_path=incoming/"rc2-build-sdk"/"dll"/"SysBot.Base.dll"
    sdk_hash=digest(sdk_path).upper()
    assert evidence["packaged_sdk_tested"] is True and evidence["packaged_sdk_sha256"].upper()==sdk_hash
    for platform in evidence["platforms"]:
        assert platform["assembly_sha256"]["platform-rc2"].upper()==sdk_hash
        assert platform["usb_assembly_sha256"].upper()==sdk_hash
    assert digest(incoming/"rc2-build-cli-win-x64"/"app"/"SysBot.Base.dll").upper()==sdk_hash
    out.mkdir(exist_ok=False)
    inventory=[]
    for target in sorted(targets):
        root=incoming/("rc2-build-"+target)
        listed=set()
        for line in (root/"SHA256SUMS").read_text().splitlines():
            expected,name=line.split("  ",1)
            p=root/name
            assert re.fullmatch(r"[0-9a-f]{64}",expected) and not Path(name).is_absolute()
            assert p.resolve().is_relative_to(root.resolve()) and not p.is_symlink() and p.is_file()
            canonical=p.relative_to(root).as_posix()
            assert canonical not in listed and digest(p)==expected
            listed.add(canonical)
        assert listed=={p.relative_to(root).as_posix() for p in root.rglob("*") if p.is_file() and p!=root/"SHA256SUMS"}
        m=json.loads((root/"manifest.json").read_text())
        assert m["target"]==target and m["commit"]==sha and m["hardware_verified"] is False and m["release"] is False
        if target in modes:
            assert {x["mode"] for x in m["installations"]}==modes[target] and len(m["installations"])==len(modes[target])
            for x in m["installations"]:assert x["file"] in listed and digest(root/x["file"])==x["sha256"]
            if target=="platform":assert m["firmware_version"]==versions["firmware"] and m["supported_protocols"]==[1,2]
        else:
            assert m["sdk_version"]==versions["sdk"] and m["cli_version"]==versions["cli"]
        if target=="sdk":
            pkg=root/"nuget"/("SysBot.Platform.Sdk."+version+".nupkg")
            with zipfile.ZipFile(pkg) as z:assert z.read("lib/net10.0/SysBot.Base.dll")== (root/"dll"/"SysBot.Base.dll").read_bytes()
            assert {"dll/NLog.dll","dll/LibUsbDotNet.LibUsbDotNet.dll","nuget/SysBot.Platform.Cli."+version+".nupkg","sdk-source.zip"}<=listed
        if target=="cli-win-x64":assert "app/SysBot.Cli.exe" in listed
        if target=="docs":assert "api/SysBot.Base.xml" in listed
        bundle=out/(target+"-"+version+"-"+sha[:12]+".zip")
        with zipfile.ZipFile(bundle,"w",zipfile.ZIP_DEFLATED) as z:
            for p in sorted(root.rglob("*")):
                if p.is_file():z.write(p,p.relative_to(root).as_posix())
        inventory.append({"target":target,"file":bundle.name,"sha256":digest(bundle),"bytes":bundle.stat().st_size})
    (out/"rc2-evidence.json").write_bytes(evidence_path.read_bytes())
    (out/"manifest.json").write_text(json.dumps({"commit":sha,"versions":versions,"artifacts":inventory,"review_only":True,"hardware_verified":False,"release":False,"publish_allowed":False,"host_performance_evidence_sha256":digest(out/"rc2-evidence.json"),"packaged_sdk_sha256":sdk_hash,"pending_gates":["core regression and API review","cross-repository HOME-Live","physical Switch","license and redistribution review"],"historical_acnh_direct_replacement":"known incompatible; no migration in scope"},indent=2)+"\n")
    (out/"SHA256SUMS").write_text("".join(digest(p)+"  "+p.name+"\n" for p in sorted(out.iterdir())))
if __name__=="__main__":main(Path(sys.argv[1]),Path(sys.argv[2]),sys.argv[3],Path(sys.argv[4]))
