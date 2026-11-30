# FREEZE-021F3B4D1R / D2E — V15 acceptance and registration continuation

Date: 2026-11-29. Pinned original C source: ACNH_Resources 6cd2e7bb29635493683c3f41d4051fad9d3eaa22.
V15 commit: 49c9ab219e310706bd4735353281c3bfecc98e64. Actions head_sha query returned 17 success, 2 running, no failures (snapshot). Native evidence run 46227967768, job 141237178033 succeeded including selftest, ELF analysis, pinned C assertions and artifact upload. Artifact 15296374220, GitHub-reported digest sha256:c11d9b8aadd9d18b777eaecef578d66ea4b5a04a489bbabf34609b214a22e3f9, size 4423614. ZIP not independently downloaded/hashed in this continuation. Logs report 180 prefix candidates and 12 registration anchors.

## Child registration sources

| VA | Registry | Entries (adequate capacity) | Evidence |
| --- | --- | ---: | --- |
| 01E2F188 | fixed | 10 | caller passes *PTR_DAT_04bb3968 + 0xda0; child offsets 78,a0,c8,f0,118,140,168,190,1b8,1e0 (hex) in CFG execution order |
| 02068208 | variable | 75 | &DAT_053d08e8 + i*0x30, i=0..74, last 053d16c8 |
| 0218818C | variable | 11 | &DAT_053fbb98 + i*0x30, i=0..10, last 053fbd78 |
| 02A2D67C | variable | 10 | offsets 11f8f0,632c0,63308,2c48,11fa20,120f30,122950,1210c8,121168 then dereference at +6c8 |
| 006F91CC | fixed | 10 | &DAT_04c898f0,04c89908,04c89920,04c89938,04c89950,04c89968,04c89980,04c89998,04c899b0,04c899c8 |
| 009C2A9C | fixed | 8 | offsets d8,100,128,150,178,1a0,1c8,1f0 |

All rows are static source evidence, not ELF anchors newly executed or runtime IDs. Decompiled textual ordering is not necessarily CFG ordering.

Fixed prefix 147 -> 157, IDs 147..156 for 01E2F188; stop before dynamic count at DAT_052c21a0+0x18. Remaining arrays: DAT_052c21a0 stride 8, DAT_051b1b88 stride 0x28, DAT_051b0f08 stride 0x18, DAT_055d9470 stride 8, DAT_055cf3d0 stride 0x30. Each uses count +0x18 and array pointer +0x20. Fixed +0x70/+0x88/+0xa0 objects follow first array, four null slots precede fourth array, list DAT_05370ac0 calls virtual +0x18, then 006F91CC and 009C2A9C, four nulls and final object *PTR_DAT_04bb27a8+0x4b78. No absolute ID after first unresolved count.

Variable prefix 33 -> 120: 33..107 from 02068208, 108..119 following direct objects in order PTR_DAT_04bbc638, PTR_DAT_04bbbc60, &DAT_0514e3c8, &DAT_0514e400, PTR_DAT_04bb6280, PTR_DAT_04bb6288, PTR_DAT_04bb6290, PTR_DAT_04bc2f20, PTR_DAT_04bc2f28, PTR_DAT_04bc2f30, &DAT_055642e8, PTR_DAT_04bc2da8. Stop at conditional *PTR_DAT_04bb27f0 != 0 (+0x378 and +0x3a8). Later 0218818C and 02A2D67C relative groups are known, but absolute IDs are not established. Variable list *PTR_DAT_04bc1368 invokes virtual +0x10; subsequent optional registrations also exist.

Total contiguous candidate slots 277 (157+120); 97 incremental over V15. The six child groups contain 124 operations, not 124 newly proven absolute IDs. Capacity 300/320 is not active count.

## Peer lifecycle

