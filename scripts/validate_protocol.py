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

# Candidate registry is the single source for dispatch and reply classification.
candidate = root / 'firmware/botbase/sys-botbase/source'
registry = candidate / 'command_registry.def'
if registry.exists():
    entries = re.findall(r'^BOTBASE_COMMAND\((\w+), (\w+), ([01])\)$', registry.read_text(encoding='utf-8'), re.M)
    names_ = [name for name, domain, reply in entries]
    assert len(names_) == len(set(names_)) == 56
    assert set(names_) == koi | {'getCapabilities', 'getProtocolVersion', 'getPerformanceMetrics'}
    native_reply = {c['name'] for c in wire if c['effect'] == 'read'} | {'getSwitchTime', 'setSwitchTime', 'resetSwitchTime', 'getCapabilities', 'getProtocolVersion', 'getPerformanceMetrics'}
    assert {name for name, domain, reply in entries if reply == '1'} == native_reply
    for name, domain, reply in entries:
        source = (candidate / f'domain_{domain}.c').read_text(encoding='utf-8')
        assert len(re.findall(r'\bint command_' + re.escape(name) + r'\s*\(', source)) == 1, name
    handlers = [name for p in candidate.glob('domain_*.c') for name in re.findall(r'\bint command_(\w+)\s*\(', p.read_text(encoding='utf-8'))]
    assert sorted(handlers) == sorted(names_)
    print('Platform candidate: 56 registry handlers, reply flags and domain definitions consistent.')
