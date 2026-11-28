import copy,hashlib,json,tempfile
from pathlib import Path
from verify_lab_bundle import validate,METHODS,BASELINE
b=json.loads(BASELINE.read_text())
with tempfile.TemporaryDirectory() as tmp:
    image=Path(tmp)/"image";elf=Path(tmp)/"elf"
    image.write_bytes(b"synthetic image");elf.write_bytes(b"synthetic elf")
    def info(p):
        return {"bytes":p.stat().st_size,"sha256":hashlib.sha256(p.read_bytes()).hexdigest()}
    b["profiles"]["enabled"]={"image":info(image),"elf":info(elf)}
    proof={"schema":"DHL-kernel-build-proof-v1","profile":"enabled","upstream":b["upstream_commit"],"hardware_verified":False,
        **b["profiles"]["enabled"],"symbol_checks":{"collector_bytes":{"g_dhl_read_collector":47120,"g_dhl_write_collector":47120},
        "profiled_method_signatures":dict.fromkeys(METHODS,True)}}
    out=validate("enabled",proof,b,image,elf)
    assert out["file_identity_verified"] is True and out["hardware_verified"] is False and out["boot_verified"] is False
    for change in (lambda p:p.update(profile="disabled"),lambda p:p.update(hardware_verified=True),lambda p:p["symbol_checks"]["collector_bytes"].update(g_dhl_read_collector=0),lambda p:p.update(upstream="invalid")):
        bad=copy.deepcopy(proof);change(bad)
        try:validate("enabled",bad,b,image,elf)
        except ValueError:pass
        else:raise AssertionError("bad proof accepted")
    image.write_bytes(b"synthetic imagE")
    try:validate("enabled",proof,b,image,elf)
    except ValueError:pass
    else:raise AssertionError("changed image accepted")
print("lab preflight: frozen identity check and five negative controls passed; synthetic only")
