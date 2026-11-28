"""Run identical common offline harness against exact baseline and candidate SDK worktrees."""
import argparse,json,pathlib,subprocess,tempfile,xml.sax.saxutils as xml
p=argparse.ArgumentParser()
p.add_argument("--baseline",default="v2.5.1")
p.add_argument("--candidate",default="HEAD")
p.add_argument("--iterations",type=int,default=30)
p.add_argument("--output",required=True)
a=p.parse_args()
if not 1<=a.iterations<=1000: p.error("iterations must be 1..1000")
root=pathlib.Path(__file__).resolve().parents[1]
out=pathlib.Path(a.output).resolve()
out.mkdir(parents=True,exist_ok=True)
def git(*args): return subprocess.check_output(["git","-C",str(root),*args],text=True).strip()
harness=(root/"src/SysBot.Cli/BenchmarkCli.cs").read_text(encoding="utf-8")
for name,ref in (("baseline",a.baseline),("candidate",a.candidate)):
    sha=git("rev-parse","--verify",ref+"^{commit}")
    with tempfile.TemporaryDirectory(prefix="sysbot-bench-") as tmp:
        tmp=pathlib.Path(tmp)
        work=tmp/"worktree"
        subprocess.run(["git","-C",str(root),"worktree","add","--detach",str(work),sha],check=True)
        try:
            project=tmp/"harness";project.mkdir()
            sdk=xml.escape(str(work/"src/SysBot.Base/SysBot.Base.csproj"))
            (project/"Harness.csproj").write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><DefineConstants>COMMON_LEGACY_BENCHMARK</DefineConstants></PropertyGroup><ItemGroup><ProjectReference Include="{sdk}" /></ItemGroup></Project>',encoding="utf-8")
            (project/"BenchmarkCli.cs").write_text(harness,encoding="utf-8")
            (project/"Program.cs").write_text("return await BenchmarkCli.RunAsync(args);",encoding="utf-8")
            target=out/name
            subprocess.run(["dotnet","run","-c","Release","--project",str(project/"Harness.csproj"),"--","--iterations",str(a.iterations),"--output",str(target)],check=True)
            report=target/"benchmark.json"
            d=json.loads(report.read_text(encoding="utf-8"));d["source_commit"]=sha
            report.write_text(json.dumps(d,indent=2),encoding="utf-8")
        finally:
            subprocess.run(["git","-C",str(root),"worktree","remove","--force",str(work)],check=True)
subprocess.run(["python3",str(root/"scripts/compare_legacy_benchmark.py"),str(out/"baseline/benchmark.json"),str(out/"candidate/benchmark.json"),"--output",str(out/"compare.json")],check=True)