- 01CA4B40 calls 01C93BA0(*(manager+0xf88)). When the update is true and DAT_05358908+0x2078 is set, it calls 01C950BC on the same object; when that result is true and a service readiness byte is nonzero, calls service manager+0xf80 virtual +0x38 with argument 1.
- 01C950BC tests all eight rows. Returns 0 when every candidate qword is zero or matches corresponding active qword AND companion byte (+8). Returns 1 on a nonzero candidate mismatch. It is a mismatch predicate, not full bank equality; it does not compare every field and ignores empty candidate rows.
- 01C939D8 resets pending/local-slot pair with 16-bit 0xff00, resets revisions to -1 and clears count. 01C9CC70 initialization stores same 0xff00 at +0x224, then places object at manager+0xf88.
- 01C93BA0 reads pending flag; if set, loops over 64 membership bits and checks nonlocal peer comparison field against +0x220. Mismatch returns false without clearing pending. Successful check clears pending, copies candidate revision and row fields to active bank. No claim that these writes are atomic.
- 00AD8904 and 01189040 both store 32-bit 2 at +0x220 and byte 1 at +0x224 through (*PTR_DAT_04bb2230)+0xa0. The former excludes uVar9==6 and both check nonnull. These are **unresolved object-alias candidates**, not confirmed setters of the 560-byte identity object. The proven identity object route is manager+0xf88. Must establish allocation, alias/forwarding, and types before treating either as a producer.

## Status and next checks

This document-only continuation is source-reviewed, not a new V16 executable or CI artifact. Preserve V15 validation flags: complete_registry_proven=false, runtime_ids_proven=false, peer_identity_lifecycle_runtime_verified=false, recipient_identity_proven=false, collection_proven=false, hardware_verified=false. Next: trace five array constructors and extension list nodes; resolve handler vtables and address relocations; validate manager+0xf88 vs global+0xa0 object identities and all pending flag writers. Keep production firmware and CrossBot unchanged.

## V16 implementation (2026-11-29)

- V15 19/19 and document-only commit a8c8eb4 18/18 passed in head-SHA Actions queries.
- Adds 19 pinned C anchors to 126 target functions, 112 bounded windows and 110 required C references. V16 emits 277 contiguous candidate rows and 39 relative rows in separate CSV files. Existing 12 registry machine anchors preserved. New child store sets are checked from pinned C source; irregular CFG order is documented, not new machine-code proof.
- Five fixed array owner descriptors: count +0x18 and array +0x20. Constructors 018DA87C, 013D6CD0, 02935420 allocate owners and zero both fields. Reset consumers 013D8A60, 013D6300, 02971A60, 029377C0 corroborate field accesses. 02971A60 reset stride differs in parts from registry append stride; do not conflate. Registration-time counts unknown.
- Variable extension list seed 01D75860 called by 01DBC4E8 inserts six objects using list offset +0x14: DAT_05370a08, DAT_05370a68, DAT_05370938, DAT_04ceac30, DAT_05370b20, DAT_051e7870. One insertion sequence, not complete list order or callback enumeration.
- Source checks for two pending flag alias candidates and eight-row mismatch predicate. Alias and runtime transaction unproven. V16 CI pending.

## V17: variable extension object vptr evidence (2026-11-29)

- V16 6cf3d72: 19/19 passed. Run 46228993788, job 141240341770: 277 contiguous candidates, 39 relative candidates, five dynamic owners, six seed objects, two unresolved alias candidates. Artifact 15297136795, GitHub-reported digest sha256:9b6108b382d3956ef39f16e714beb33f386b87bfb6437d2157d42dc862fee3b4; ZIP not independently hashed.
- Read all six pinned constructors plus three delegated initializers. Direct vptr assignments: DAT_05370a08 -> 04a5a110 (0x68), DAT_05370a68 -> 04a5a1d8 (0x48d0), DAT_05370938 -> 04a5a040 (0x60), DAT_04ceac30 -> 049205b8 (0x100), DAT_05370b20 -> 04a5a310 (0x40), DAT_051e7870 -> 049a6658 (0x40). Sizes refer to primary allocation, not secondary allocations. Variable registration consumer calls vptr+0x10. V17 extracts raw word, relocation, relative executable target when present and bounded callback window; unresolved relocations remain null. No claim of actual callback addresses before execution, complete function boundaries, runtime order or message counts.
- Adds nine source anchors, 135 targets, 121 windows, 119 required C files; preserves V16 counts and checks. New message_registry_extension_vtables.csv. Dynamic allocation writers and fixed extension list still unresolved; global searches returned consumers, constructors, and destructors but not registration-time count setters. Pending alias and runtime proofs remain false. V17 CI pending.

