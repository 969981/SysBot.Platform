"""ABBA offline comparison against exact SDK worktrees; never certify hardware."""
import argparse,json,pathlib,subprocess,tempfile,xml.sax.saxutils as xml,contextlib,statistics
p=argparse.ArgumentParser()
p.add_argument("--baseline",default="v2.5.1")
p.add_argument("--candidate",default="HEAD")
p.add_argument("--iterations",type=int,default=100)
p.add_argument("--output",required=True)
p.add_argument("--baseline-flavor",choices=["modern","legacy"],default="modern")
p.add_argument("--candidate-flavor",choices=["modern","legacy"],default="modern")
a=p.parse_args()
if not 1<=a.iterations<=1000: p.error("iterations must be 1..1000")
root=pathlib.Path(__file__).resolve().parents[1]
out=pathlib.Path(a.output).resolve()
out.mkdir(parents=True,exist_ok=True)
def git(*args): return subprocess.check_output(["git","-C",str(root),*args],text=True).strip()
harness=(root/"src/SysBot.Cli/BenchmarkCli.cs").read_text(encoding="utf-8")
def load(path): return json.loads(path.read_text(encoding="utf-8"))
def save(path,data): path.write_text(json.dumps(data,indent=2),encoding="utf-8")
with tempfile.TemporaryDirectory(prefix="sysbot-bench-") as tmp,contextlib.ExitStack() as cleanup:
    tmp=pathlib.Path(tmp)
    builds={}
    for name,ref in (("baseline",a.baseline),("candidate",a.candidate)):
        sha=git("rev-parse","--verify",ref+"^{commit}")
        work=tmp/(name+"-worktree")
        subprocess.run(["git","-C",str(root),"worktree","add","--detach",str(work),sha],check=True)
        cleanup.callback(subprocess.run,["git","-C",str(root),"worktree","remove","--force",str(work)],check=True)
        project=tmp/(name+"-harness");project.mkdir()
        sdk=xml.escape(str(work/"src/SysBot.Base/SysBot.Base.csproj"))
        (project/"Harness.csproj").write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><DefineConstants>COMMON_LEGACY_BENCHMARK</DefineConstants></PropertyGroup><ItemGroup><ProjectReference Include="{sdk}" /></ItemGroup></Project>',encoding="utf-8")
        (project/"BenchmarkCli.cs").write_text(harness,encoding="utf-8")
        (project/"Program.cs").write_text("return await BenchmarkCli.RunAsync(args);",encoding="utf-8")
        flavor=a.baseline_flavor if name=="baseline" else a.candidate_flavor
        subprocess.run(["dotnet","build","-c","Release",f"-p:AcnhLegacy={str(flavor=='legacy').lower()}",str(project/"Harness.csproj")],check=True)
        builds[name]=(sha,project/"bin/Release/net10.0/Harness.dll")
    order=["baseline","candidate","candidate","baseline"]
    paths=[]
    for idx,name in enumerate(order,1):
        sha,dll=builds[name]
        target=out/f"{idx:02d}-{name}"
        subprocess.run(["dotnet",str(dll),"--iterations",str(a.iterations),"--output",str(target)],check=True)
        report=target/"benchmark.json"
        d=load(report);d["source_commit"]=sha;d["abba_round"]=idx
        assert all(r["iterations"]==a.iterations for r in d["results"])
        save(report,d);paths.append(report)
    pairs=[]
    for i,(left,right) in enumerate(((0,1),(3,2)),1):
        target=out/f"compare-pair-{i}.json"
        subprocess.run(["python3",str(root/"scripts/compare_legacy_benchmark.py"),str(paths[left]),str(paths[right]),"--output",str(target)],check=True)
        pairs.append(load(target))
    def index(report): return {(r["scenario"],r["bytes"]):r for r in report["results"]}
    raw=[index(load(path)) for path in paths]
    assert all(x.keys()==raw[0].keys() for x in raw)
    rows=[]
    for key in sorted(raw[0]):
        arows=[raw[i][key] for i in (0,3)]
        brows=[raw[i][key] for i in (1,2)]
        row={"scenario":key[0],"bytes":key[1]}
        for metric in ("p50_us","p95_us","p99_us","mean_us","mib_per_second","allocated_bytes"):
            for name,values in (("baseline",arows),("candidate",brows)):
                v=[r[metric] for r in values]
                row[name+"_"+metric]=statistics.median(v) if all(x is not None for x in v) else None
        row["p95_speedup"]=row["baseline_p95_us"]/row["candidate_p95_us"] if row["candidate_p95_us"] else None
        row["throughput_ratio"]=row["candidate_mib_per_second"]/row["baseline_mib_per_second"] if row["baseline_mib_per_second"] else None
        rows.append(row)
    summary=dict(schema=1,environment="offline_simulation",hardware_verified=False,order=order,
                 aggregation="median of two per-run summaries; not pooled percentiles",iterations_per_round=a.iterations,
                 baseline_commit=builds["baseline"][0],candidate_commit=builds["candidate"][0],
                 baseline_flavor=a.baseline_flavor,candidate_flavor=a.candidate_flavor,results=rows)
    save(out/"compare.json",summary)
