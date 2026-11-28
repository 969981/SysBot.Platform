# Baseline evidence ledger
Pinned main: fec33f047e22ebf09426e05001ee964a393f0939. This is a source baseline, not a measured performance baseline.
Known source behavior: response.c encodes 256 input bytes per TCP output slice; backend_memory.c allocates bounded full read results; peekMulti already shares an attach; pointer chains are resolved independently. The current candidate cap is 2 MiB. USB uses binary payloads, TCP HEX. All proposed optimizations must preserve old framing and read failure semantics.
Actual comparison data: NOT COLLECTED. No Switch attached in hosted CI. Do not infer speedup from simulated benchmark results. Use separate reports for OriginalTcp25, KoiTcp25, KoiUsb25, PlatformTcp1, PlatformUsb1.
