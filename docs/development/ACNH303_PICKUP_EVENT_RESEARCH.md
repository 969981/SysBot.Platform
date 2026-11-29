# ACNH 3.0.3 pickup, actor and field removal evidence (FREEZE-021F3B4C)
Source: [ACNH_Resources pinned 6cd2e7b](https://github.com/969981/ACNH_Resources/tree/6cd2e7bb29635493683c3f41d4051fad9d3eaa22). C decompiler output inspected in this session; original NSO/ELF rescan not yet run. Ghidra VA = Main RVA + 0x100000. Source has published original input SHA256 and Build ID (see 35-FieldSystem and 36-ItemLayer docs). No actual device test.
 
## Verified source reading, not full original CFG
- 0242E2CC, Player_GetDemo/Get_Pickup strings; scene predicates, candidate item conversion via 016E49E4, conditional call 026738B0. The C export at lines 426–447 calls 026738B0 without consuming its return directly; alternate 022BBC50 path, then 02546F34 and 02374E74. Do not infer successful inventory insertion from demo completion or label.
- 026738B0: checks caller slot <8; resolves via 02582D8C; global player record candidate at PTR_DAT_04BB4FB8 + index*0x13F0 with +0x13D4/+0x13D6 gates, +0x13D0 branch. Calls 02583354 then 02673A50. This is a player-object dispatch lead, not a proven network/recipient mapping.
- 02673A50: selects candidate inventory context +0x194B0 or fallback; passes backing address (+0x78 + +0x80) to 027FAA50; on success bit calls 02649BF0 then mode-specific 02673DE0/02674040 and 02674420. These are success consumer candidates; no proof of field removal or save.
- 027FAA50: actual insert/stack branches and multiple return paths; 0x28 slots, empty -2/0xFFFE. 025579BC consumes 0232697C inversely and checks capacity. These predicates are not pickup events.
- 02332B04: actor index comparison (+0x1EE8 vs manager+0x158), lookup from +0x230, virtual call +0x20, conditional 008FE020/008FE104 then actor flags. Does not yet identify the map record or remote player.
- Existing resource docs 35/36: 012E5870 general 8-byte grid update with notifications, 012E4B00 copies grid to work snapshot, FieldSystem root DAT_0519D040 distinct from save manager. Cannot claim grid writer is pickup-specific or that working buffer equals persistent field layer.
- 02582D8C / 02583354 C exports could not be retrieved at expected paths (404); original byte windows and direct inbound edges are next evidence, not guessed semantics.

## Reproducible static pass
New research/acnh303_pickup_xrefs.py uses existing pinned decoder, compares all executable text NSO/ELF, checks hashes and build ID, scans direct B/BL references for 24 targets and ten bounded linear windows. No full CFG, no inferred VTable identity, no raw game binary in this repository. Source checkout contains only decoder and original input; optional C refs are absent unless caller includes those files. Output is static evidence only; no production offset or pickup event reader. Existing ACNH resource repository remains unchanged.

## Required evidence to advance
1. Identify real field-removal consumer for successful inventory addition, including normal and failed/full inventory cases, extension tiles, stacking and rollback.
2. Prove actor slot mapping and current game-local NID binding, then independently bind to intended order recipient.
3. Obtain authorized controlled paired observations: visitor pickup, host pickup, host cleanup, active freeze overwrite, failed pickup/full inventory, disconnect/rollback, normal save/reload.
4. Distinguish observed map mutation, successful acquisition, synchronization, durable save and downstream receipt. Until then CollectionProven=false, no automated completion. 
