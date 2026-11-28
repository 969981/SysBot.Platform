import hashlib,json,re,shutil,sys,zipfile
from pathlib import Path
incoming,out,sha=Path(sys.argv[1]),Path(sys.argv[2]),sys.argv[3]
assert re.fullmatch(r"[0-9a-f]{40}",sha)
targets={"firmware-sys-botbase":"legacy-tcp","firmware-usb-botbase":"legacy-koi","firmware-platform":"platform","sdk-cli":"sdk"}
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
        assert len(list(root.glob("*.nupkg")))==2
    else:
        m=json.loads((root/"manifest.json").read_text())
        assert m["commit"]==sha and m["target"]==kind and not m["hardware_verified"]
        assert len(m["installations"])==(1 if kind=="legacy-tcp" else 2)
    with zipfile.ZipFile(out/(kind+"-"+sha[:12]+"-bundle.zip"),"w",zipfile.ZIP_DEFLATED) as z:
        for p in sorted(root.iterdir()):
            assert p.is_file()
            z.write(p,p.name)
(out/"SHA256SUMS").write_text("".join(hashlib.sha256(p.read_bytes()).hexdigest()+"  "+p.name+"\n" for p in sorted(out.iterdir())))
