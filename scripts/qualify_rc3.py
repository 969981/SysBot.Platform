"""Validate exact successful run metadata (retrieve from GitHub API, do not hand edit). No publishing."""
import argparse,json,re,pathlib
p=argparse.ArgumentParser()
p.add_argument("--commit",required=True);p.add_argument("--runs",required=True,type=pathlib.Path);p.add_argument("--output",required=True,type=pathlib.Path)
a=p.parse_args()
if not re.fullmatch("[0-9a-f]{40}",a.commit):p.error("full SHA required")
runs=json.loads(a.runs.read_text())
if isinstance(runs,dict):runs=runs["workflow_runs"]
required={("baseline-acceptance.yml","push"),("baseline-acceptance.yml","pull_request"),("docker-build-acceptance.yml","pull_request"),("legacy-benchmark-comparison.yml","push"),("legacy-benchmark-comparison.yml","pull_request"),("legacy-compatibility-audit.yml","push"),("legacy-compatibility-audit.yml","pull_request"),("build-rc3.yml","push")}
verified={}
for run in runs:
    if run.get("head_sha")!=a.commit or run.get("head_branch")!="feat/legacy-performance-v2.5.2":continue
    key=(run.get("path","").split("/")[-1],run.get("event"))
    if key in required and (key not in verified or run["id"]>verified[key]["id"]):verified[key]=run
missing=[str(k) for k in sorted(required) if k not in verified or verified[k]["status"]!="completed" or verified[k]["conclusion"]!="success"]
if missing:raise SystemExit("RC3 gate not satisfied: "+", ".join(missing))
out={"schema":1,"commit":a.commit,"qualification":"exact_ci_passed_hardware_unverified","hardware_verified":False,"release":False,"runs":[{"workflow":k[0],"event":k[1],"id":verified[k]["id"],"url":verified[k]["html_url"]} for k in sorted(required)]}
a.output.write_text(json.dumps(out,indent=2)+"\n")
print(json.dumps(out,indent=2))
