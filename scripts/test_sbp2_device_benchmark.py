"""End-to-end CLI -> TCP -> actual C dispatcher -> synthetic memory (not hardware)."""
import hashlib,json,pathlib,socket,subprocess,sys,tempfile,threading
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parents[1]/"simulator"))
from serve_sbp2 import serve_peer
exe=sys.argv[1]
with tempfile.TemporaryDirectory() as directory:
    root=pathlib.Path(directory)
    sha=lambda b:hashlib.sha256(b).hexdigest()
    fixture=root/"fixture.json"
    fixture.write_text(json.dumps({"title_id":"0100000000000001","title_version":7,"build_id":"0123456789ABCDEF","cases":[
        {"name":"main4","kind":"main","length":4,"offset":"100","sha256":sha(bytes(range(4)))},
        {"name":"multi","kind":"multi_main","length":4,"ranges":[{"offset":"100","length":2},{"offset":"202","length":2}],"sha256":sha(bytes(range(4)))},
        {"name":"pointer","kind":"pointer","length":4,"jumps":[16,16,32],"sha256":sha(bytes(range(32,36)))}]}),encoding="utf-8")
    errors=[]
    with socket.socket() as listener:
        listener.bind(("127.0.0.1",0));listener.listen();listener.settimeout(20)
        def serve():
            try:
                with listener.accept()[0] as peer:serve_peer(peer,exe,42)
            except Exception as e:errors.append(repr(e))
        worker=threading.Thread(target=serve,daemon=True);worker.start()
        run=subprocess.run([*sys.argv[2:],"benchmark-device","--profile","PlatformTcp2","--ip","127.0.0.1","--port",str(listener.getsockname()[1]),
            "--fixture",str(fixture),"--firmware-id","synthetic","--iterations","2","--output",str(root)],capture_output=True,text=True,timeout=45)
        worker.join(12)
    assert not worker.is_alive() and not errors,errors
    assert run.returncode==0,(run.stdout,run.stderr)
    report=json.loads((root/"device-benchmark.json").read_text())
    assert report["all_cases_passed"] and not report["hardware_verified"]
    assert report["binary_identity"]["process_id"]==42 and len(report["results"])==3
    assert report["firmware_metrics_after"]["read"]["count"]>report["firmware_metrics_before"]["read"]["count"]
print("C dispatcher/SDK/CLI binary benchmark smoke passed (synthetic)")