## V18: verified extension append bodies (2026-11-29)

V17 327333c: 19/19 passed. Run 46229436564, job 141241727664, artifact 15297383044. Downloaded ZIP (4,609,547 bytes) independently hashed to fd6425cbabbb62a872c9ce3ad115ede14221ef4c650219c54d39ca3536c4254b, matching GitHub; ZIP CRC check passed for all seven entries. All six RELR slots resolve to executable addresses. The six individual callback C files returned 404 at the pinned source commit, so the evidence is the artifact disassembly and exact binary bodies, not fabricated C files.

| Owner | Callback VA | Body bytes | Maximum append count | Expressions in local order |
|---|---|---:|---:|---|
| 05370A08 | 01D74274 | 44 | 1 | owner+0x18 |
| 05370A68 | 01D74470 | 4 | 0 | none (RET) |
| 05370938 | 01D730C4 | 44 | 1 | *(owner+0x20) |
| 04CEAC30 | 008A3684 | 128 | 3 | *(owner+0x38), *(owner+0x60), *(owner+0x70) |
| 05370B20 | 01D75E08 | 44 | 1 | *(owner+0x18) |
| 051E7870 | 014B2964 | 44 | 1 | *(owner+0x18) |

All appends check signed count against capacity before adding one pointer and incrementing the count. The three-append callback checks capacity before every append. Across these six seed members there are at most seven appends per single traversal, if each member is visited once. 01D75860 inserts at head and 01DE7320 traverses from tail using the back link; the six seed objects therefore retain insertion order relative to one another if no intervening removal/reordering occurs. Other members, live count, pointer pointees, and absolute wire IDs remain unknown. V18 pins all six RELR targets and 308 exact instruction bytes and adds a separate seven-row candidate CSV. Existing 277+39 candidates are not silently merged with the seven. No new source anchors claimed. V18 CI pending.

## V19: registered handler descriptors and fixed extension consumers (2026-11-29)

V18 29f3623: 19/19 passed; run 46230205851 job 141244097111 confirms 308 bytes, seven append candidates, six relocated callbacks, one no-op. Artifact 15297093517 (GitHub digest sha256:3f68b2759c2ad9c8d29a49ebf32f2493df3f313ffab6cfc9cb82aa7db9f36e90; not independently downloaded this round).

All seven appended subobjects now have constructor-backed primary vptr and internal callback candidates. For DAT_05370a08 embedded +0x18: vptr 04a5a170, internal 01d740a8. DAT_05370938 pointer +0x20: PTR_DAT_04bb5830 +0x10, internal 01d72780; pointer variable must be resolved via relocation, not treated as vptr. DAT_04ceac30 +0x38/+0x60/+0x70: shared vptr 04920618, internal 008a2dd0/008a2fc8/008a31d0. DAT_05370b20 +0x18: 04a5a370/01d75db4. DAT_051e7870 +0x18: 049a66b8/014b280c. The internal pointer is not necessarily the receive entry. 01db1970 and 01dafe10 dispatch variable objects through primary vptr+8. V19 resolves this slot separately and records unresolved cases without claiming the indirect chain is proven. 008a2fc8 checks a 12-byte payload and conditionally calls the known enqueue function; this is not proof of pickup semantics.

Fixed list DAT_05370ac0 consumers: 01dd6ab0 invokes vptr+0x18 for fixed registry; 01daf8e0 invokes +0x20 for another registry; 01dbcaf0 invokes +0x40 during teardown. 01d75684 and 01d7574c clear DAT_05370ab8 and DAT_05370ac0 when destroying the matching owner. Constructor and member list remain unresolved; V19 lists exact relative relocation references to both globals to guide further research. Adds five source anchors, 140 targets, 126 windows, 124 required C files, and ninth CSV message_registry_handler_descriptors.csv. CI pending. Production and main untouched.

## V20: receive wrapper and shared extension storage evidence (2026-11-29)

