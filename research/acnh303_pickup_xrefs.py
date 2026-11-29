#!/usr/bin/env python3
"""Read-only, pinned ACNH 3.0.3 pickup research. No runtime hooks or offsets emitted."""
import argparse
import collections
import hashlib
import json
import struct
import sys
from pathlib import Path

BASE = 0x100000
# Ghidra VAs, not heap addresses. Roles are hypotheses unless separately verified.
TARGETS = {
    0x0242E2CC: "pickup_demo_candidate",
    0x016E49E4: "field_to_inventory_candidate",
    0x026738B0: "player_slot_inventory_dispatch",
    0x02673A50: "inventory_transaction_candidate",
    0x027FAA50: "inventory_insert_or_stack",
    0x0232697C: "eligibility_predicate",
    0x025579BC: "eligibility_consumer",
    0x02582D8C: "player_slot_mapping_candidate",
    0x02583354: "player_object_lookup_candidate",
    0x02332B04: "scene_actor_lookup_candidate",
    0x008FE020: "scene_actor_effect_candidate",
    0x008FE104: "alternate_actor_effect_candidate",
    0x02673DE0: "inventory_success_callback",
    0x02674420: "inventory_post_update",
    0x02674040: "alternate_inventory_callback",
    0x022BBC50: "alternate_item_path",
    0x02546F34: "post_action_predicate",
    0x02374E74: "post_action_dispatch",
    0x022C0670: "field_message_dispatch",
    0x01A50970: "field_system_lookup",
    0x012E5290: "grid_dispatch",
    0x012E5870: "grid_write_notify",
    0x012E4B00: "grid_to_work_snapshot",
    0x012E6150: "work_snapshot_consumer",
}
FOCUS = (0x0242E2CC, 0x026738B0, 0x02673A50, 0x02332B04, 0x02673DE0, 0x02674420,
         0x02582D8C, 0x02583354, 0x012E5870, 0x022C0670)
NSO_SHA = "68c7fbeda353f8e4a283eac6a9b99e713e72a327048214bf6a4e7214616b87c1"
ELF_SHA = "145903c25d37a7c90e8818440bcf462b3dca490e11e45cf435605ab00d709664"
BUILD = "ff1d1c05670db6021c85b624a710b96300000000000000000000000000000000"
def sha(data):
    return hashlib.sha256(data).hexdigest()

def direct(word, pc):
    if word & 0x7c000000 != 0x14000000:
        return None
    imm = word & 0x03ffffff
    if imm & 0x02000000:
        imm -= 0x04000000
    return pc + (imm << 2)

def selftest():
    assert direct(0x94000003, 0x100) == 0x10c
    assert direct(0x17ffffff, 0x100) == 0xfc
    assert direct(0xd63f0000, 0x100) is None
    assert direct(0x54000040, 0x100) is None
    assert len(TARGETS) == 24 and all(x % 4 == 0 for x in TARGETS)
    print("pickup decoder synthetic selftest passed")

