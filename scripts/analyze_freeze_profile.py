"""Offline Freeze profile log analysis. Never contacts a console."""
import argparse
import json
import math
import re
from pathlib import Path

PROFILE = """epoch enabled loops active_loops grace_loops no_process attach_attempts attach_success attach_ns
heap_queries heap_ns heap_missing detach_ns stop_checks stop_rejected stop_ns guard_checks guard_rejected guard_ns
svc_calls svc_failed svc_ns bytes_attempted bytes_svc_success legacy_cycles batch_cycles execute_ns
wait_ns hold_ns active_blocks batch fault""".split()
LOCK = """epoch enabled read_calls read_wait_ns read_hold_ns read_max_wait_ns read_max_hold_ns
other_calls other_wait_ns other_hold_ns other_max_wait_ns other_max_hold_ns""".split()
GAUGES = {"epoch", "enabled", "active_blocks", "batch", "fault"}

def parse_record(line, name, fields):
    marker = name + " "
    if marker not in line:
        return None
    raw = line.split(marker, 1)[1].strip()
    values = {}
    for pair in raw.split():
        match = re.fullmatch(r"([a-z0-9_]+)=([0-9]+)", pair)
        if not match:
            raise ValueError(f"Malformed {name}: {pair}")
        key, number = match.groups()
        if key in values or key not in fields:
            raise ValueError(f"Unexpected or duplicate {name} field: {key}")
        values[key] = int(number)
        if values[key] > 2**64 - 1:
            raise ValueError("Counter exceeds uint64")
    if set(values) != set(fields):
        raise ValueError(f"Missing {name} fields: {sorted(set(fields)-set(values))}")
    if values["enabled"] not in (0, 1):
        raise ValueError("Invalid enabled flag")
    return values

def require(ok, message):
    if not ok:
        raise ValueError(message)

def validate(p, lock):
    require(p["batch"] in (0, 1) and p["fault"] in (0, 1) and p["active_blocks"] <= 255, "Invalid profile gauge")
    require(p["active_loops"] <= p["loops"], "Active loop count exceeds loops")
    require(p["no_process"] + p["grace_loops"] + p["attach_attempts"] <= p["active_loops"], "Active loop accounting")
    require(p["heap_queries"] <= p["attach_success"] <= p["attach_attempts"], "Session counts inconsistent")
    require(p["heap_missing"] + p["legacy_cycles"] + p["batch_cycles"] <= p["heap_queries"], "Heap/executor counts inconsistent")
    require(p["stop_rejected"] <= p["stop_checks"], "Stop rejection count")
    require(p["guard_checks"] == p["guard_rejected"] + p["svc_calls"], "Guard/native count mismatch")
    require(p["svc_failed"] <= p["svc_calls"] and p["bytes_svc_success"] <= p["bytes_attempted"], "Native write counts inconsistent")
    require(p["stop_ns"] + p["guard_ns"] + p["svc_ns"] <= p["execute_ns"], "Nested executor times exceed enclosing time")
    require(p["attach_ns"] + p["heap_ns"] + p["detach_ns"] + p["execute_ns"] <= p["hold_ns"], "Worker nested time exceeds lock hold")
    if lock:
        require((p["epoch"],p["enabled"]) == (lock["epoch"],lock["enabled"]), "Lock snapshot epoch/state mismatch")
        for group in ("read","other"):
            for time in ("wait","hold"):
                require(lock[f"{group}_max_{time}_ns"] <= lock[f"{group}_{time}_ns"], "Lock maximum exceeds total")
            if not lock[f"{group}_calls"]:
                require(not any(lock[f"{group}_{key}"] for key in ("wait_ns","hold_ns","max_wait_ns","max_hold_ns")), "Time without dispatch calls")

def load(text):
    snapshots = []
    previous = None
    for line in text.splitlines():
        p = parse_record(line, "FreezeProfileV1", PROFILE)
        if p is not None:
            snapshots.append({"profile": p, "lock": None})
        lock = parse_record(line, "FreezeLockProfileV1", LOCK)
        if lock is not None:
            require(snapshots and snapshots[-1]["lock"] is None, "Orphan or duplicate lock snapshot")
            snapshots[-1]["lock"] = lock
    require(bool(snapshots), "No FreezeProfileV1 snapshots found")
    for item in snapshots:
        p, lock = item["profile"], item["lock"]
        validate(p, lock)
        if previous and p["epoch"] == previous["profile"]["epoch"]:
            require(all(p[k] >= previous["profile"][k] for k in PROFILE if k not in GAUGES), "Counter regression in same epoch; split rebooted logs")
            if lock and previous["lock"]:
                require(all(lock[k] >= previous["lock"][k] for k in LOCK if k not in GAUGES), "Lock counter regression in same epoch")
        elif previous:
            require(p["epoch"] > previous["profile"]["epoch"], "Epoch regression; split rebooted logs")
        previous = item
    return snapshots

def ratio(n, d):
    return n / d if d else None