V19 c9736e2 19/19 passed. Run 46231091893 job 141246824367 artifact 15297679074. Independently downloaded ZIP SHA256 3da8c44d0129e8dd4715fb683379cf49ff75ddbab927b7c7e0604b6b39202041 matches provider, nine ZIP entries CRC passed. Seven receive slots resolve to three unique targets: 008a4abc (five descriptors), 01d75e94, 014b2a04. Individual C exports for these three and six internal LAB addresses returned 404. Artifact disassembly establishes 48, 68, 124 byte complete receiver wrappers respectively. All dispatch through the object at primary +0x10, using its vptr slot zero. First wrapper has no local length check; second requires 4 bytes and copies word to stack; third requires 0x2b0 bytes and prepares/copies a stack payload. No claim of end-to-end network length guarantees or pickup identity. V20 pins all 240 unique machine-code bytes, seven primary targets and extracts seven secondary slots and bounded windows. Internal callback link remains unproven until the secondary wrapper is examined.

Important correction to prior list terminology: RELR 04bc1368 -> 05370ac0 and 04bc1360 -> 05370ab8. The source variable traversal dereferences PTR_DAT_04bc1368, so this refers to the same global pointer storage used by fixed-list consumers, not evidence of two independent lists. The six source-confirmed seed insertions can therefore guide both consumer analyses. V20 pins both relocations, extracts 18 slots (six seed vptrs x offsets 0x18/0x20/0x40). Constructor, additional members, live list and callback behavior remain unresolved. Two additional CSVs, no change to 140 targets/126 windows/124 source anchors. V20 CI pending; no production changes.

## V21: member-pointer adapters and known seed Fixed exclusions (2026-11-29)

V20 7ae8e8e: 19/19 succeeded; run 46232347245, job 141250722827, artifact 15298546539. Independently hashed ZIP: 33c13c4f307760dcf78ae34f7d559ed904094943391318721e5d4ee879ca8959 matches GitHub, all eleven entries passed CRC. Seven secondary slots resolve to 01d742bc, 01d731a8, 008a4f28 (three), 01d75ee0, 014b2a88. Five unique adapters have identical 64-byte bodies. They read context +8 and member pointer +0x10, adjust this by signed +0x18 >> 1, and resolve via vtable when adjustment bit0 is set; then call the selected target. Constructor sources initialize the context, internal callback and zero adjustment, supporting direct dispatch on the initial path, not proving no subsequent mutation. V21 pins 320 unique address bytes, seven adapter rows, keeps runtime and complete receive-to-pickup flags false.

All 18 shared slots resolve. All six Fixed +0x18 targets = 008a4ab4 RET, so these six seed objects add zero Fixed entries. +0x20: four 008a4ab8 RET, two nontrivial 01d74a28 and 01d730f0. +0x40: five 014b29fc RET, one 008a3710 nontrivial (increments +0x1a and queries another object; do not assume it is purely teardown). 15/18 slots are RET. Third registry 01d730f0 has a complete 44-byte capacity-guarded append of *(owner+0x38). The 256-byte V20 window of 01d74a28 contains stores for owner+0x8c8, +0x11d0, +0x1ad8, +0x23e0, +0x2ce8; additional branches extend beyond that window, no total count claimed. V21 requests 512-byte windows for both nontrivial large and lifecycle targets. Unknown members and live registry counts remain unresolved. Adds one CSV (12 total), no changes to production or main; CI pending.

## V22: third registry capacity, full large-owner registration and channel-two link (2026-11-29)

V21 d59ec40 19/19 passed; run 46275616565 job 141386089913 artifact 15316155318. ZIP independently hashed ef33db0a19810d6fa9471946012d7a0505feff2f2e51a6df4c55c8ad0d85f33d, all 12 entries passed CRC. 01d74a28 full body from 01d74a28 to 01d74c20 inclusive: 508 bytes, eight capacity-limited object appends (owner+0x8c8+i*0x908 for i=0..7) and four null appends. 01d7ffb0 initializes count zero, capacity 48, pointer array 05372698. 01d4bab8 registers 8 static objects then 4 nulls then 8 more objects (0536d3b0+i*0x68); 020d85d4 registers 8 owner-relative objects (base+0x13230+i*0x13298) then 4 nulls. These first two functions account for 32 prefix slots. Six known extension members contribute at most 13 more slots, including four nulls (12 from 01d74a28, one from 01d730f0). Under a fresh initialization, sufficient capacity and no additional list members, 45 slots and 33 non-null pointers are expected; actual runtime membership and IDs not proven. Keep prefix and extension evidence separate.

