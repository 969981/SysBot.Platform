using SysBot.Base;
using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

/// <summary>Typed, exclusive ACNH candidate session. No raw text or implicit
/// reconnect. Each mutation consumes a fresh persisted maintenance checkpoint.
/// A failed operation permanently closes this instance; a new session may
/// observe but cannot repeat an in-flight mutation. No delivery authorization.</summary>
public sealed class AcnhNativeTransport : IAsyncDisposable
{
    private readonly Sbp2SwitchTransport transport;
    private readonly DeviceLifecycleCoordinator.DeviceLifecycleLease lease;
    private readonly OrderCheckpointStore store;
    private readonly Sbp2DeviceIdentity expected;
    private readonly Sbp2FreezeDeviceKey key;
    private readonly SemaphoreSlim gate=new(1,1);
    private bool closed;
    private AcnhNativeTransport(Sbp2SwitchTransport transport,DeviceLifecycleCoordinator.DeviceLifecycleLease lease,
        OrderCheckpointStore store,Sbp2DeviceIdentity expected,Sbp2FreezeDeviceKey key)
    {this.transport=transport;this.lease=lease;this.store=store;this.expected=expected;this.key=key;}
    public static Task<AcnhNativeTransport> OpenAsync(SwitchConnectionConfig config,BotbaseProfile profile,
        DeviceLifecycleCoordinator.DeviceLifecycleLease lease,OrderCheckpointStore store,Sbp2DeviceIdentity expected,CancellationToken ct=default)
        =>OpenCore(new Sbp2SwitchTransport(config,profile,true,true,true),lease,store,expected,ct);
    public static Task<AcnhNativeTransport> OpenUsbAsync(IUsbEndpointChannel endpoint,
        DeviceLifecycleCoordinator.DeviceLifecycleLease lease,OrderCheckpointStore store,Sbp2DeviceIdentity expected,CancellationToken ct=default)
        =>OpenCore(new Sbp2SwitchTransport(endpoint,true,true,true),lease,store,expected,ct);
    private static async Task<AcnhNativeTransport> OpenCore(Sbp2SwitchTransport t,DeviceLifecycleCoordinator.DeviceLifecycleLease lease,
        OrderCheckpointStore store,Sbp2DeviceIdentity expected,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lease);ArgumentNullException.ThrowIfNull(store);ArgumentNullException.ThrowIfNull(expected);
        if(expected.TitleId!=Sbp2AcnhReadSession.AcnhTitle||expected.ProcessId==0||expected.MainBase==0||expected.HeapBase==0||
           expected.BuildId is not {Length:64}||expected.BuildId.Any(c=>!Uri.IsHexDigit(c))||expected.BuildId.All(c=>c=='0'))
            throw new ArgumentException("Exact independently verified ACNH identity required.");
        lease.RequireOrder(lease.OrderId);
        var order=store.Load(lease.OrderId)??throw new InvalidOperationException("Checkpoint missing.");
        if(order.Checkpoint==DeliveryCheckpoint.DeliveryCommitted)throw new InvalidOperationException("Completed order.");
        var key=Sbp2FreezeDeviceKey.Parse(order.DeviceIdentity);
        if(key.Pid!=expected.ProcessId||key.Title!=expected.TitleId)throw new InvalidOperationException("Native identity mismatch.");
        var session=new AcnhNativeTransport(t,lease,store,expected,key);
        try{
            await t.ConnectAsync(ct).ConfigureAwait(false);
            const Sbp2Capability required=Sbp2Capability.DeviceIdentity|Sbp2Capability.ReadMemory|Sbp2Capability.ReadPointer|
                Sbp2Capability.WriteAck|Sbp2Capability.WriteReadback|Sbp2Capability.HidControl|Sbp2Capability.HidSequence|
                Sbp2Capability.FreezeMapV2|Sbp2Capability.Screenshot;
            if(t.Negotiated is not {} n||(n.Capabilities&required)!=required)throw new NotSupportedException("Complete native candidate capability set required.");
            await session.Check(ct).ConfigureAwait(false);return session;
        }catch{await session.DisposeAsync().ConfigureAwait(false);throw;}
    }
    private async Task<Sbp2FreezeIdentity> Check(CancellationToken ct)
    {
        lease.RequireOrder(lease.OrderId);ct.ThrowIfCancellationRequested();
        if(!transport.Connected||Sbp2MetadataCodec.DecodeIdentity(await transport.MetadataAsync(Sbp2Command.GetDeviceIdentity,ct).ConfigureAwait(false))!=expected)
            throw new IOException("ACNH process/build changed.");
        var identity=await transport.FreezeIdentityAsync(key.Pid,key.Title,false,ct).ConfigureAwait(false);
        if(Sbp2FreezeDeviceKey.FromIdentity(identity)!=key)throw new IOException("ACNH boot identity changed.");
        lease.RequireOrder(lease.OrderId);ct.ThrowIfCancellationRequested();return identity;
    }
    private async Task<T> Run<T>(Func<Sbp2FreezeIdentity,CancellationToken,Task<T>> action,CancellationToken ct,bool sameGeneration=true)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{
            ObjectDisposedException.ThrowIf(closed,this);
            try{
                var before=await Check(ct).ConfigureAwait(false);
                var result=await action(before,ct).ConfigureAwait(false);
                var after=await Check(ct).ConfigureAwait(false);
                if(sameGeneration&&before!=after)throw new IOException("Freeze generation changed.");
                return result;
            }catch{closed=true;transport.Disconnect();throw;}
        }finally{gate.Release();}
    }
    public Task<byte[]> ReadHeapAsync(uint offset,int length,CancellationToken ct=default)
        =>Run((_,t)=>transport.ReadAsync(Sbp2Command.ReadHeap,Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Heap,new(offset,checked((uint)length))),t),ct);
    public Task<byte[]> ReadAbsoluteAsync(ulong address,int length,CancellationToken ct=default)
        =>Run((_,t)=>transport.ReadAsync(Sbp2Command.ReadAbsolute,Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Absolute,new(address,checked((uint)length))),t),ct);
    public Task<byte[]> ReadPointerAsync(IEnumerable<long> jumps,int length,CancellationToken ct=default)
    {
        var payload=Sbp2PayloadCodec.EncodePointer(new(checked((uint)length),jumps.ToArray()));
        return Run((_,t)=>transport.ReadAsync(Sbp2Command.ReadPointer,payload,t),ct);
    }
    public Task<byte[]> CaptureAsync(CancellationToken ct=default)=>Run((_,t)=>transport.CaptureScreenAsync(t),ct);
    public Task<DodoSessionEvidence> VerifyDodoAsync(uint online,uint code,string expectedCode,CancellationToken ct=default)
    {
        if(!DodoSessionVerifier.IsValidCode(expectedCode))throw new ArgumentException("Exact known Dodo code required.");
        return Run(async(_,t)=>{
            Task<byte[]> Heap(uint o,uint n,CancellationToken token)=>transport.ReadAsync(Sbp2Command.ReadHeap,Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Heap,new(o,n)),token);
            var verifier=new DodoSessionVerifier(async token=>Sbp2FreezeDeviceKey.FromIdentity(await Check(token).ConfigureAwait(false)).ToString(),
                token=>Heap(online,1,token),token=>Heap(code,5,token));
            return await verifier.VerifyAsync(key.ToString(),expectedCode,t).ConfigureAwait(false);
        },ct);
    }
    private void Fresh(OrderCheckpointRecord order)
    {
        lease.RequireOrder(order.OrderId);
        if(order.DeviceIdentity!=key.ToString()||order.Checkpoint!=DeliveryCheckpoint.BeforeMutation||
            order.Freeze.State!=FreezeLeaseState.None||store.Load(order.OrderId)!=order)
            throw new InvalidOperationException("Fresh clean maintenance intent required; do not replay.");
    }
    private Task<OrderCheckpointRecord> Mutate(OrderCheckpointRecord order,string label,Func<CancellationToken,Task> action,CancellationToken ct)
        =>Run(async(before,t)=>{
            Fresh(order);
            var pending=store.Advance(order.OrderId,order.DeviceIdentity,order.Revision,DeliveryCheckpoint.MutationInFlight,label);
            t.ThrowIfCancellationRequested();await action(t).ConfigureAwait(false);
            if(await Check(t).ConfigureAwait(false)!=before)throw new IOException("Generation changed during mutation.");
            return store.Advance(pending.OrderId,pending.DeviceIdentity,pending.Revision,DeliveryCheckpoint.MutationConfirmed,label+" acknowledged");
        },ct);
    public Task<OrderCheckpointRecord> WriteVerifiedAsync(OrderCheckpointRecord order,IReadOnlyList<Sbp2WriteItem> items,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(items);
        var snapshot=items.Select(x=>new Sbp2WriteItem(x.Address,x.Data.ToArray())).ToArray();
        _=Sbp2WriteCodec.Encode(expected,snapshot,true);
        return Mutate(order,"Native verified write",async t=>{
            var ack=await transport.WriteAcknowledgedAsync(expected,snapshot,true,t).ConfigureAwait(false);
            if(!ack.AllSucceeded||ack.Items.Any(x=>x!=Sbp2WriteItemStatus.Verified))throw new IOException("Native write not fully verified; reconcile.");
        },ct);
    }
    public Task<OrderCheckpointRecord> ControllerSequenceAsync(OrderCheckpointRecord order,IReadOnlyList<Sbp2ControllerStep> steps,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(steps);var snapshot=steps.ToArray();_=Sbp2HidCodec.EncodeSequence(snapshot);
        return Mutate(order,"Native bounded controller sequence",async t=>{
            if(await transport.ControllerAsync(Sbp2ControllerOperation.Acquire,default,t).ConfigureAwait(false)!=Sbp2ControllerResult.Applied)
                throw new IOException("Controller ownership unavailable.");
            if(await transport.ControllerSequenceAsync(snapshot,t).ConfigureAwait(false)!=Sbp2ControllerResult.Applied)
                throw new IOException("Controller sequence not confirmed.");
            // Firmware sequence ends neutral and releases ownership. No replay,
            // no additional HID after an uncertain response.
        },ct);
    }
    public Task<OrderCheckpointRecord> ClickAsync(OrderCheckpointRecord order,Sbp2Buttons button,int holdMs=50,CancellationToken ct=default)
        =>ControllerSequenceAsync(order,NativeHidSequence.Compile(new Sbp2ControllerStep(holdMs,new(button))),ct);
    public Task<OrderCheckpointRecord> StickAsync(OrderCheckpointRecord order,int x,int y,int holdMs,CancellationToken ct=default)
        =>ControllerSequenceAsync(order,NativeHidSequence.Compile(new Sbp2ControllerStep(holdMs,new(Sbp2Buttons.None,x,y))),ct);
    public Task<AirportEntryExecution> EnterAirportAsync(OrderCheckpointRecord order,IEnumerable<long> coordinateJumps,
        IEnumerable<byte[]> insideAnchors,IEnumerable<byte[]> outsideAnchors,IReadOnlyList<Sbp2ControllerStep> motion,
        Func<byte[],bool> classifyLoading,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(motion);var steps=NativeHidSequence.Compile(motion.ToArray());
        var chain=SafePointerResolver.Snapshot(coordinateJumps);
        var inside=insideAnchors.Select(x=>x.ToArray()).ToArray();var outside=outsideAnchors.Select(x=>x.ToArray()).ToArray();
        return Run(async(before,t)=>{
            Fresh(order);
            var backend=new Sbp2VerifiedFreezeBackend(transport);var freeze=new FreezePauseLease(store,backend);
            async Task<string?> Identity(CancellationToken token){
                var current=await Check(token).ConfigureAwait(false);return Sbp2FreezeDeviceKey.FromIdentity(current).ToString();
            }
            var driver=new NativeAirportTransitionDriver(transport,chain,key.ToString(),Identity,inside,outside,classifyLoading);
            await driver.RequireOutsideAsync(t).ConfigureAwait(false);
            if(await Check(t).ConfigureAwait(false)!=before)throw new IOException("Airport initial generation changed.");
            var owned=await freeze.AcquireAsync(order,t).ConfigureAwait(false);
            if(owned.Freeze.State!=FreezeLeaseState.OwnedPaused)return new AirportEntryExecution(owned,null,false);
            var paused=await Check(t).ConfigureAwait(false);
            if(await freeze.ObserveAsync(owned,t).ConfigureAwait(false)!=VerifiedFreezeState.PausedByThisToken)
                throw new IOException("Airport pause ownership changed.");
            var pending=store.Advance(owned.OrderId,owned.DeviceIdentity,owned.Revision,DeliveryCheckpoint.MutationInFlight,"Native airport movement intent");
            var result=await driver.EnterOnceAsync(steps,t).ConfigureAwait(false);
            if(await Check(t).ConfigureAwait(false)!=paused||store.Load(order.OrderId)!=pending)
                throw new IOException("Airport generation/checkpoint changed.");
            if(result.Outcome!=AirportMonitorOutcome.Completed)return new AirportEntryExecution(pending,result,false);
            if(await freeze.ObserveAsync(pending,t).ConfigureAwait(false)!=VerifiedFreezeState.PausedByThisToken)
                throw new IOException("Cannot release unverified airport pause.");
            var released=await freeze.ReleaseAsync(pending,t).ConfigureAwait(false);
            // Ready only means airport transition + owned release, NOT delivery.
            return new AirportEntryExecution(released,result,released.Freeze.State==FreezeLeaseState.Released);
        },ct,false);
    }
    public Task<OrderRecoveryAssessment> AssessDodoRestoreAsync(uint online,uint code,AirportMonitorResult? transition,string? expectedCode,CancellationToken ct=default)
        =>Run(async(_,t)=>{
            Task<byte[]> Heap(uint o,uint n,CancellationToken token)=>transport.ReadAsync(Sbp2Command.ReadHeap,Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Heap,new(o,n)),token);
            var verifier=new DodoSessionVerifier(async token=>Sbp2FreezeDeviceKey.FromIdentity(await Check(token).ConfigureAwait(false)).ToString(),
                token=>Heap(online,1,token),token=>Heap(code,5,token));
            return await new OrderRecoveryCoordinator(store,verifier).AssessAsync(lease.OrderId,key.ToString(),transition,expectedCode,t).ConfigureAwait(false);
        },ct);
    public Task<OrderCheckpointRecord> ExecutePlanAsync(OrderCheckpointRecord order,NativeOrderExecutionPlan plan,
        NativeOrderExecutionJournal journal,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(plan);ArgumentNullException.ThrowIfNull(journal);
        string digest=plan.Digest(expected); // validates every step before any device mutation
        return Run(async(before,t)=>{
            Fresh(order);
            var pending=store.Advance(order.OrderId,order.DeviceIdentity,order.Revision,DeliveryCheckpoint.MutationInFlight,"Native multi-step plan intent");
            journal.Begin(pending,digest,plan.Count);
            for(int i=0;i<plan.Count;i++){
                t.ThrowIfCancellationRequested();lease.RequireOrder(pending.OrderId);
                if(store.Load(pending.OrderId)!=pending||await Check(t).ConfigureAwait(false)!=before)
                    throw new IOException("Plan checkpoint or identity changed.");
                var step=plan.Steps[i];journal.Intent(pending.OrderId,digest,i);
                if(step.Kind==NativeOrderStepKind.WriteVerified){
                    var ack=await transport.WriteAcknowledgedAsync(expected,step.Writes,true,t).ConfigureAwait(false);
                    if(!ack.AllSucceeded||ack.Items.Any(x=>x!=Sbp2WriteItemStatus.Verified))throw new IOException("Plan write not verified.");
                }else if(step.Kind==NativeOrderStepKind.ControllerSequence){
                    if(await transport.ControllerAsync(Sbp2ControllerOperation.Acquire,default,t).ConfigureAwait(false)!=Sbp2ControllerResult.Applied||
                        await transport.ControllerSequenceAsync(step.Controller,t).ConfigureAwait(false)!=Sbp2ControllerResult.Applied)
                        throw new IOException("Plan controller action not confirmed.");
                }else{
                    var bytes=await transport.ReadAsync(Sbp2Command.ReadHeap,Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Heap,new(step.Offset,(uint)step.Expected.Length)),t).ConfigureAwait(false);
                    if(!bytes.AsSpan().SequenceEqual(step.Expected))throw new IOException("Plan read-only assertion failed.");
                }
                if(await Check(t).ConfigureAwait(false)!=before)throw new IOException("Plan identity changed after step.");
                t.ThrowIfCancellationRequested();journal.Confirm(pending.OrderId,digest,i);
            }
            if(store.Load(pending.OrderId)!=pending)throw new InvalidOperationException("Plan checkpoint changed.");
            journal.Complete(pending.OrderId,digest,plan.Count);
            return store.Advance(pending.OrderId,pending.DeviceIdentity,pending.Revision,DeliveryCheckpoint.MutationConfirmed,"All native plan steps acknowledged");
        },ct);
    }
    public Task<OrderCheckpointRecord> InstallMapAsync(OrderCheckpointRecord order,FreezeMapV2CommitJournal journal,ulong offset,ReadOnlyMemory<byte> bytes,CancellationToken ct=default)
        =>Run(async(before,t)=>{
            Fresh(order);if(before.Generation==ulong.MaxValue)throw new InvalidOperationException("Generation exhausted.");
            var result=await new NativeFreezeMapV2Installer(transport,store,journal).InstallAsync(lease,order,offset,bytes,t).ConfigureAwait(false);
            await new FreezeWorkerVerifier(transport).WaitForVerifiedGenerationAsync(lease,key,before.Generation+1,(uint)bytes.Length,TimeSpan.FromSeconds(60),t).ConfigureAwait(false);
            return result;
        },ct,false);
    public async ValueTask DisposeAsync(){
        await gate.WaitAsync().ConfigureAwait(false);
        try{if(!closed){closed=true;transport.Disconnect();}}finally{gate.Release();}
    }
}