def run(root, out):
    sys.path.insert(0, str(root / "Scripts"))
    import acnh303_r100_nso_decode as dec
    from acnh303_round11_elf_xref import parse_elf, get_bytes_va
    from capstone import Cs, CS_ARCH_ARM64, CS_MODE_ARM
    elf, nso, mapped, segments, raw, tags, rel = dec.decode(root)
    if (sha(elf), sha(nso), nso[0x40:0x60].hex()) != (ELF_SHA, NSO_SHA, BUILD):
        raise ValueError("pinned input identity mismatch")
    es = parse_elf(elf)
    base = min(s["vaddr"] for s in es) & ~0xfff
    executable = [s for s in es if s["flags"] & 1]
    start, code = mapped[0]
    end = start + len(code)
    if len(code) % 4:
        raise ValueError("unaligned text")
    for off in range(0, len(code), 4096):
        b = code[off:off+4096]
        if get_bytes_va(elf, executable, base + start + off, len(b)) != b:
            raise ValueError("NSO/ELF executable bytes differ")
    cs = Cs(CS_ARCH_ARM64, CS_MODE_ARM)
    def va(x): return f"0x{x + BASE:08X}"
    def window(pc, before=24, after=48):
        lo, hi = max(start, pc-before), min(end, pc+after)
        return [{"va": va(i.address), "rva": hex(i.address), "bytes": bytes(i.bytes).hex(),
                 "mnemonic": i.mnemonic, "operands_rva": i.op_str}
                for i in cs.disasm(code[lo-start:hi-start], lo)]
    targets = {a-BASE: name for a, name in TARGETS.items()}
    if not all(start <= a < end for a in targets):
        raise ValueError("target outside executable segment")
    inbound = collections.defaultdict(list)
    for idx, (w,) in enumerate(struct.iter_unpack("<I", code)):
        pc = start + idx*4
        dest = direct(w, pc)
        if dest in targets:
            inbound[dest].append({"site_va": va(pc), "target_va": va(dest),
                                 "kind": "BL" if w & 0x80000000 else "B",
                                 "context": window(pc)})
    # Bounded linear regions deliberately not called a CFG or function body.
    # Record candidate callsites, stores and indirect calls; no claimed actor binding.
    focus = []
    for a in FOCUS:
        pc = a-BASE
        rows = window(pc, 0, 0x500)
        calls, stores, indirect = [], [], []
        for i in rows:
            loc = int(i["rva"], 16)
            dest = direct(int.from_bytes(bytes.fromhex(i["bytes"]), "little"), loc)
            if dest is not None:
                calls.append({"site_va": i["va"], "target_va": va(dest), "kind": i["mnemonic"]})
            if i["mnemonic"].startswith(("str", "stp", "stur", "stlr")):
                stores.append(i)
            if i["mnemonic"] in ("blr", "br"):
                indirect.append(i)
        focus.append({"entry_va": va(pc), "window_bytes": 0x500, "instructions": rows,
                      "direct_edges": calls, "store_candidates": stores, "indirect_edges": indirect,
                      "function_boundary_proven": False})
    # Count and expose existing decompiler anchors only, not copy proprietary code.
    source_refs = []
    for address in TARGETS:
        key = f"{address:08x}"
        p = root / "derived/3.0.3/ghidra12.2/c" / key[4:6] / (key + ".c")
        if p.is_file():
            data = p.read_bytes()
            source_refs.append({"va": va(address-BASE), "path": str(p.relative_to(root)),
                                "sha256": sha(data), "bytes": len(data)})
    report = {
        "schema": "acnh303-pickup-xrefs-v1", "build_id": BUILD,
        "source_commit": "6cd2e7bb29635493683c3f41d4051fad9d3eaa22",
        "elf_sha256": ELF_SHA, "nso_sha256": NSO_SHA, "matched_text_bytes": len(code),
        "targets": [{"va": va(a), "role_candidate": targets[a], "inbound": inbound[a]} for a in targets],
        "focus": focus, "decompiler_refs": source_refs, "runtime_verified": False,
        "recipient_identity_proven": False, "field_removal_proven": False,
        "collection_proven": False,
        "limitations": "Direct B/BL only; bounded linear windows may cross functions; stores and calls do not prove reachability, actor identity, mutation ownership, synchronization or persistence."
    }
    out.mkdir(parents=True, exist_ok=True)
    (out/"pickup_xrefs.json").write_text(json.dumps(report, indent=2)+"\n", encoding="utf-8")
    summary = {"matched_text_bytes": len(code), "targets": len(targets),
               "direct_branch_candidates": sum(map(len, inbound.values())),
               "inbound_counts": {va(a): len(inbound[a]) for a in targets},
               "focus_windows": len(focus), "source_refs": len(source_refs),
               "runtime_verified": False, "collection_proven": False}
    (out/"pickup_summary.json").write_text(json.dumps(summary, indent=2)+"\n", encoding="utf-8")
    print(json.dumps(summary, indent=2))

if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--root", type=Path)
    p.add_argument("--out", type=Path)
    p.add_argument("--selftest", action="store_true")
    args = p.parse_args()
    if args.selftest:
        selftest()
    else:
        if args.root is None or args.out is None:
            p.error("--root and --out required")
        run(args.root.resolve(), args.out)
