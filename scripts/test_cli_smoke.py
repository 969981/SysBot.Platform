import json
import socket
import subprocess
import sys
import threading

tool=sys.argv[1]
def invoke(*args):
    return subprocess.run([tool,*args],capture_output=True,text=True,timeout=45)
assert invoke("profiles").returncode==0
assert invoke("diagnose","--ip","127.0.0.1").returncode==2
assert invoke("diagnose","--profile","PlatformUsb1","--ip","127.0.0.1").returncode==2
assert invoke("diagnose","--profile","4","--usb-address","1").returncode==2

def scenario(profile, expected, mismatch=False):
    commands=[]
    errors=[]
    replies={"getVersion":"2.5","getTitleID":"0100000000000001","getTitleVersion":"0000000000000007",
             "getBuildID":"0123456789abcdef","charge":"81","getSystemLanguage":"1",
             "getProtocolVersion":"1","getCapabilities":"platform=1;protocol=1;mode=tcp;buildid8=1"}
    with socket.socket() as listener:
        listener.bind(("127.0.0.1",0)); listener.listen(); listener.settimeout(30)
        def serve():
            try:
                with listener.accept()[0] as peer:
                    peer.settimeout(30)
                    with peer.makefile("rb") as stream:
                        for raw in stream:
                            cmd=raw.decode("ascii").strip()
                            commands.append(cmd)
                            peer.sendall((replies[cmd]+"\n").encode())
            except Exception as e: errors.append(repr(e))
        worker=threading.Thread(target=serve,daemon=True);worker.start()
        run=invoke("diagnose","--profile",profile,"--ip","127.0.0.1","--port",str(listener.getsockname()[1]),
                   "--expected-title",expected,"--json")
        worker.join(10)
    assert not errors,errors
    assert run.returncode==(4 if mismatch else 0),(run.returncode,run.stdout,run.stderr)
    report=json.loads(run.stdout)
    assert report["read_only"] and not report["hardware_certified"]
    if mismatch: assert commands==["getVersion","getTitleID"],commands
    else:
        assert commands.count("getTitleID")==2
        assert ("getCapabilities" in commands)==profile.startswith("Platform")
        assert "getSwitchTime" not in commands
scenario("OriginalTcp25","0100000000000001")
scenario("PlatformTcp1","0100000000000001")
scenario("OriginalTcp25","0100000000000002",True)
print("Installed CLI: argument rejection, legacy/platform loopback, title mismatch passed")
