"""Loopback smoke only; verifies explicit fixture and read-only guard."""
import hashlib
import json
import pathlib
import socket
import subprocess
import sys
import tempfile
import threading

base = [sys.argv[1], *sys.argv[2:]]
data = b"\x01\x02\x03\x04"
with tempfile.TemporaryDirectory() as directory:
    root = pathlib.Path(directory)
    fixture = root / "fixture.json"
    fixture.write_text(json.dumps({"title_id":"0100000000000001","title_version":7,
        "build_id":"0123456789ABCDEF","cases":[{"name":"main4","kind":"main","length":4,
        "offset":"100","sha256":hashlib.sha256(data).hexdigest()}]}), encoding="utf-8")
    for mismatch in (False, True):
        commands, errors = [], []
        with socket.socket() as listener:
            listener.bind(("127.0.0.1",0))
            listener.listen()
            listener.settimeout(25)
            def serve():
                try:
                    with listener.accept()[0] as peer:
                        peer.settimeout(25)
                        with peer.makefile("rb") as stream:
                            for raw in stream:
                                cmd = raw.decode("ascii").strip()
                                commands.append(cmd)
                                responses = {"getVersion":"2.5", "getTitleID":"0100000000000001",
                                    "getTitleVersion":"0000000000000007","getBuildID":"0123456789abcdef"}
                                if cmd.startswith("peekMain "):
                                    parts=cmd.split()
                                    assert int(parts[1],16)==0x100 and int(parts[2],0)==4,cmd
                                    value="00000000" if mismatch else data.hex()
                                else: value=responses[cmd]
                                peer.sendall((value+"\n").encode())
                except Exception as e: errors.append(repr(e))
            worker=threading.Thread(target=serve,daemon=True)
            worker.start()
            run=subprocess.run([*base,"benchmark-device","--fixture",str(fixture),
                "--firmware-id","simulated","--output",str(root),"--iterations","2",
                "--profile","OriginalTcp25","--ip","127.0.0.1","--port",str(listener.getsockname()[1])],
                capture_output=True,text=True,timeout=45)
            worker.join(10)
        assert not errors,errors
        assert run.returncode==(4 if mismatch else 0),(run.stdout,run.stderr)
        report=json.loads((root/"device-benchmark.json").read_text(encoding="utf-8"))
        assert report["hardware_verified"] is False and report["read_only"] is True
        assert report["all_cases_passed"] is (not mismatch)
        assert sum(x.startswith("peekMain ") for x in commands)==(1 if mismatch else 5),commands
        assert not any(x.startswith(("getCapabilities","getProtocolVersion","poke")) for x in commands)
print("Device benchmark fixture pass/mismatch, read-only legacy traffic verified in loopback.")
