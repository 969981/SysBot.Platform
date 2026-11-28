import hashlib,json,re,shutil,sys,zipfile
from pathlib import Path
incoming,out,sha=Path(sys.argv[1]),Path(sys.argv[2]),sys.argv[3]
assert re.fullmatch(r"[0-9a-f]{40}",sha)
targets={"firmware-sys-botbase":"legacy-tcp","firmware-usb-botbase":"legacy-koi","firmware-platform":"platform","sdk-cli":"sdk"}
versions=json.loads(Path('versions.json').read_text())
assert {p.name for p in incoming.iterdir()}=={k+"-"+sha for k in targets}
out.mkdir(exist_ok=False)
for artifact,kind in targets.items():
    root=incoming/(artifact+"-"+sha)
    # Upstream upload has a target subdirectory; allow only the documented shape.
    if (root/kind).is_dir(): root=root/kind
    lines=(root/"SHA256SUMS").read_text().splitlines()
    listed=set()
    for line in lines:
        digest,name=line.split("  ",1)
        assert re.fullmatch(r"[0-9a-f]{64}",digest) and Path(name).name==name and name not in listed
        assert hashlib.sha256((root/name).read_bytes()).hexdigest()==digest
        listed.add(name)
    assert listed=={p.name for p in root.iterdir() if p.is_file() and p.name!="SHA256SUMS"}
    if kind=="sdk":
        assert (root/"COMMIT").read_text().strip()==sha
        assert json.loads((root/"versions.json").read_text())==json.loads(Path("versions.json").read_text())
        expected={"SysBot.Platform.Sdk."+versions["sdk"]+".nupkg","SysBot.Platform.Cli."+versions["cli"]+".nupkg"}
        assert {p.name for p in root.glob("*.nupkg")}==expected
        assert {"sdk-source.zip","LICENSE","COMMIT","versions.json","RELEASE.md"}<=listed
        for name in expected:
            shutil.copyfile(root/name,out/name)
    else:
        m=json.loads((root/"manifest.json").read_text())
        assert m["commit"]==sha and m["target"]==kind and not m["hardware_verified"]
        if kind=="platform":
            assert m["firmware_version"]==versions["firmware"] and m["protocol_version"]==versions["protocol"] and m["channel"]==versions["channel"]
            assert m["supported_protocols"]==versions["supported_protocols"]
        modes={"wifi"} if kind=="legacy-tcp" else {"wifi","usb","wifi2","usb2","dual2"} if kind=="platform" else {"wifi","usb"}
        assert {i["mode"] for i in m["installations"]}==modes
        assert len(m["installations"])==len(modes)
        for i in m["installations"]:
            assert i["file"] in listed and hashlib.sha256((root/i["file"]).read_bytes()).hexdigest()==i["sha256"]
        assert {"manifest.json","LICENSE","INSTALL.txt"}<=listed
        assert any(n.endswith("-source.zip") for n in listed) and any(n.endswith("-debug.zip") for n in listed)
    with zipfile.ZipFile(out/(kind+"-"+sha[:12]+"-bundle.zip"),"w",zipfile.ZIP_DEFLATED) as z:
        for p in sorted(root.iterdir()):
            assert p.is_file()
            z.write(p,p.name)
(out/"compatibility.json").write_text(json.dumps({"schema":1,"commit":sha,"versions":versions,"hardware_verified":False,"profiles":["OriginalTcp25","KoiTcp25","KoiUsb25","PlatformTcp1","PlatformUsb1","PlatformTcp2","PlatformUsb2"],"validation":"CI and simulated tests only"},indent=2)+"\n")
(out/"SHA256SUMS").write_text("".join(hashlib.sha256(p.read_bytes()).hexdigest()+"  "+p.name+"\n" for p in sorted(out.iterdir())))
