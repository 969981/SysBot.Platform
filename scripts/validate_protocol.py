import json
import re
from pathlib import Path

root = Path(__file__).resolve().parents[1]
def load(name):
    return json.loads((root / "protocol" / name).read_text(encoding="utf-8"))
def names(firmware):
    source = root / "firmware" / "upstream" / firmware / "sys-botbase" / "source" / "main.c"
    found = re.findall(r'strcmp\(argv\[0\],\s*"([^"]+)"\)', source.read_text(encoding="utf-8"))
    assert len(found) == len(set(found)), (firmware, "duplicate dispatch names")
    return set(found)
inventory = load("command-inventory.json")["commands"]
wire = load("wire-contract-draft.json")["commands"]
original, koi = names("sys-botbase"), names("usb-botbase")
assert len(original) == 50 and len(koi) == 53
assert koi - original == {"getSwitchTime", "setSwitchTime", "resetSwitchTime"}
assert len(inventory) == len(wire) == 53
assert {x["name"] for x in inventory} == {x["name"] for x in wire} == koi
assert {x["name"] for x in wire if x["original_tcp"]} == original
assert sum(x["sdk_encoder_baseline"] == "present" for x in inventory) == 30
assert all(x["verification"] == "static_only" for x in wire)
assert next(x for x in wire if x["name"] == "freezeCount")["koi_usb"] == "no_usb_response_found"
assert "one byte" in next(x for x in wire if x["name"] == "getBuildID")["usb"]
print("Static command sets match: 50 original, 53 Koi, 30 SDK encoder entries.")
print("This is not runtime/hardware verification.")

# Candidate keeps the 53 upstream names and adds two explicitly selected extensions.
candidate = root / 'firmware/botbase/sys-botbase/source/main.c'
if candidate.exists():
    found = re.findall(r'strcmp\(argv\[0\],\s*"([^"]+)"\)', candidate.read_text(encoding='utf-8'))
    assert len(found) == len(set(found)) == 55
    assert set(found) == koi | {'getCapabilities', 'getProtocolVersion'}
    print('Platform candidate: 55 command names (53 legacy + 2 extensions).')
