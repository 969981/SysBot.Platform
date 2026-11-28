import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[1]
SHA="a"*40
VERSIONS=json.loads((ROOT/"versions.json").read_text())
def run(name,*args):
    return subprocess.run([sys.executable,str(ROOT/"scripts"/name),*map(str,args)],cwd=ROOT,capture_output=True,text=True)
def write_json(p,value):
    p.write_text(json.dumps(value),encoding="utf-8")
def sums(p):
    (p/"SHA256SUMS").write_text("".join(hashlib.sha256(x.read_bytes()).hexdigest()+"  "+x.name+"\n" for x in sorted(p.iterdir()) if x.name!="SHA256SUMS"))
class ReleaseGateTests(unittest.TestCase):
    def test_project_versions(self):
        for key, project in [("sdk", "SysBot.Base"), ("cli", "SysBot.Cli")]:
            tree=ET.parse(ROOT/"src"/project/(project+".csproj"))
            self.assertEqual(tree.findtext(".//Version"), VERSIONS[key])
            self.assertEqual(tree.findtext(".//AssemblyVersion"), "1.0.0.0")
    def test_run_identity(self):
        base={"head_sha":SHA,"head_branch":"main","event":"push","status":"completed","conclusion":"success","path":".github/workflows/baseline-acceptance.yml"}
        with tempfile.TemporaryDirectory() as d:
            p=Path(d)/"run.json"
            write_json(p,base)
            # Existing main preview gate must not accept RC versions. Exercise a separate preview fixture.
            preview={**VERSIONS,"sdk":"2.5.0-preview.1","cli":"2.5.0-preview.1","firmware":"2.5.0-preview.1","channel":"preview"}
            write_json(Path(d)/"versions.json",preview)
            def preview_gate():
                return subprocess.run([sys.executable,str(ROOT/"scripts/validate_release.py"),str(p),SHA],cwd=d,capture_output=True,text=True).returncode
            self.assertEqual(preview_gate(),0)
            if VERSIONS["channel"]=="rc":
                self.assertNotEqual(run("validate_release.py",p,SHA).returncode,0)
            for field,value in [("head_sha","b"*40),("head_branch","feat/test"),("event","pull_request"),("conclusion","failure"),("path","other.yml")]:
                write_json(p,{**base,field:value})
                self.assertNotEqual(preview_gate(),0)
    def test_artifact_identity_and_checksums(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d); incoming=root/"incoming";incoming.mkdir()
            for name,kind in [("firmware-sys-botbase","legacy-tcp"),("firmware-usb-botbase","legacy-koi"),("firmware-platform","platform"),("sdk-cli","sdk")]:
                p=incoming/(name+"-"+SHA);p.mkdir()
                if kind=="sdk":
                    for name in ["SysBot.Platform.Sdk."+VERSIONS["sdk"]+".nupkg","SysBot.Platform.Cli."+VERSIONS["cli"]+".nupkg","sdk-source.zip","LICENSE","RELEASE.md"]:
                        (p/name).write_bytes(b"fixture")
                    (p/"COMMIT").write_text(SHA)
                    write_json(p/"versions.json",VERSIONS)
                else:
                    items=[]
                    for mode in (["wifi"] if kind=="legacy-tcp" else ["wifi","usb"]):
                        name=mode+"-install.zip";(p/name).write_bytes(b"fixture")
                        items.append({"mode":mode,"file":name,"sha256":hashlib.sha256(b"fixture").hexdigest()})
                    manifest={"commit":SHA,"target":kind,"hardware_verified":False,"installations":items}
                    if kind=="platform":
                        manifest.update(firmware_version=VERSIONS["firmware"],protocol_version=VERSIONS["protocol"],channel=VERSIONS["channel"])
                    write_json(p/"manifest.json",manifest)
                    for name in ["LICENSE","INSTALL.txt",kind+"-source.zip",kind+"-debug.zip"]:
                        (p/name).write_bytes(b"fixture")
                sums(p)
            result=run("stage_release.py",incoming,root/"valid",SHA)
            self.assertEqual(result.returncode,0,result.stderr)
            self.assertEqual(len(list((root/"valid").glob("*.nupkg"))),2)
            self.assertTrue((root/"valid"/"compatibility.json").is_file())
            p=incoming/("firmware-platform-"+SHA)
            manifest=json.loads((p/"manifest.json").read_text())
            write_json(p/"manifest.json",{**manifest,"firmware_version":"0.0.0-preview.1"})
            sums(p)
            self.assertNotEqual(run("stage_release.py",incoming,root/"wrong-version",SHA).returncode,0)
            write_json(p/"manifest.json",manifest)
            sums(p)
            (p/"wifi-install.zip").write_bytes(b"tampered")
            self.assertNotEqual(run("stage_release.py",incoming,root/"bad",SHA).returncode,0)
            p.rename(incoming/"wrong-artifact")
            self.assertNotEqual(run("stage_release.py",incoming,root/"missing",SHA).returncode,0)
if __name__=="__main__":
    unittest.main()