def summarize(item, seconds=None):
    p, lock = item["profile"], item["lock"]
    cycles = p["legacy_cycles"] + p["batch_cycles"]
    mode = "mixed" if p["legacy_cycles"] and p["batch_cycles"] else "legacy" if p["legacy_cycles"] else "batch" if p["batch_cycles"] else "no_cycles"
    metrics = {
        "mode": mode, "cycles": cycles,
        "svc_calls_per_cycle": ratio(p["svc_calls"], cycles),
        "svc_success_bytes_per_cycle": ratio(p["bytes_svc_success"], cycles),
        "mean_svc_us": ratio(p["svc_ns"]/1000,p["svc_calls"]),
        "mean_write_guard_us": ratio(p["guard_ns"]/1000,p["guard_checks"]),
        "mean_stop_check_us": ratio(p["stop_ns"]/1000,p["stop_checks"]),
        "mean_attach_us": ratio(p["attach_ns"]/1000,p["attach_attempts"]),
        "mean_heap_query_us": ratio(p["heap_ns"]/1000,p["heap_queries"]),
        "mean_detach_us": ratio(p["detach_ns"]/1000,p["attach_success"]),
        "mean_execute_us_per_executor_cycle": ratio(p["execute_ns"]/1000,cycles),
        "mean_worker_wait_us": ratio(p["wait_ns"]/1000,p["loops"]),
        "mean_worker_hold_us": ratio(p["hold_ns"]/1000,p["loops"]),
        "svc_share_of_execute": ratio(p["svc_ns"],p["execute_ns"]),
        "guard_and_stop_share_of_execute": ratio(p["guard_ns"]+p["stop_ns"],p["execute_ns"]),
    }
    if lock:
        for group in ("read","other"):
            for stage in ("wait","hold"):
                metrics[f"mean_dispatch_{group}_{stage}_us"] = ratio(lock[f"{group}_{stage}_ns"]/1000,lock[f"{group}_calls"])
                metrics[f"max_dispatch_{group}_{stage}_us"] = lock[f"{group}_max_{stage}_ns"]/1000 if lock[f"{group}_calls"] else None
    if seconds is not None:
        require(math.isfinite(seconds) and seconds > 0, "Elapsed seconds must be positive and finite")
        require(p["enabled"] == 0, "Elapsed rate requires stopped profile")
        metrics.update(elapsed_seconds_supplied=seconds,svc_calls_per_second=p["svc_calls"]/seconds,
                       svc_success_bytes_per_second=p["bytes_svc_success"]/seconds,
                       worker_hold_share_of_supplied_interval=p["hold_ns"]/1e9/seconds)
    warnings = ["Timing includes profiling overhead; nested durations are not additive.",
                "SVC success is not independent readback; hardware provenance is not established by this parser."]
    if p["enabled"]: warnings.append("Profile still enabled; cumulative snapshot, not completed run.")
    if mode in ("mixed","no_cycles"): warnings.append("No pure-mode comparison possible.")
    if p["fault"] or p["svc_failed"] or p["guard_rejected"] or p["stop_rejected"]: warnings.append("Fault/rejection detected; inspect raw counters before comparing.")
    if not lock: warnings.append("No Legacy dispatch lock snapshot; cannot infer read-side contention.")
    return {"raw":item,"metrics":metrics,"warnings":warnings}

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("log",type=Path)
    ap.add_argument("--elapsed-seconds",type=float,help="Externally measured full enabled interval, only for final stopped snapshot")
    ap.add_argument("--baseline",type=Path,help="Separate matched-workload profile log")
    ap.add_argument("--baseline-seconds",type=float)
    ap.add_argument("--output",type=Path)
    args=ap.parse_args()
    items=load(args.log.read_text(encoding="utf-8"))
    result={"schema":1,"hardware_verified":False,"source":"user_supplied_log_unverified","snapshots":len(items),
            "final":summarize(items[-1],args.elapsed_seconds)}
    if args.baseline:
        base=load(args.baseline.read_text(encoding="utf-8"))
        result["baseline"]=summarize(base[-1],args.baseline_seconds)
        a,b=result["final"],result["baseline"]
        require(a["metrics"]["mode"] in ("legacy","batch") and b["metrics"]["mode"] in ("legacy","batch") and a["metrics"]["mode"]!=b["metrics"]["mode"],"Comparison requires distinct pure Legacy/Batch modes")
        require(not a["raw"]["profile"]["enabled"] and not b["raw"]["profile"]["enabled"],"Comparison requires stopped profiles")
        keys=("svc_calls_per_cycle","svc_success_bytes_per_cycle","mean_svc_us","mean_execute_us_per_executor_cycle","mean_worker_wait_us","mean_worker_hold_us","mean_dispatch_read_wait_us","mean_dispatch_read_hold_us")
        result["comparison"]={k:ratio(a["metrics"][k],b["metrics"][k]) if a["metrics"].get(k) is not None and b["metrics"].get(k) not in (None,0) else None for k in keys}
        result["comparison_warning"]="Ratios final/baseline only. Confirm identical workload, interval, firmware, readback and no failures separately; no automatic speedup verdict."
    elif args.baseline_seconds is not None:
        ap.error("--baseline-seconds requires --baseline")
    output=json.dumps(result,indent=2,allow_nan=False)
    if args.output:
        args.output.parent.mkdir(parents=True,exist_ok=True)
        args.output.write_text(output+"\n",encoding="utf-8")
    print(output)
if __name__=="__main__":
    main()
