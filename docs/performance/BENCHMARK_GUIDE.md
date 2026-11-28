# Performance Foundation — first increment

Run offline (Windows/Linux, .NET 10):
```sh
dotnet run --project src/SysBot.Cli -c Release -- benchmark --iterations 30 --output artifacts/performance
python scripts/test_benchmark_report.py artifacts/performance
dotnet run --project benchmarks/SysBot.Benchmarks -c Release -- --filter '*CodecBenchmarks*' --exporters json
```

The CLI uses deterministic bytes, 3 warmups, nearest-rank percentiles, logical payload throughput, and synchronous current-thread allocation totals only for codec tests. Async loopback allocation is intentionally null. Loopback exercises the actual typed SDK against a scripted localhost TCP peer. It checks all returned bytes; simulated pointer and multi commands do not resolve real addresses or execute device syscalls. USB codec uses 512-byte simulated fragments, not a USB driver. Existing FakeUsbEndpoint and protocol golden tests remain in baseline CI. BDN is built in CI, not run as a timing gate. CI smoke uses 5 samples; not sufficient for meaningful P99 comparisons. For local comparisons use many samples, Release builds, same machine and runtime, repeated trials, no debugger; do not mix codec and device results.

Outputs JSON, CSV, Markdown. Report is explicitly offline and hardware_verified=false. GitHub hosted timings are informational. Actual original/Platform TCP/USB comparison must use an authorized real device, fixed known read-only fixture with expected bytes, same firmware/OS, transport, network and test conditions. Record firmware and SDK commits, profile, build/title identity, payload size, counts, p50/p95/p99, failures, throughput and exact test fixture. No writes, address scanning or automatic replay. Compare only supported sizes for each profile. Physical runner/CLI and fixture approval remain pending.

Docker uses existing SDK build image:
```sh
docker build --target sdk -t sysbot-sdk .
docker run --rm -v "$PWD:/workspace" -w /workspace --entrypoint dotnet sysbot-sdk run --project src/SysBot.Cli -c Release -- benchmark --iterations 30 --output artifacts/performance
```

For physical endpoint measurements see [SWITCH_BENCHMARK.md](../hardware/SWITCH_BENCHMARK.md). Separate from the offline CLI; no hardware results yet.

Phase 6A expands offline benchmark to seven payload sizes and seven core scenarios plus batch/pointer (51 rows), with same-run scalar vs runtime HEX comparison and reusable caller buffer. SBP/2 TCP loopback and synthetic USB endpoint are not hardware results. See [Phase 6 optimization](PHASE6_OPTIMIZATION.md).
