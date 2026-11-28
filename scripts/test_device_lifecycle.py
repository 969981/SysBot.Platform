"""Real independent process contention and abrupt owner death; local filesystem only."""
import pathlib, subprocess, tempfile
root=pathlib.Path(__file__).resolve().parents[1]
dll=root/"benchmarks/DeviceLifecycleProbe/bin/Release/net10.0/DeviceLifecycleProbe.dll"
with tempfile.TemporaryDirectory() as tmp:
    cmd=["dotnet",str(dll),tmp]
    p=subprocess.Popen(cmd+["order-a","hold"],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True)
    try:
        assert p.stdout.readline().strip()=="LOCKED"
        busy=subprocess.run(cmd+["order-a","once"],capture_output=True,text=True,timeout=20)
        assert busy.returncode==3 and "BUSY" in busy.stdout,busy
    finally:
        p.kill()
        p.wait(timeout=20)
    other=subprocess.run(cmd+["order-b","once"],capture_output=True,text=True,timeout=20)
    assert other.returncode==4 and "RESERVED" in other.stdout,other
    same=subprocess.run(cmd+["order-a","once"],capture_output=True,text=True,timeout=20)
    assert same.returncode==0 and "LOCKED" in same.stdout,same
print("device lifecycle: cross-process contention, crash and reservation recovery passed")
