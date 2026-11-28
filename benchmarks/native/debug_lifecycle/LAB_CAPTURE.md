# DHL-013K/L laboratory handoff — read-only, frozen kernel baseline

The accepted e39005a kernel source overlay is unchanged. Runs 46131020934 and 46131556259 independently reproduced the exact enabled/disabled image and ELF hashes. The latter also built the focused runner and passed seven synthetic correlation negatives.

CI now creates a separate lab-only bundle for each profile after exact image/ELF identity and symbol proof verification. No boot configuration, install automation, production release, permission modifications, or arbitrary memory access mechanism is supplied. The ELF is retained as matching debug-symbol evidence for authorized laboratory tooling. An actual compatible device boot environment and an existing validated kernel inspection capability are external prerequisites. Do not use this bundle for ordinary gameplay, unattended deployment, or incompatible system versions. Source overlay, upstream pin and GPL license are retained alongside the corresponding research binaries.

## Actual capture gates
1. File preflight: verify_lab_bundle.py compares the image, ELF and proof with frozen_kernel_baseline.json. A successful file check does not establish that this image booted.
2. Independent operator boot confirmation: record device model, HOS, Atmosphere, selected profile, matching image and runner hashes, boot label, and conditions. Start a fresh isolated session with the focused 344 B / batch 16 / 64-read workload.
3. Preserve the runner's completed report.jsonl, not a .tmp file. Do not infer boot identity from this report alone.
4. For Enabled only, an existing authorized laboratory capture mechanism must provide just the immutable, quiescent research collector snapshot (47,120 bytes) from the same session, after the runner stops. No such live mechanism is currently verified for the physical Switch; this repository does not provide one. Do not use a whole-kernel dump, substitute user-space process reads, or weaken memory permissions. The write collector should remain unused in this read-only trial.
5. Validate the supplied snapshot with decode_kernel_collector.py and compare its 64 ready records against the serial user-mode report via analyze_focused_abba.py. Reject saturation, incomplete publication, unexpected counts/bytes and invalid timing. This is conditional correlation, not a cryptographic assertion of the boot or acquisition.
6. Repeat disabled/enabled/enabled/disabled with distinct fresh boots and the same environment. Keep original reports, snapshot and identity proof. No automatic hardware_verified=true.

## Why capture remains blocked
The current kernel's collector is an internal static object. Ordinary debug-process memory reads operate on the authorized target process, not this kernel object. No collector-specific export interface is present. An existing trusted lab debugger capable of inspecting the research kernel, or a separately reviewed new narrow export design, is required. A new export design would change the frozen kernel and must have its own source review, disabled/enabled builds and proofs. Do not present an offline decoder or CI test as live acquisition.

Status: reproducible builds and host validators passed; actual lab bundle CI pending, physical startup, actual capture and timer values pending. No write experiments.
