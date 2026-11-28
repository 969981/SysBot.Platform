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

## Legacy dispatch lock evidence and offline analyzer
While FreezeProfile is enabled, a separate FreezeLockProfileV1 snapshot logs read/other dispatch counts, wait/hold totals and maxima. The read class covers peek/peekMulti/absolute/main and pointerPeek variants, not pointer-address queries or screenshot. Legacy dispatch owns freezeMutex across parsing, command execution, response encoding and sink writes. Wait includes all contenders, not solely Freeze; hold includes transport sink, not pure kernel latency. SBP/2 ProcessSession-owned locks are not instrumented here. Epoch token captured before acquisition and matched under the lock; profile changes exclude straddling commands. No timestamp reads in dispatch when disabled. Logging snapshots under lock can perturb timing; sample sparingly. Stats command is not included in its own snapshot. No lock scope change.

Offline tool (no console connection):

```sh
python scripts/analyze_freeze_profile.py batch.log --elapsed-seconds 60 --baseline legacy.log --baseline-seconds 60 --output freeze-report.json
```

Supply separate single-runtime logs, capture final stopped snapshots, use externally measured full enabled intervals. Strict field/monotonic/accounting validation; zero denominators return null, missing logs fail. Output raw counters, means, maxima, ratios, warnings, never marks hardware verified. No automatic speedup verdict; compare identical workload and independent readback evidence. Nested durations not additive. Counter reset/reboot logs must be separated; parser cannot distinguish every reboot with reused epoch. No percentiles from cumulative counters. Tests use synthetic logs and portable classification/counters, not real contention or SVC timing.

## Experimental read response ownership
`configure readUnlockExperimental 1` enables a narrow Legacy experiment (default off; disable with 0). Successful staged memory reads (peek variants and pointerPeek variants) retain their existing allocated/pool buffer after final PID check and handle close; the serialized dispatcher transfers ownership to ResponseSink, marks the response emitted, releases freezeMutex, then encodes and sends synchronously before returning to transport echo/unbind. No second full-size allocation, no new worker, no response reordering, no mutation retry. Failure/empty responses, metadata, pointer address-only, screenshot, HID and writes keep prior path. USB framing and TCP HEX bytes unchanged. Snapshot may become older while freeze runs during send; not an atomic read-at-client-receipt guarantee. Transport failure after unlock is still caught by response_unbind; PERF_DISPATCH excludes deferred encode/sink time and cannot count later failure, PERF_ENCODE/SINK retain their own counters. Lock stats intentionally exclude deferred encode/sink. Main dispatch remains single-threaded and slow client can still delay other clients; does not change SBP/2. Test uses actual response and freeze modules with host pthread model, verifies exact output, ownership, failed sink release and no-ACK; 2ms artificial sink delay, observational contention results, not firmware/physical proof. Keep off pending real device comparison.
