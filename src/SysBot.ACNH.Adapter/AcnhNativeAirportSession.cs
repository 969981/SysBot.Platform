using SysBot.Base;
using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

/// <summary>Exclusive native airport candidate on an already-bound device.
/// Caller provisions exact build, anchors, loading classifier and installed map size.
/// No implicit reconnect/bind/replay or delivery authorization.</summary>
public sealed class AcnhNativeAirportSession : IAsyncDisposable
{
    private readonly Sbp2SwitchTransport transport;
    private readonly DeviceLifecycleCoordinator.DeviceLifecycleLease device;
    private readonly OrderCheckpointStore store;
    private readonly Sbp2DeviceIdentity expected;
    private readonly Sbp2FreezeDeviceKey key;
    private readonly SemaphoreSlim gate=new(1,1);
    private bool closed;
    private readonly Guid visitorSessionId=Guid.NewGuid();
    private Sbp2FreezeIdentity? visitorIdentity;
    // Secrets remain ephemeral. Do not serialize or log these fields.
    private string? visitorExpectedCode,visitorHostName,visitorProfileHash;
    private long[]? visitorSceneChain,visitorRosterChain;
    private int visitorRosterStride;
    private VisitorArrivalCandidate? arrivalBaseline;
    private VisitorArrivalCandidate? arrivalAssociated;
    private string? arrivalProfileHash;
    private bool arrivalAssociationRejected;
    private uint visitorOnlineOffset,visitorCodeOffset;
    private DropSnapshotProfile? dropSnapshotProfile;
    private AcnhNativeAirportSession(Sbp2SwitchTransport transport,DeviceLifecycleCoordinator.DeviceLifecycleLease device,
        OrderCheckpointStore store,Sbp2DeviceIdentity expected,Sbp2FreezeDeviceKey key)
    {this.transport=transport;this.device=device;this.store=store;this.expected=expected;this.key=key;}
    public static Task<AcnhNativeAirportSession> OpenAsync(SwitchConnectionConfig config,BotbaseProfile profile,
        DeviceLifecycleCoordinator.DeviceLifecycleLease device,OrderCheckpointStore store,Sbp2DeviceIdentity expected,CancellationToken ct=default)
        =>OpenCore(new Sbp2SwitchTransport(config,profile,true,true),device,store,expected,ct);
    public static Task<AcnhNativeAirportSession> OpenUsbAsync(IUsbEndpointChannel endpoint,
        DeviceLifecycleCoordinator.DeviceLifecycleLease device,OrderCheckpointStore store,Sbp2DeviceIdentity expected,CancellationToken ct=default)
        =>OpenCore(new Sbp2SwitchTransport(endpoint,true,true),device,store,expected,ct);
    private static async Task<AcnhNativeAirportSession> OpenCore(Sbp2SwitchTransport t,DeviceLifecycleCoordinator.DeviceLifecycleLease device,
        OrderCheckpointStore store,Sbp2DeviceIdentity expected,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(device);ArgumentNullException.ThrowIfNull(store);ArgumentNullException.ThrowIfNull(expected);
        if(expected.TitleId!=0x01006F8002326000UL||expected.ProcessId==0||expected.MainBase==0||expected.HeapBase==0||
           expected.BuildId is not {Length:64}||expected.BuildId.Any(c=>!Uri.IsHexDigit(c))||expected.BuildId.All(c=>c=='0'))
            throw new ArgumentException("Exact ACNH game/build identity required.");
        device.RequireOrder(device.OrderId);
        var order=store.Load(device.OrderId)??throw new InvalidOperationException("Checkpoint missing.");
        if(order.Checkpoint==DeliveryCheckpoint.DeliveryCommitted)throw new InvalidOperationException("Completed order.");
        var key=Sbp2FreezeDeviceKey.Parse(order.DeviceIdentity);
        if(key.Pid!=expected.ProcessId||key.Title!=expected.TitleId)throw new InvalidOperationException("Native identity mismatch.");
        var session=new AcnhNativeAirportSession(t,device,store,expected,key);
        try{
            await t.ConnectAsync(ct).ConfigureAwait(false);
            const Sbp2Capability required=Sbp2Capability.DeviceIdentity|Sbp2Capability.ReadMemory|Sbp2Capability.ReadPointer|
                Sbp2Capability.WriteAck|Sbp2Capability.HidControl|Sbp2Capability.HidSequence|
                Sbp2Capability.FreezeOwnership|Sbp2Capability.FreezeMapV2|Sbp2Capability.Screenshot;
            if(t.Negotiated is not {} n||(n.Capabilities&required)!=required)throw new NotSupportedException("Native airport capabilities required.");
            await session.Check(ct).ConfigureAwait(false);return session;
        }catch{await session.DisposeAsync().ConfigureAwait(false);throw;}
    }
    private async Task<Sbp2FreezeIdentity> Check(CancellationToken ct)
    {
        device.RequireOrder(device.OrderId);ct.ThrowIfCancellationRequested();
        if(!transport.Connected||Sbp2MetadataCodec.DecodeIdentity(await transport.MetadataAsync(Sbp2Command.GetDeviceIdentity,ct).ConfigureAwait(false))!=expected)
            throw new IOException("ACNH process/build changed.");
        var id=await transport.FreezeIdentityAsync(key.Pid,key.Title,false,ct).ConfigureAwait(false);
        if(Sbp2FreezeDeviceKey.FromIdentity(id)!=key)throw new IOException("ACNH boot identity changed.");
        device.RequireOrder(device.OrderId);ct.ThrowIfCancellationRequested();return id;
    }
    private async Task<T> Run<T>(Func<CancellationToken,Task<T>> action,CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{
            ObjectDisposedException.ThrowIf(closed,this);
            try{await Check(ct).ConfigureAwait(false);return await action(ct).ConfigureAwait(false);}
            catch{closed=true;transport.Disconnect();throw;}
        }finally{gate.Release();}
    }
    public Task<AirportEntryExecution> EnterAirportAsync(OrderCheckpointRecord order,IEnumerable<long> coordinateJumps,
        IEnumerable<byte[]> insideAnchors,IEnumerable<byte[]> outsideAnchors,IReadOnlyList<Sbp2ControllerStep> motion,
        Func<byte[],bool> classifyLoading,uint installedMapBytes,CancellationToken ct=default)
    {
        if(installedMapBytes==0||installedMapBytes>Sbp2FreezeMapV2Codec.MaxBytes)throw new ArgumentOutOfRangeException(nameof(installedMapBytes));
        var steps=NativeHidSequence.Compile(motion.ToArray());
        var chain=SafePointerResolver.Snapshot(coordinateJumps);
        var inside=insideAnchors.Select(x=>x.ToArray()).ToArray();var outside=outsideAnchors.Select(x=>x.ToArray()).ToArray();
        return Run(async t=>{
            device.RequireOrder(order.OrderId);
            if(order.DeviceIdentity!=key.ToString())throw new IOException("Order device identity mismatch.");
            var freeze=new FreezePauseLease(store,new Sbp2VerifiedFreezeBackend(transport));
            async Task<string?> Identity(CancellationToken token)=>Sbp2FreezeDeviceKey.FromIdentity(await Check(token).ConfigureAwait(false)).ToString();
            async Task<ulong> Generation(CancellationToken token)=>(await Check(token).ConfigureAwait(false)).Generation;
            async Task Verify(ulong generation,CancellationToken token){
                using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);
                budget.CancelAfter(TimeSpan.FromSeconds(60));
                while(true){
                    var before=await Check(budget.Token).ConfigureAwait(false);
                    if(before.Generation!=generation)throw new IOException("Readback generation changed.");
                    var proof=await transport.FreezeReadbackAsync(key.Boot,key.Process,generation,installedMapBytes,budget.Token).ConfigureAwait(false);
                    if(await Check(budget.Token).ConfigureAwait(false)!=before)throw new IOException("Identity changed during readback.");
                    if(proof.Verified)return;
                    await Task.Delay(250,budget.Token).ConfigureAwait(false);
                }
            }
            var driver=new NativeAirportTransitionDriver(transport,chain,key.ToString(),Identity,inside,outside,classifyLoading);
            await Verify(await Generation(t).ConfigureAwait(false),t).ConfigureAwait(false);
            return await new AirportEntryCoordinator(store,freeze).EnterAsync(order,device,Generation,driver.RequireOutsideAsync,
                token=>driver.EnterOnceAsync(steps,token),Verify,t).ConfigureAwait(false);
        },ct);
    }
    public Task<FreezeReconciliation> ReconcileFreezeAsync(CancellationToken ct=default)
        =>Run(t=>new FreezeLeaseReconciler(store,new FreezePauseLease(store,new Sbp2VerifiedFreezeBackend(transport)))
            .ReconcileAsync(device.OrderId,key.ToString(),t),ct);
    public Task<OrderRecoveryAssessment> AssessDodoRestoreAsync(uint online,uint code,AirportMonitorResult? transition,string? expectedCode,CancellationToken ct=default)
        =>Run(async t=>{
            var before=await Check(t).ConfigureAwait(false);
            Task<byte[]> Heap(uint offset,uint n,CancellationToken token)=>transport.ReadAsync(Sbp2Command.ReadHeap,Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Heap,new(offset,n)),token);
            var verifier=new DodoSessionVerifier(async token=>{
                var current=await Check(token).ConfigureAwait(false);
                return current==before?key.ToString():null;
            },token=>Heap(online,1,token),token=>Heap(code,5,token));
            return await new OrderRecoveryCoordinator(store,verifier).AssessAsync(device.OrderId,key.ToString(),transition,expectedCode,t).ConfigureAwait(false);
        },ct);
    private sealed record OrvilleContext(OrvilleNormalDialogue Dialogue,Func<CancellationToken,Task<OrvilleObservation>> Observe,
        Func<OrvilleNormalInput,Guid,CancellationToken,Task> Execute,DodoSessionVerifier Verifier);
    private async Task<OrvilleContext> PrepareOrville(string journalDirectory,OrvilleNativeProfile profile,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if(!string.Equals(profile.BuildId,expected.BuildId,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Dialogue profile does not match exact game build.");
        var before=await Check(ct).ConfigureAwait(false);
        async Task<string?> Identity(CancellationToken token)=>(await Check(token).ConfigureAwait(false))==before?key.ToString():null;
        async Task RequireIdentity(CancellationToken token){
            if(await Identity(token).ConfigureAwait(false)!=key.ToString())throw new IOException("Dialogue identity or generation changed.");
        }
        var anchor=new AirportAnchorVerifier(new SwitchClient(transport,false),profile.CoordinateJumps,key.ToString(),Identity,
            profile.OrvilleAnchors,profile.OtherAnchors);
        async Task RequireAnchor(CancellationToken token){
            await RequireIdentity(token).ConfigureAwait(false);
            if(await anchor.VerifyAsync(AirportDirection.Enter,token).ConfigureAwait(false)!=DestinationEvidence.Match)
                throw new IOException("Orville anchor not verified.");
        }
        async Task<OrvilleObservation> Observe(CancellationToken token){
            await RequireAnchor(token).ConfigureAwait(false);
            var jpeg=await transport.CaptureScreenAsync(token).ConfigureAwait(false);
            if(profile.Loading.IsLoading(jpeg))throw new InvalidDataException("Loading screen cannot establish dialogue state.");
            var evidence=profile.Classify(jpeg)??throw new InvalidDataException("Unknown dialogue screenshot.");
            await RequireAnchor(token).ConfigureAwait(false);await RequireIdentity(token).ConfigureAwait(false);
            return new(key.ToString(),evidence.Boundary,Guid.NewGuid(),evidence.VerifiedOnlineRoute);
        }
        async Task Execute(OrvilleNormalInput input,Guid operationId,CancellationToken token){
            if(operationId==Guid.Empty)throw new InvalidOperationException("Durable dialogue intent required.");
            await RequireAnchor(token).ConfigureAwait(false);
            var button=input switch{OrvilleNormalInput.A=>Sbp2Buttons.A,OrvilleNormalInput.B=>Sbp2Buttons.B,
                OrvilleNormalInput.Up=>Sbp2Buttons.DUp,OrvilleNormalInput.Down=>Sbp2Buttons.DDown,
                _=>throw new ArgumentOutOfRangeException(nameof(input))};
            if(await transport.ControllerAsync(Sbp2ControllerOperation.Acquire,default,token).ConfigureAwait(false)!=Sbp2ControllerResult.Applied)
                throw new IOException("Dialogue controller lease not acknowledged.");
            await RequireIdentity(token).ConfigureAwait(false);
            // Exactly one bounded sequence. Firmware ends neutral and releases lease.
            // Unknown outcome disconnects via Run; never resend.
            if(await transport.ControllerSequenceAsync(new[]{new Sbp2ControllerStep(profile.HoldMs,new(button))},token).ConfigureAwait(false)!=Sbp2ControllerResult.Applied)
                throw new IOException("Dialogue input not acknowledged.");
            await RequireIdentity(token).ConfigureAwait(false);
        }
        Task<byte[]> Heap(uint offset,uint n,CancellationToken token)=>transport.ReadAsync(Sbp2Command.ReadHeap,Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Heap,new(offset,n)),token);
        return new(new OrvilleNormalDialogue(journalDirectory,store,device,profile.Plan,profile.Fingerprint),Observe,Execute,
            new DodoSessionVerifier(Identity,token=>Heap(profile.OnlineOffset,1,token),token=>Heap(profile.CodeOffset,5,token)));
    }
    /// <summary>Opt-in host candidate. Real native wire, caller-supplied semantic classifier;
    /// one bounded input only. No automatic retry, text acceleration or publication.</summary>
    public Task<OrvilleDialogueJournal> ExecuteOrvilleStepAsync(string journalDirectory,OrvilleNativeProfile profile,CancellationToken ct=default)
        =>Run(async t=>{var c=await PrepareOrville(journalDirectory,profile,t).ConfigureAwait(false);
            return await c.Dialogue.ExecuteNextAsync(c.Observe,c.Execute,t).ConfigureAwait(false);},ct);
    public Task<OrvilleDialogueJournal> ReconcileOrvilleStepAsync(string journalDirectory,OrvilleNativeProfile profile,CancellationToken ct=default)
        =>Run(async t=>{var c=await PrepareOrville(journalDirectory,profile,t).ConfigureAwait(false);
            return await c.Dialogue.ReconcilePendingAsync(c.Observe,t).ConfigureAwait(false);},ct);
    public Task<DodoSessionEvidence> VerifyOrvilleCompletionAsync(string journalDirectory,OrvilleNativeProfile profile,string expectedCode,CancellationToken ct=default)
        =>Run(async t=>{var c=await PrepareOrville(journalDirectory,profile,t).ConfigureAwait(false);
            return await c.Dialogue.VerifyCompletionAsync(c.Observe,c.Verifier,expectedCode,t).ConfigureAwait(false);},ct);
    public Task<DodoPublicationResult> PublishOrvilleCodeAsync(string journalDirectory,OrvilleNativeProfile profile,
        Guid recipientId,DodoPublicationAction publish,CancellationToken ct=default)
        =>Run(async t=>{var c=await PrepareOrville(journalDirectory,profile,t).ConfigureAwait(false);
            return await c.Dialogue.PublishDiscoveredCodeAsync(c.Observe,c.Verifier,recipientId,publish,t).ConfigureAwait(false);},ct);
    public Task<DodoPublicationResult> ReconcileOrvillePublicationAsync(string journalDirectory,OrvilleNativeProfile profile,
        Guid recipientId,DodoPublicationAction queryReceipt,CancellationToken ct=default)
        =>Run(async t=>{var c=await PrepareOrville(journalDirectory,profile,t).ConfigureAwait(false);
            return await c.Dialogue.ReconcilePublicationAsync(c.Observe,c.Verifier,recipientId,queryReceipt,t).ConfigureAwait(false);},ct);
    /// <summary>Read-only, build-provisioned visitor occupancy candidate. No names or
    /// identifiers returned; no order or game state mutation. Caller owns downstream
    /// visitor identity, actual delivery evidence and polling/deadline policy.</summary>
    public Task<VisitorRosterEvidence> ObserveVisitorRosterAsync(string buildId,IEnumerable<long> sceneJumps,
        IEnumerable<long> rosterJumps,int rosterStride,uint onlineOffset,uint codeOffset,string expectedCode,string hostName,
        CancellationToken ct=default)
    {
        if(!string.Equals(buildId,expected.BuildId,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Exact game build required.");
        if(onlineOffset==0||codeOffset==0||codeOffset>uint.MaxValue-4||
            ((ulong)onlineOffset>=codeOffset&&(ulong)onlineOffset<(ulong)codeOffset+5))
            throw new ArgumentException("Explicit valid Dodo offsets required.");
        var sceneChain=SafePointerResolver.Snapshot(sceneJumps);
        var rosterChain=SafePointerResolver.Snapshot(rosterJumps);
        int length=VisitorRosterVerifier.ReadLength(rosterStride);
        return Run(t=>ObserveVisitorCore(sceneChain,rosterChain,rosterStride,length,onlineOffset,codeOffset,expectedCode,hostName,false,t),ct);
    }
    private async Task<VisitorRosterEvidence> ObserveVisitorCore(long[] sceneChain,long[] rosterChain,int rosterStride,int length,
        uint onlineOffset,uint codeOffset,string expectedCode,string hostName,bool tracked,CancellationToken t)
    {
            var order=store.Load(device.OrderId)??throw new InvalidOperationException("Order missing.");
            if(order.DeviceIdentity!=key.ToString()||order.Checkpoint!=DeliveryCheckpoint.DeliveryInProgress||
                order.Freeze.State is not (FreezeLeaseState.None or FreezeLeaseState.Released))
                throw new InvalidOperationException("Explicit delivery stage and resolved freeze required.");
            var before=await Check(t).ConfigureAwait(false);
            if(tracked){
                if(visitorIdentity is null||before!=visitorIdentity)
                    throw new IOException("Tracked visitor device or generation changed.");
                var profileHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{sceneChain,rosterChain,rosterStride,onlineOffset,codeOffset})));
                if(visitorProfileHash is null){
                    visitorProfileHash=profileHash;visitorExpectedCode=expectedCode;visitorHostName=hostName;
                    visitorSceneChain=sceneChain.ToArray();visitorRosterChain=rosterChain.ToArray();visitorRosterStride=rosterStride;
                    visitorOnlineOffset=onlineOffset;visitorCodeOffset=codeOffset;
                }else if(visitorProfileHash!=profileHash||visitorExpectedCode!=expectedCode||visitorHostName!=hostName)
                    throw new InvalidOperationException("Tracked visitor profile changed; reconcile.");
                order=store.ReserveVisitorObservation(order,visitorSessionId);
            }
            async Task<string?> Identity(CancellationToken token)=>(await Check(token).ConfigureAwait(false))==before?key.ToString():null;
            var client=new SwitchClient(transport,false);
            var scene=new SceneStateReader(client,sceneChain);
            Task<byte[]> Heap(uint offset,uint n,CancellationToken token)=>transport.ReadAsync(Sbp2Command.ReadHeap,Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Heap,new(offset,n)),token);
            var verifier=new DodoSessionVerifier(Identity,token=>Heap(onlineOffset,1,token),token=>Heap(codeOffset,5,token));
            var reader=new VisitorRosterVerifier(rosterStride,async token=>(await scene.ReadAsync(token).ConfigureAwait(false)).State,
                token=>client.Pointer.ReadAsync(rosterChain,length,token),verifier);
            var result=await reader.ObserveAsync(key.ToString(),expectedCode,hostName,t).ConfigureAwait(false);
            if(store.Load(device.OrderId)!=order||await Identity(t).ConfigureAwait(false)!=key.ToString())
                throw new IOException("Order or device changed during visitor observation.");
            t.ThrowIfCancellationRequested();
            if(tracked)store.RecordVisitorObservation(order,visitorSessionId,order.Visitor!.PendingObservation!.Value,result);
            return result;
    }
    public Task<OrderCheckpointRecord> BeginTrackedDeliveryAsync(Guid recipientId,CancellationToken ct=default)
        =>Run(async t=>{
            t.ThrowIfCancellationRequested();
            var order=store.Load(device.OrderId)??throw new InvalidOperationException("Order missing.");
            if(order.DeviceIdentity!=key.ToString())throw new IOException("Order identity changed.");
            var identity=await Check(t).ConfigureAwait(false);
            var result=store.BeginTrackedDelivery(order,recipientId,visitorSessionId);
            visitorIdentity=identity;return result;
        },ct);
    public Task<OrderCheckpointRecord> BeginTrackedDropDeliveryAsync(Guid recipientId,DropBatchPlan plan,CancellationToken ct=default)
        =>Run(async t=>{
            t.ThrowIfCancellationRequested();
            var order=store.Load(device.OrderId)??throw new InvalidOperationException("Order missing.");
            if(order.DeviceIdentity!=key.ToString())throw new IOException("Order identity changed.");
            var identity=await Check(t).ConfigureAwait(false);
            var result=store.BeginTrackedDropDelivery(order,recipientId,visitorSessionId,plan);
            visitorIdentity=identity;return result;
        },ct);
    // Only local ledger changes: downstream owns all game-side effects and independently
    // verified receipts. No actual injection, input or automatic resend.
    private Task<OrderCheckpointRecord> ChangeTrackedDrop(Func<OrderCheckpointRecord,OrderCheckpointRecord> change,CancellationToken ct)
        =>Run(async t=>{
            t.ThrowIfCancellationRequested();
            var order=store.Load(device.OrderId)??throw new InvalidOperationException("Order missing.");
            if(order.DeviceIdentity!=key.ToString()||visitorIdentity is null||await Check(t).ConfigureAwait(false)!=visitorIdentity)
                throw new IOException("Tracked visitor device or generation changed.");
            t.ThrowIfCancellationRequested();return change(order);
        },ct);
    public Task<OrderCheckpointRecord> ReserveDropBatchAsync(CancellationToken ct=default)
        =>ChangeTrackedDrop(o=>store.ReserveDropBatch(o,visitorSessionId),ct);
    public Task<OrderCheckpointRecord> ConfirmDropBatchAsync(DropPlacementReceipt receipt,CancellationToken ct=default)
        =>ChangeTrackedDrop(o=>store.ConfirmDropBatch(o,visitorSessionId,receipt),ct);
    public Task<OrderCheckpointRecord> ConfirmDropCollectionAsync(DropCollectionReceipt receipt,CancellationToken ct=default)
        =>ChangeTrackedDrop(o=>store.ConfirmDropCollection(o,visitorSessionId,receipt),ct);
    /// <summary>One native observation, persisted before and after I/O. Reopened
    /// sessions cannot continue the old journal; explicitly quarantine on loss.</summary>
    public Task<VisitorRosterEvidence> ObserveTrackedVisitorAsync(string buildId,IEnumerable<long> sceneJumps,
        IEnumerable<long> rosterJumps,int rosterStride,uint onlineOffset,uint codeOffset,string expectedCode,string hostName,
        CancellationToken ct=default)
    {
        if(!string.Equals(buildId,expected.BuildId,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Exact game build required.");
        if(onlineOffset==0||codeOffset==0||codeOffset>uint.MaxValue-4||
            ((ulong)onlineOffset>=codeOffset&&(ulong)onlineOffset<(ulong)codeOffset+5))
            throw new ArgumentException("Explicit valid Dodo offsets required.");
        var sceneChain=SafePointerResolver.Snapshot(sceneJumps);
        var rosterChain=SafePointerResolver.Snapshot(rosterJumps);
        int length=VisitorRosterVerifier.ReadLength(rosterStride);
        return Run(t=>ObserveVisitorCore(sceneChain,rosterChain,rosterStride,length,onlineOffset,codeOffset,expectedCode,hostName,true,t),ct);
    }
    public Task<OrderCheckpointRecord> CommitTrackedDeliveryAsync(VisitorCompletionReceipt receipt,CancellationToken ct=default)
        =>Run(async t=>{
            t.ThrowIfCancellationRequested();
            var order=store.Load(device.OrderId)??throw new InvalidOperationException("Order missing.");
            if(order.DeviceIdentity!=key.ToString()||visitorIdentity is null||await Check(t).ConfigureAwait(false)!=visitorIdentity)
                throw new IOException("Tracked visitor device or generation changed.");
            return store.CommitTrackedDelivery(order,visitorSessionId,receipt);
        },ct);
    /// <summary>Read-only bounded snapshot within the same tracked visitor lifetime.
    /// Stable byte evidence only; no automatic receipt acceptance, no freeze isolation
    /// claim and no verification of actual visitor identity or collection.</summary>
    public Task<DropNativeSnapshot> CaptureDropSnapshotAsync(DropSnapshotProfile profile,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if(!string.Equals(profile.BuildId,expected.BuildId,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Exact game build required.");
        return Run(async t=>{
            var order=store.Load(device.OrderId)??throw new InvalidOperationException("Order missing.");
            var j=order.Visitor;
            if(order.DeviceIdentity!=key.ToString()||order.Checkpoint!=DeliveryCheckpoint.DeliveryInProgress||
                order.Freeze.State is not (FreezeLeaseState.None or FreezeLeaseState.Released)||
                j is null||j.SessionId!=visitorSessionId||j.Phase!=VisitorLifecyclePhase.GuestPresent||
                j.PendingObservation.HasValue||j.DropBatch is not {} batch||batch.Phase==DropBatchPhase.CollectionConfirmed||
                visitorIdentity is null||visitorSceneChain is null||visitorExpectedCode is null)
                throw new InvalidOperationException("Active tracked guest/drop observation required.");
            profile.Validate(visitorOnlineOffset,visitorCodeOffset);
            if(transport.Negotiated is not {} n||(uint)profile.FieldBytes>n.MaxPayload||DropSnapshotVerifier.InventoryBytes>n.MaxPayload)
                throw new NotSupportedException("Snapshot exceeds negotiated read limit.");
            if(dropSnapshotProfile is not null&&dropSnapshotProfile!=profile)
                throw new InvalidOperationException("Drop snapshot profile changed.");
            dropSnapshotProfile=profile;
            var before=await Check(t).ConfigureAwait(false);
            if(before!=visitorIdentity)throw new IOException("Visitor identity changed.");
            async Task<string?> Identity(CancellationToken token)=>(await Check(token).ConfigureAwait(false))==before?key.ToString():null;
            Task<byte[]> Heap(uint offset,uint length,CancellationToken token)=>transport.ReadAsync(Sbp2Command.ReadHeap,
                Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Heap,new(offset,length)),token);
            var verifier=new DodoSessionVerifier(Identity,token=>Heap(visitorOnlineOffset,1,token),token=>Heap(visitorCodeOffset,5,token));
            var scene=new SceneStateReader(new SwitchClient(transport,false),visitorSceneChain,maxAttempts:1);
            var reader=new DropNativeSnapshotReader(async token=>(await verifier.VerifyAsync(key.ToString(),visitorExpectedCode,token).ConfigureAwait(false)).Verified,
                async token=>(await scene.ReadAsync(token).ConfigureAwait(false)).State,
                token=>Heap(profile.FieldOffset,(uint)profile.FieldBytes,token),
                token=>Heap(profile.InventoryOffset,DropSnapshotVerifier.InventoryBytes,token));
            async Task<Sbp2FreezeEvidence> FreezeObservation(){
                var nonce=new FreezeNonce(0,1); // observe only, never acquire or release
                var ack=await transport.FreezeOwnershipAsync(new(Sbp2FreezeOperation.Observe,before.Boot,before.Process,0,nonce),t).ConfigureAwait(false);
                if(ack.Result!=Sbp2FreezeResult.Observed||ack.Generation!=before.Generation)
                    throw new IOException("Freeze observation identity or generation changed.");
                return ack.Evidence;
            }
            var freezeBefore=await FreezeObservation().ConfigureAwait(false);
            var sample=await reader.ReadAsync(profile.FieldBytes,t).ConfigureAwait(false);
            var freezeAfter=await FreezeObservation().ConfigureAwait(false);
            if(store.Load(device.OrderId)!=order||await Identity(t).ConfigureAwait(false)!=key.ToString())
                throw new IOException("Order or device changed during drop snapshot.");
            t.ThrowIfCancellationRequested();return new DropNativeSnapshot(j,order.Revision,profile,sample.Field,sample.Inventory,freezeBefore,freezeAfter);
        },ct);
    }
    /// <summary>Opt-in redacted arrival association. Caller provisions exact build
    /// and arrival field chains; no raw visitor names/IDs returned or persisted.
    /// Must capture host-only baseline before observed arrival. Association is not
    /// authentication of an order recipient or proof of item collection.</summary>
    public Task<VisitorArrivalAssociation> ObserveVisitorArrivalAsync(string buildId,IEnumerable<long> arrivalNameJumps,
        IEnumerable<long> networkIdJumps,CancellationToken ct=default)
    {
        if(!string.Equals(buildId,expected.BuildId,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Exact game build required.");
        var arrivalChain=SafePointerResolver.Snapshot(arrivalNameJumps);
        arrivalChain[^1]=checked(arrivalChain[^1]-32);
        var networkChain=SafePointerResolver.Snapshot(networkIdJumps);
        var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{arrivalChain,networkChain})));
        return Run(async t=>{
            var order=store.Load(device.OrderId)??throw new InvalidOperationException("Order missing.");
            var j=order.Visitor;
            if(order.DeviceIdentity!=key.ToString()||order.Checkpoint!=DeliveryCheckpoint.DeliveryInProgress||
                order.Freeze.State is not (FreezeLeaseState.None or FreezeLeaseState.Released)||
                j is null||j.SessionId!=visitorSessionId||j.PendingObservation.HasValue||
                j.Phase is not (VisitorLifecyclePhase.AwaitArrival or VisitorLifecyclePhase.GuestPresent)||
                j.DropBatch?.Phase==DropBatchPhase.DropPending||
                visitorIdentity is null||visitorSceneChain is null||visitorRosterChain is null||
                visitorExpectedCode is null||visitorHostName is null)
                throw new InvalidOperationException("Active tracked visitor baseline or guest required.");
            var before=await Check(t).ConfigureAwait(false);
            if(before!=visitorIdentity)throw new IOException("Visitor identity changed.");
            if(arrivalProfileHash is not null&&arrivalProfileHash!=hash)throw new InvalidOperationException("Arrival profile changed.");
            arrivalProfileHash=hash;
            async Task<string?> Identity(CancellationToken token)=>(await Check(token).ConfigureAwait(false))==before?key.ToString():null;
            Task<byte[]> Heap(uint offset,uint length,CancellationToken token)=>transport.ReadAsync(Sbp2Command.ReadHeap,
                Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Heap,new(offset,length)),token);
            var verifier=new DodoSessionVerifier(Identity,token=>Heap(visitorOnlineOffset,1,token),token=>Heap(visitorCodeOffset,5,token));
            var client=new SwitchClient(transport,false);
            var scene=new SceneStateReader(client,visitorSceneChain,maxAttempts:1);
            var sample=await VisitorArrivalReader.ReadAsync(visitorRosterStride,visitorHostName,
                async token=>(await verifier.VerifyAsync(key.ToString(),visitorExpectedCode,token).ConfigureAwait(false)).Verified,
                async token=>(await scene.ReadAsync(token).ConfigureAwait(false)).State,
                token=>client.Pointer.ReadAsync(visitorRosterChain,VisitorRosterVerifier.ReadLength(visitorRosterStride),token),
                token=>client.Pointer.ReadAsync(arrivalChain,52,token),
                token=>client.Pointer.ReadAsync(networkChain,8,token),t).ConfigureAwait(false);
            if(store.Load(device.OrderId)!=order||await Identity(t).ConfigureAwait(false)!=key.ToString())
                throw new IOException("Order or device changed during arrival association.");
            t.ThrowIfCancellationRequested();
            if(j.Phase==VisitorLifecyclePhase.AwaitArrival){
                if(sample.Guest is not null||arrivalBaseline is not null)
                    throw new InvalidOperationException("Exactly one host-only baseline before arrival.");
                arrivalBaseline=sample.Candidate;return VisitorArrivalAssociation.BaselineCaptured;
            }
            if(arrivalAssociationRejected)return VisitorArrivalAssociation.StaleOrMismatched;
            if(arrivalBaseline is null)return VisitorArrivalAssociation.Unknown;
            var outcome=VisitorArrivalReader.Associate(arrivalBaseline,sample.Candidate,sample.Guest,arrivalAssociated);
            if(outcome==VisitorArrivalAssociation.ConsistentArrival)arrivalAssociated=sample.Candidate;
            else arrivalAssociationRejected=true;
            return outcome;
        },ct);
    }
    public async ValueTask DisposeAsync(){
        await gate.WaitAsync().ConfigureAwait(false);
        try{if(!closed){closed=true;transport.Disconnect();}}finally{gate.Release();}
    }
}
