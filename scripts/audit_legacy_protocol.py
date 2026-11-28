"""Fail-closed static and byte-trace parity against the fixed v2.5.1 source."""
import hashlib,json,pathlib,subprocess,sys
root=pathlib.Path(__file__).resolve().parents[1]
base="5d330cbe85216f04d1fb7389e5f10aacf7240810"
def git(*args): return subprocess.check_output(["git","-C",str(root),*args])
assert git("rev-parse","v2.5.1^{commit}").decode().strip()==base,"Baseline tag moved"
head=git("rev-parse","HEAD").decode().strip()
fixed=["firmware/upstream","protocol","docs/protocol",
       *["firmware/botbase/sys-botbase/source/"+name for name in
        ("command_registry.def","dispatcher.c","dispatcher.h","wire.c","wire.h","args.c","args.h","transport_usb.c","domain_hid.c","domain_freeze.c","domain_config.c","domain_platform.c","domain_device.c","domain_clock.c","domain_screen.c","backend_device.c","backend_pointer.c","worker_freeze.c","runtime.c","main.c","commands.h")]]
for path in fixed:
    old=git("rev-parse",base+":"+path).strip()
    new=git("rev-parse",head+":"+path).strip()
    assert old==new,f"Compatibility-sensitive source changed: {path}"
subprocess.run([sys.executable,str(root/"scripts/validate_protocol.py")],check=True)
subprocess.run([sys.executable,str(root/"scripts/generate_protocol_docs.py"),"--check"],check=True)
left,right=map(pathlib.Path,sys.argv[1:3])
a,b=left.read_bytes(),right.read_bytes()
assert a==b,"TCP/USB wire traces differ"
result=dict(schema=1,baseline_commit=base,candidate_commit=head,original_commands=50,koi_commands=53,platform_commands=55,
            unchanged_paths=fixed,trace_sha256=hashlib.sha256(a).hexdigest(),trace_bytes=len(a),
            trace_cases=len(a.splitlines()),hardware_verified=False,scope="static source + host mock dispatch and response byte trace")
print(json.dumps(result,indent=2))
pathlib.Path(sys.argv[3]).write_text(json.dumps(result,indent=2),encoding="utf-8")