01d74708 sets each of the eight descriptor vptrs to 04a5a268, backing buffer pointer at descriptor +0x20 points to preceding 0x8a8 bytes; +0x28 holds 0x8a8. 01daf8e0 assigns index at object +0x3c and invokes shared +0x20 with PTR_DAT_04bc1408; 01db1bd0 reads same pointer symbol, handles 12-byte initial record, calls vptr+0x30 and sets +0x41; 01d7f8f4 accumulates data into buffer, calls vptr+0x38 on reaching announced length and clears +0x41. This proves source-level link to third registry, not pickup semantics or actual runtime delivery. V22 extracts exact relocation candidates for registry pointer and shared begin/complete slots, pins 508 bytes, adds three C anchors and two CSVs. CI pending. Production and main untouched.

## V23: transfer wrapper delegation, context initialization and identifier queue (2026-11-29)

V22 b2a18f6 19/19 succeeded; run 46279220126 job 141397351891 artifact 15317287289. Independently downloaded ZIP SHA256 bf03de7de6388477038b7d1e25fee874262155110e01e88e868e40664fd4a89c matches GitHub, all 14 entries passed CRC. RELR 04bc1408 -> 05372688; primary descriptor vptr+30/+38 -> 01d7fa80/01d7fa98. Complete wrappers 24/32 bytes: load descriptor+48, return if null, otherwise branch to context vptr+0/+8; completion loads descriptor+2c into w2. Constructor 01d74708 stores eight context pointers at descriptor+48; context base owner+18+i*908, vptr 04a5a238. V23 pins 56 bytes and extracts two business slots. No claim of complete business semantics or immutable runtime pointers.

Additional third-registry seed descriptor (owner DAT_05370938 +38): 01d7251c allocates 0x68 descriptor and 0x77d0 backing storage, stores buffer +20, capacity +28, primary vptr from PTR_DAT_04bc13f8+10, internal callback candidate 01d72a34 at descriptor+58. Resolve the primary pointer and begin/complete slots separately; do not conflate this type with eight repeated descriptors.

Owner DAT_05370a68 also holds five 16-bit identifier slots at +4858..4860, queue pointer +4868, capacity +4870, head +4874, count +4878. 01d74e20 classifies identifier high five bits via original lookup and maps enum 10/8/9/3/default to slots 0/1/2/3/4; removes prior queued entry for same slot and adds new value if capacity allows. 007f11c4 calls enqueue and then 01d74e20 when active selector +48a8 is not -1. 007ec1a0 checks selected 0x908 context and five pending identifiers before further processing. This is source-confirmed owner-level behavior, not proof that receive completion reaches this queue or that identifiers mean pickup/item IDs. V23 adds three anchors (146 targets/132 windows/130 required C files), one CSV (15 files), and keeps production/main unchanged. CI pending.

## V24: embedded transfer business consumers and independent completion (2026-11-30)

V23 782ef24: 19/19 passed, run 46287328746 job 141422822027 artifact 15320935957. Independently downloaded ZIP SHA256 e50428f6ade76eb1bca3357f1d19a77476072cd298507a8e88597ffb36611387 matches GitHub; 15 entries passed CRC. 04a5a238/04a5a240 -> 01d75188/01d75194. Begin copies low 16 bits of context+8e8 to +900. Completion compares snapshot to sentinel, calls 007ef180, branches to 007f1730 (true) or 007f1330 (false), then resets snapshot. Three direct branch targets and complete 12/128 byte bodies pinned. Consumers have original source evidence of 0x8a8 and 0x2a8 data structures, respectively; the former copies 0x800 bytes at +0xa5. Actual data semantics and pickup relationship unproven. Independent descriptor vptr 04a5a608, begin 01d7fc94 RET, completion 01d7fa4c (52 bytes) dispatches embedded adapter at +48 and passes length +2c. Extract adapter slot at 04a5a0c8, but do not assume direct link to 01d72a34 until body confirmed. Total 196 verified bytes, 149 targets/135 focus/133 source anchors, 16 output files. New CSV message_registry_transfer_data_consumers.csv. No production changes; V24 CI pending.
