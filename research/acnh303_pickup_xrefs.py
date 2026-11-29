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
    0x02582A24: "session_slot_attribute",
    0x025830C0: "player_object_lookup_with_fallback",
    0x02669DE0: "object_to_manager_index",
    0x02669CC0: "object_to_session_slot",
    0x026EEC4C: "manager_index_to_object",
    0x02582FE0: "session_slot_to_local_index_candidate",
    0x0250B360: "eligible_record_ordinal_to_index",
    0x0277DA10: "valid_field_item_predicate",
    0x02649BF0: "item_acquisition_state_update",
    0x012E5AF4: "field_remove_at_coordinate",
    0x012E5E20: "field_remove_footprint",
    0x011F3520: "field_remove_wrapper",
    0x01A50CB0: "scene_layer_remove_dispatch",
    0x011F3880: "field_place_wrapper",
    0x022C1A90: "planting_state_consumer",
    0x022C04E0: "field_record_scene_dispatch",
    0x022C0370: "field_record_related_state_reset_candidate",
    0x0122A4E0: "field_scene_context_predicate",
    0x02328B10: "actor_state_adjustment_candidate",
    0x022C2B40: "secondary_field_record_scene_dispatch",
    0x022C2CD0: "secondary_field_record_consumer",
    0x022C6780: "neighbor_record_processing",
    0x022C6A80: "derived_neighbor_record_builder",
    0x022AB010: "record_copy_and_action_dispatch",
    0x022C5084: "field_record_flag_update",
    0x022C5210: "field_record_key_lookup_and_flag_update",
    0x022C4210: "field_record_slot_check",
    0x0239324C: "pickup_action_wrapper_entry_candidate",
    0x02393130: "action_context_copy_entry_candidate",
}
FOCUS = (0x0242E2CC, 0x026738B0, 0x02673A50, 0x02332B04, 0x02673DE0, 0x02674420,
         0x02582D8C, 0x02583354, 0x012E5870, 0x022C0670,
         0x02582A24, 0x025830C0, 0x02669DE0, 0x02669CC0, 0x026EEC4C, 0x02582FE0,
         0x0250B360, 0x0277DA10, 0x02649BF0, 0x012E5AF4, 0x012E5E20,
         0x011F3520, 0x01A50CB0, 0x011F3880, 0x022C1A90, 0x022C04E0, 0x022C0370, 0x0122A4E0, 0x02328B10,
         0x022C2B40, 0x022C2CD0, 0x022C6780, 0x022C6A80, 0x022AB010, 0x022C5084, 0x022C5210, 0x022C4210, 0x0239324C, 0x02393130)
# These Ghidra data VAs share a page. Page references are candidates only.
CACHE_PAGE_VA = 0x05502000
CACHE_GLOBALS = (0x05502180, 0x05502188, 0x05502190, 0x05502198, 0x055021A0)
EXPECTED_EDGES = ((0x012E54C4, 0x012E5870), (0x012E5FF8, 0x012E5870),
                  (0x012E60D8, 0x012E5870), (0x02673D1C, 0x027FAA50),
                  (0x02583378, 0x02582D8C), (0x01A50D64, 0x012E5AF4),
                  (0x022C1A84, 0x012E5AF4), (0x012E5C84, 0x012E5E20),
                  (0x012E5DC0, 0x012E5E20), (0x022C0970, 0x011F3520),
                  (0x022C065C, 0x022C0670), (0x023932A4, 0x0242E2CC),
                  (0x0242EB84, 0x016E49E4), (0x0242EBDC, 0x026738B0),
                  (0x0242EC1C, 0x02546F34), (0x0242EC40, 0x02374E74))
FIELD_DISPATCH_SITES = (0x022C5810, 0x022C66F0, 0x022C8054, 0x022C8714, 0x022C8E24, 0x022C8FC8, 0x022C90A8, 0x022C90DC)
EXPECTED_EDGES += tuple((site, 0x022C04E0) for site in FIELD_DISPATCH_SITES)
EXPECTED_EDGES += ((0x022C8FD0, 0x022C2B40), (0x022C90B0, 0x022C2B40))
ACTOR_INSTRUCTION_ANCHORS = {0x023931C0: '68424cf9', 0x023931C4: '68820cf9',
                             0x023932C8: '1f01096b', 0x023932CC: '81000054',
                             0x023932D0: '68065cb9', 0x023932D4: '08050011',
                             0x023932D8: '68061cb9'}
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

def adrp_page(word, pc):
    if word & 0x9f000000 != 0x90000000:
        return None
    imm = ((word >> 5) & 0x7ffff) << 2 | ((word >> 29) & 3)
    if imm & 0x100000:
        imm -= 0x200000
    return (pc & ~0xfff) + (imm << 12)

