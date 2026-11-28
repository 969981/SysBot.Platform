# Freeze runtime profile V1 (experimental instrumentation)

No hardware measurements yet. The existing FreezeStats calls field counts callback attempts, not necessarily native write calls. This optional profile measures the actual process_session guard and debug_handle_write/SVC call boundary separately, without adding protocol replies. All operations are serialized by the existing freezeMutex. Default off; normal batch default off. No new write behavior, retries, or rollback. A successful SVC return is not independent readback.

```text
configure freezeProfile 1
configure freezeProfileStats 1
configure freezeProfile 0
configure freezeProfileStats 1
```

These are no-ACK Legacy configure commands; stats are local diagnostic printf only, not a TCP/USB response. Start resets counters and increments process-local epoch; stop preserves counters. Obtain local logs with your existing device logging mechanism (availability depends on environment). Do not treat a missing log as zero data. Do not poll excessively: formatting is under the freeze lock.

Counters include worker loops, active/absence/grace, attach attempts/success and duration (failed open may include cleanup), heap queries/missing and duration, detach duration, pre-slot stop checks/rejections, write guard checks/rejections, actual SVC attempts/failure/duration, attempted and SVC-success bytes, legacy/batch executor cycles, execution and lock wait/hold duration. Durations are cumulative nanoseconds, and overlapping nested timings must not be summed. Profile instrumentation itself adds timing overhead. No histogram/percentile evidence yet.

## Physical A/B
Use a disposable offline test state and same firmware, workload, freezeRate and SDK. First collect Legacy baseline; then separately opt in to batch only after readback/rollback preparation. Start fresh profile per mode, allow startup grace, capture a fixed interval and stop; compare exact successful write counts, readback and SVC bytes, time, lock wait and hold. Record firmware hash, Switch OS/Atmosphere, game/title, workload size/layout, interval and configuration separately. No experimental write replay. Batch failure remains latched until clear/reconfiguration as already implemented. Do not infer kernel internals, physical speedup or island delivery reliability from host fixtures. Host native access test checks 4 guard attempts, 2 actual mock SVC calls (1 failed), 2 rejected guards and byte counters, not real Switch SVC.
