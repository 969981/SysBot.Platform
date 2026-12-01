# Orville native migration — FREEZE-021B–021E

Status: source audit and proposed acceptance contract, not an implemented dialogue driver. hardware_verified=false.

## Evidence

Original source pinned to [11b61e8868752ba8fbd990837f90dd72104d1045](https://github.com/969981/SysBot.ACNHOrders/tree/11b61e8868752ba8fbd990837f90dd72104d1045): [DodoPositionHelper](https://github.com/969981/SysBot.ACNHOrders/blob/11b61e8868752ba8fbd990837f90dd72104d1045/Bot/Helpers/DodoPositionHelper.cs), [CrossBot](https://github.com/969981/SysBot.ACNHOrders/blob/11b61e8868752ba8fbd990837f90dd72104d1045/Bot/CrossBot.cs). Source-derived timings below are wait parameters, not measured hardware timings or reliable screen observations.

| Strategy | Text speed / input | Online wait | Cleanup | Migration |
| --- | --- | --- | --- | --- |
| Normal | ClickConversation writes MaxTextSpeed before a click | 18000ms + extra | 4 B | First; separate text-speed mutation from HID and verify each dialog |
| Legacy | L held throughout dialogue then released | 20000ms + extra | 6 B | Blocked by neutral-at-end native sequence and 1000ms total limit; needs explicit controller lease design |
| Gigafast | TextSpeed frozen to 3; editable clickSeq; done prefix | 17000ms + extra | 9 B then unfreeze | Do not copy opaque macro; independent text-speed ownership and step observations required |

Mode selection: experimental wins over legacy. The optional end-of-conversation routine writes zero to TextSpeed and polls with B presses; it is not read-only. CloseGate also writes five zero bytes after dialogue; neither operation belongs in a read-only verification path. CrossBot can retry invalid codes, move anchors and notify an order; these are independent side effects. Do not migrate the original empty-string-permitting regex or publish raw codes into logs.

## Proposed downstream contract

Keep actual order workflow and game-specific dialog classifiers in the downstream ACNH application; existing Platform adapter is an opt-in candidate, not a production order engine.

1. Obtain cooperative exclusive device lifecycle; verify exact build and device identity, airport and Orville anchor; resolve pending freeze ownership and existing order intent.
2. Observe current dialogue boundary from verified game evidence. A timer, anchor alone, or loading pixel alone is insufficient to infer a menu choice. Unknown/local-play/wrong dialog stops without further inputs.
3. Persist stable order, operation, step, expected pre/post state and revision before each side-effecting request. Use per-step receipts separate from current coarse OrderCheckpointStore, whose MutationInFlight currently blocks Dodo probing.
4. Apply only an explicitly approved bounded action, then independently observe expected post-state. On ACK loss/cancellation/identity change, leave unresolved intent and reconcile; never repeat by default. A controller ACK is not a dialogue acknowledgement.
5. Once opening is independently observed, verify current identity, stable active online session, and matching valid five-byte Dodo code using DodoSessionVerifier. Publish only through a separate downstream durable/idempotent publication mechanism bound to order/session; do not log code or conflate publication with delivery.
6. Confirm delivery independently and advance monotonically; a committed order is never replayed. Text-speed writes, controller holds, map freeze, gate opening, publication and delivery require separate outcome evidence.

## Proposed observation boundaries (not recovered game UI identifiers)

Airport verified → AtOrville → Dialogue observed → travel/online choice verified → connecting → invite option verified → gate opening → gate active → code verified → publication receipt → delivery reconciliation. Unknown, stale observation, unexpected option, disconnect, cancellation, wrong anchor, or ambiguous input outcome must stop at that boundary. Actual menu signatures and language/layout variants require a captured corpus.

## Acceptance matrix

| ID | Scenario | Required outcome |
| --- | --- | --- |
| 021B-01 | Normal mode known menu | One action per verified step, no unobserved continuation |
| 021B-02 | Wrong anchor or local-play option | No HID/write |
| 021B-03 | Legacy L hold | Explicit unsupported until controller ownership is proven |
| 021B-04 | Gigafast / custom macro | Explicit unsupported until independent text-speed lifecycle is proven |
| 021C-01 | Intent persisted, crash before action | Unresolved until evidence; no automatic replay |
| 021C-02 | Action applied, ACK lost | One action; reconnect/observe only |
| 021C-03 | Reopen after committed delivery | No duplicate delivery |
| 021D-01 | Loading/unknown/corrupt screenshot | No inferred dialogue advance |
| 021D-02 | Cancel or identity mismatch mid-dialogue | Stop, controller outcome reported separately |
| 021E-01 | Inactive/changed/mismatched Dodo | No publication |
| 021E-02 | Valid stable code, same order/session | Separate durable publication intent/receipt |
| 021E-03 | Publication ACK loss | Reconcile downstream idempotency key; do not republish blindly |
| 022 | Actual game captures, real USB/TCP, controlled island | Physical verification remains mandatory |

No new HID or game memory mutation in this audit. No main merge, no release, no original source modifications.

## Implemented host candidate (not a live dialogue driver)

`OrvilleNormalDialogue` persists the fixed plan fingerprint and per-input receipts. Inputs are restricted to one A/B/Up/Down action; a downstream verified plan and live observation provider are mandatory. The symbolic first/last boundaries `ui.orville` / `ui.gate-active` and test `ui.fixture-menu` are not decoded game identifiers. No original wait/acceleration sequence or real HID binding is supplied.

Order must already be independently reconciled to MutationConfirmed, with clean freeze. The candidate pins the current order revision; separate journal cannot authorize a transition or delivery commit. Pending steps must be reconciled read-only using fresh matching post-state; even a repeated pre-state cannot authorize replay. Local file locking/flush/rename are cooperative, not distributed or power-loss exactly-once guarantees. Recovery after order revision change is deliberately blocked; operator/downstream reconciliation is required. A caller-provided capture ID, online-route flag and device identity are evidence assertions, not independently authenticated evidence. Actual game classifier and lifecycle ownership across the downstream CrossBot path remain mandatory. Do not deploy this host candidate in automatic orders.

Acceptance baseline: 2e28f65 16/16 queried workflows; 223 tests on both OS, native wire artifact [15268877977](https://github.com/969981/SysBot.Platform/actions/runs/46159185830/artifacts/15268877977). New journal tests pending exact-head CI.

## Order-scoped guard candidate
The previous separate journal could be bypassed through ordinary checkpoint advancement. The same OrderCheckpointStore lock now protects a persistent .dialogue guard; all normal checkpoint mutations consult it. The guard is created only after a valid pre-observation and before the first input receipt. It pins the exact journal location, plan, device and order revision. A crash between guard creation and journal persistence blocks automation; no old unguarded journal is automatically migrated. Full dialogue completion alone does not release it. VerifyCompletionAsync requires fresh gate observation and independently matched expected Dodo code with stable active session. Completion is persisted without raw code, then ordinary explicit checkpoint changes become possible; it neither advances nor publishes. Local cooperative filesystem only, no protection against manual deletion, alternate stores, uncooperative hosts, or false observations. Native actual screenshot/HID/anchor binding and durable publication remain separate tasks.

## Native Orville one-step wire candidate
Added explicit OrvilleNativeProfile (build, captured Orville/other anchors, pointer chain, geometry, classifier revision, Dodo offsets, bounded hold and profile fingerprint). AcnhNativeAirportSession executes/reconciles one journal step or verifies completion under existing exclusive session gate. Actual SBP2 pointer/anchor reads before and after fresh JPEG, strict loading JPEG decode, caller classifier assertion, identity/generation checks, one bounded button sequence, native Dodo reads. Fingerprint binds profile to journal/guard; no real semantic menu classifier, no text-speed writes, no actual game offsets defaults. Input timing 80ms synthetic default, not verified physical timing. Post-observation may fail if UI not ready; no retry, explicit read-only reconciliation only. No production binding. Added four C worker/SDK USB host fixture rows: success, wrong anchor (no input or guard), HID ACK loss (one motion, explicit reconnection and observation), Dodo mismatch (guard remains). Synthetic exact JPEG fixture identities, synthetic anchor and heap bytes, no physical controller or game UI. Wire report schema 5 and strict CI assertions. Pending exact-head CI; main, production firmware, original ACNHOrders, historical SDK unchanged.

## New Dodo discovery and durable publication candidate (FREEZE-021E2)
dd6c78a all 16 queried PR workflows passed; 237/237 tests on Windows/Linux; wire 46161330089 artifact 15270420561 schema 5: four Orville rows passed, motions 1/0/1/1, screenshots 3/0/3/3, anchors 14/2/14/14, no memory writes, controller neutral; ACK loss recovered by observation only. Source audit pinned ACNHOrders 11b61e8 CrossBot: NotifyDodo, OrderReady, DodoRestoreFilename and LastDodoFetchTime are separate downstream effects; no actual menu identifiers recovered. Added explicit DiscoverAsync returning stable code only internally after 3 flags, 2 reads and identity checks; known-code verification with null stays unverified. Added order-guard publication intent, bound recipient UUID/order/device/revision/plan and opaque operation ID; no plaintext or guessable code hash persisted. PublishDiscoveredCodeAsync writes intent before explicit downstream callback; receipt lookup only after ambiguous outcome, no resend, known-code completion cannot bypass pending publication. Fresh matching online evidence again after downstream receipt required to complete guard. Downstream callback must authenticate recipient, deliver idempotently, store authoritative receipt and compare original delivered code with current code; no actual notifier or transport implementation, no exactly-once claim. Raw code passed only to explicitly supplied callback, which must not log it. Prior completed known-code route retained for compatibility and is not publication evidence. Seven new NUnit cases; native API wiring added, actual publication wire fixture and semantic menu classifier still pending. Main/production firmware/original ACNHOrders/historical SDK unchanged; hardware_verified=false. Exact-head CI pending.

## Native Dodo publication wire fixtures
Expanded Orville wire report schema 6 from four to six rows. New mode 5 uses actual native ReadHeap discovery and post-publication revalidation (6 flag/4 code reads); mode 6 simulates downstream ACK loss after one callback, checks order guard, explicitly reopens native USB and queries original operation receipt, then verifies current code (9 flag/6 code reads total). Both must have one HID sequence, no memory writes, one synthetic publication callback, no replay; mode 6 exactly one receipt lookup. Downstream callback is an in-memory mock, not a real notifier or durable external receipt; game bytes and menu JPEGs synthetic. No actual publication or hardware execution. CI pending.

## CrossBot visitor evidence candidate
b646f18: at initial query 14/16 workflows successful, two running, zero failures; Windows/Linux 244/244 tests; native wire 46161810158 artifact 15269922741 schema 6 published. Mode 5/6 actual one HID, one synthetic publication each, 6/9 flag reads, 4/6 code reads, 0/1 receipt queries, no game writes. Added read-only VisitorRosterVerifier, native ObserveVisitorRosterAsync, advisory in-memory single-guest VisitorLifecycleMonitor and 12 NUnit cases; see CROSSBOT_VISITOR_MIGRATION.md for pinned source audit, risks and downstream contract. No native visitor wire fixture yet; no default game offsets or real UI/roster captures; no order mutation, delivery proof, notifier or CrossBot migration. Candidate assumes two stable contiguous 8-slot reads and unique exact host name, strict UTF16LE and stable scene plus Dodo verification on both sides. Unknown/missed transitions/extra guests fail closed. Main/production firmware/original ACNHOrders/historical SDK unchanged. Exact-head CI pending.
