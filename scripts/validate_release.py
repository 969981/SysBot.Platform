import json
import re
import sys
from pathlib import Path
run=json.loads(Path(sys.argv[1]).read_text())
sha=sys.argv[2]
assert re.fullmatch(r"[0-9a-f]{40}",sha)
assert run["head_sha"]==sha and run["head_branch"]=="main" and run["event"]=="push"
assert run["status"]=="completed" and run["conclusion"]=="success"
assert run["path"]==".github/workflows/baseline-acceptance.yml"
versions=json.loads(Path("versions.json").read_text())
assert versions["channel"] in ("preview","rc") and versions["hardware_verified"] is False
for key in ("sdk","cli","firmware"):
    assert re.fullmatch(r"\d+\.\d+\.\d+-"+versions["channel"]+r"\.\d+",versions[key])
print("tag=platform-v"+versions["firmware"])
print("sha="+sha)
