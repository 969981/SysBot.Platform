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

# Synthetic SBP/2 endpoint: no physical device or input operations.
import struct
def binary_scenario():
    commands=[];errors=[]
    with socket.socket() as listener:
        listener.bind(("127.0.0.1",0));listener.listen();listener.settimeout(30)
        def serve():
            try:
                with listener.accept()[0] as peer:
                    peer.settimeout(30)
                    with peer.makefile("rb") as stream:
                        while True:
                            header=stream.read(32)
                            if not header:break
                            magic,version,flags,rid,cmd,status,n,epoch,reserved=struct.unpack("<4sHHIHHIIQ",header)
                            assert (magic,version,flags,status,reserved)==(b"SBP2",2,0,0,0)
                            body=stream.read(n);commands.append(cmd)
                            if cmd==1:
                                requested,limit=struct.unpack("<II",body)
                                assert not requested&(32|64|1024|2048)
                                result=struct.pack("<IIQ",requested&(256|512|4096),limit,0)
                            elif cmd==3:result=struct.pack("<QQQQQ",42,0x0100000000000001,7,0x10000000,0x20000000)+bytes(32)
                            elif cmd==5:result=bytes(144)
                            elif cmd==50:result=struct.pack("<I",4)+b"\xff\xd8\xff\xd9"
                            else:raise AssertionError(cmd)
                            peer.sendall(struct.pack("<4sHHIHHIIQ",b"SBP2",2,1,rid,cmd,0,len(result),42,0)+result)
            except Exception as e:errors.append(repr(e))
        worker=threading.Thread(target=serve,daemon=True);worker.start()
        run=invoke("diagnose","--profile","PlatformTcp2","--ip","127.0.0.1","--port",str(listener.getsockname()[1]),"--expected-title","0100000000000001","--json","--screenshot")
        worker.join(10)
    assert not errors,errors
    assert run.returncode==0,(run.stdout,run.stderr)
    report=json.loads(run.stdout)
    assert report["read_only"] and not report["hardware_certified"]
    assert commands==[1,3,5,50,3],commands
    assert any(x["name"]=="screenshot_envelope" and x["value"]["bytes"]==4 for x in report["checks"])
binary_scenario()
print("Installed CLI: binary runtime metrics and explicit screenshot diagnostic passed")