def selftest():
    assert direct(0x94000003, 0x100) == 0x10c
    assert direct(0x17ffffff, 0x100) == 0xfc
    assert direct(0xd63f0000, 0x100) is None
    assert direct(0x54000040, 0x100) is None
    assert len(TARGETS) == 53 and len(FOCUS) == 39 and all(x % 4 == 0 for x in TARGETS)
    assert set(FOCUS) <= TARGETS.keys()
    assert adrp_page(0x90000000, 0x1234) == 0x1000
    assert adrp_page(0xb0000000, 0x1234) == 0x2000
    assert adrp_page(0xf0ffffe0, 0x1234) == 0
    assert adrp_page(0x94000000, 0x1234) is None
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
    cache_page_refs = []
    for idx, (w,) in enumerate(struct.iter_unpack("<I", code)):
        pc = start + idx*4
        dest = direct(w, pc)
        if (w & 0x9f000000 == 0x90000000 and
                adrp_page(w, pc) == CACHE_PAGE_VA - BASE):
            cache_page_refs.append({"site_va": va(pc), "page_va": va(CACHE_PAGE_VA - BASE),
                                    "register": w & 31, "context": window(pc, 16, 80)})
        if dest in targets:
            inbound[dest].append({"site_va": va(pc), "target_va": va(dest),
                                 "kind": "BL" if w & 0x80000000 else "B",
                                 "context": window(pc)})
    for site, dest in EXPECTED_EDGES:
        if not any(e["site_va"] == va(site-BASE) and e["kind"] == "BL"
                   for e in inbound[dest-BASE]):
            raise ValueError(f"missing known direct edge {site:#x} -> {dest:#x}")
    # The pickup call is followed by an unconditional B, not a result test.
    # This verifies a local instruction fact, not transaction-wide causality.
    post_call = 0x0242EBE0 - BASE
    post_word = struct.unpack_from("<I", code, post_call-start)[0]
    if post_word & 0xfc000000 != 0x14000000 or direct(post_word, post_call) != 0x0242EC14 - BASE:
        raise ValueError("pickup post-call branch differs")
    for address, expected in ACTOR_INSTRUCTION_ANCHORS.items():
        off = address - BASE - start
        if code[off:off+4].hex() != expected:
            raise ValueError(f'actor instruction anchor mismatch: {address:#x}')
    actual_dispatch_sites = {int(e['site_va'], 16) for e in inbound[0x022C04E0-BASE]}
    if actual_dispatch_sites != set(FIELD_DISPATCH_SITES):
        raise ValueError('field dispatcher direct sites changed')
    caller_windows = [
        {"callsite_va": va(site-BASE), "instructions": window(site-BASE, 0x180, 0x100),
         "function_boundary_proven": False}
        for site in (0x023932A4, 0x022C065C) + FIELD_DISPATCH_SITES
    ]
    # Bounded linear regions deliberately not called a CFG or function body.
    # Record candidate callsites, stores and indirect calls; no claimed actor binding.
    focus = []
    for a in FOCUS:
        pc = a-BASE
        window_size = 0x1800 if a == 0x022C0670 else (0x1000 if a == 0x0242E2CC else 0x500)
        rows = window(pc, 0, window_size)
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
        focus.append({"entry_va": va(pc), "window_bytes": window_size, "instructions": rows,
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
        "schema": "acnh303-pickup-xrefs-v5", "build_id": BUILD,
        "source_commit": "6cd2e7bb29635493683c3f41d4051fad9d3eaa22",
        "elf_sha256": ELF_SHA, "nso_sha256": NSO_SHA, "matched_text_bytes": len(code),
        "targets": [{"va": va(a), "role_candidate": targets[a], "inbound": inbound[a]} for a in targets],
        "focus": focus, "decompiler_refs": source_refs, "runtime_verified": False,
        "cache_page": {"page_va": va(CACHE_PAGE_VA - BASE),
                       "candidate_globals": [va(x - BASE) for x in CACHE_GLOBALS],
                       "adrp_candidates": cache_page_refs,
                       "cache_invalidation_proven": False,
                       "limitations": "Page-level ADRP references only; no register dataflow or exact global attribution."},
        "known_direct_edges_verified": len(EXPECTED_EDGES),
        "pickup_post_call_branch_verified": True,
        "caller_windows": caller_windows,
        "field_dispatch_sites_verified": len(actual_dispatch_sites),
        "actor_instruction_anchors_verified": len(ACTOR_INSTRUCTION_ANCHORS),
        "field_record_producer_proven": False,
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
               "cache_page_adrp_candidates": len(cache_page_refs),
               "known_direct_edges_verified": len(EXPECTED_EDGES),
               "cache_invalidation_proven": False,
               "pickup_post_call_branch_verified": True,
               "caller_windows": len(caller_windows),
               "field_dispatch_sites_verified": len(actual_dispatch_sites),
               "actor_instruction_anchors_verified": len(ACTOR_INSTRUCTION_ANCHORS),
               "field_record_producer_proven": False,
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
