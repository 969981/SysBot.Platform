# Legacy V2.5.2 benchmark

Use the automated common harness runner: it compiles identical offline benchmark source against separate detached baseline and candidate SDK worktrees, excluding candidate-only socket tuning scenarios through COMMON_LEGACY_BENCHMARK. It records exact source commits and does not modify tracked SDK sources. For firmware-only comparison use the same device CLI against both firmware revisions with one fixed SDK. Record exact git commits, hardware, firmware mode, OS/runtime, network and settings. Assembly informational version is reported; CLI firmware label is user supplied, not attestation. Keep fixture and iteration count identical; separate offline from hardware runs.

```sh
python3 scripts/run_legacy_benchmark_comparison.py --baseline v2.5.1 --candidate HEAD --iterations 30 --output reports/ab
dotnet run -c Release --project src/SysBot.Cli -- benchmark --iterations 30 --output reports/offline
dotnet run -c Release --project src/SysBot.Cli -- benchmark-device --help
python3 scripts/compare_legacy_benchmark.py reports/base/benchmark.json reports/candidate/benchmark.json --output reports/compare.json
````

Device runner requires explicit profile/address, stable authorized read-only fixture, title/version/build ID (except known Koi USB defect), expected SHA256 per scenario, explicit firmware label. Cases: main, multi_main, pointer; 3 warmups, 1–1000 samples, max 2 MiB per fixture case and 10000 iterations overall, identity rechecked, abort on mismatch, no writes/replay. Example fixture schema (replace placeholders, do not execute against arbitrary address):

```json
{"title_id":"<16 hex>","title_version":7,"build_id":"<16 hex>","cases":[{"name":"box","kind":"main","length":344,"offset":"<known fixture offset hex>","sha256":"<64 hex>"}]}
````

Offline JSON/CSV/Markdown and device JSON/CSV contain P50/P95/P99, mean and throughput. Offline allocation counts are synchronous current-thread totals only; async scenarios report null. Socket option scenarios are loopback only. Device runner uses fixed-length facade queries (not the optional chunked SDK read mode); separate real application benchmark remains necessary. Compare script refuses mismatched scenario sets/fixture/runtime/profile and never asserts hardware certification. Use same host and no other workloads, multiple runs, retain failures. SDK metrics cover facade read/query/send and validated screen capture. CI smoke uses fake endpoint, not Switch. For 300-box scans, use a known stable fixture and application runner; actual game scans and physical USB/NEON remain pending.
