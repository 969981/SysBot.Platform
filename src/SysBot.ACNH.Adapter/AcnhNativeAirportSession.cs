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
    public async ValueTask DisposeAsync(){
        await gate.WaitAsync().ConfigureAwait(false);
        try{if(!closed){closed=true;transport.Disconnect();}}finally{gate.Release();}
    }
}
