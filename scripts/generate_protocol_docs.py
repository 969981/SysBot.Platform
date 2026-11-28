import json
import sys
from pathlib import Path

root = Path(__file__).resolve().parents[1]
data = json.loads((root / "protocol/wire-contract-draft.json").read_text(encoding="utf-8"))
lines = ["# Botbase command reference (static draft)", "", "Generated from wire-contract-draft.json. Encoder presence is not hardware verification.", "", "| Command | Arguments | TCP reply | USB reply | Availability |", "| --- | --- | --- | --- | --- |"]
def esc(value):
    return str(value).replace("|", "\\|")
for command in data["commands"]:
    cells = [command["name"], command["args"] or "—", command["tcp"], command["usb"], command["sdk_profile_availability"]]
    lines.append("| " + " | ".join(map(esc, cells)) + " |")
result = "\n".join(lines) + "\n"
path = root / "docs/protocol/reference.md"
if "--check" in sys.argv:
    assert path.read_text(encoding="utf-8") == result, "Generated reference is stale"
else:
    path.write_text(result, encoding="utf-8")
