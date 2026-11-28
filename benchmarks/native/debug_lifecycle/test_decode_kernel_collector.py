import sys,struct
from pathlib import Path
from decode_kernel_collector import decode
raw=Path(sys.argv[1]).read_bytes()
out=decode(raw,1000000,"read")
assert out["reserved"]==128 and out["overflow"] and not out["hardware_verified"]
assert all(x["stages"]["read_copy"]["attempted_bytes"]==344 and x["calibration"]["sum"]==8 for x in out["records"])
for off,value in ((0,0),(8,129),(16,0),(16+40,7),(16+48+6*32+16,2)):
    bad=bytearray(raw);struct.pack_into("<I",bad,off,value)
    try:decode(bad,1000000,"read")
    except ValueError:pass
    else:raise AssertionError("malformed snapshot accepted")
try:decode(raw,1000000,"write")
except ValueError:pass
else:raise AssertionError("wrong operation accepted")
print("collector snapshot export validated; six corrupt/mismatched snapshots rejected")
