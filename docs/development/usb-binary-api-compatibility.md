# 2026-11-28 · USB binary API compatibility

- Baseline: 517f14b98515de79504cbcba5a1650cd71aa8050.
- Three protected SwitchUSB members changed CLR signatures when cancellation parameters were added. Optional parameters provide source compatibility, not compatibility for existing compiled subclasses.
- Restore exact legacy Read, ReadMulti and Write signatures as forwarding overloads with CancellationToken.None. Keep the cancellable signatures and their default parameter metadata. No changes to transport bounds, locks, frame validation, cancellation, disconnection or retry behavior.
- Tests: exact protected CLR signatures, legacy read/multi/write against a fake endpoint, malformed response quarantine, explicit cancellation before send.
- CI: Windows/Linux SDK and baseline matrix pending; downstream package and full API audit pending. No real device operation and no public package release.
