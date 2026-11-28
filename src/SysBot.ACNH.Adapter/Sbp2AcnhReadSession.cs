using SysBot.Base;
using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

/// <summary>Read-only native ACNH session. Caller provisions exact game identity,
/// offsets and exclusive physical device lease, holds the lease until disposal.
/// No legacy fallback, auto bind, writes, HID or reconnect. Process metadata is
/// not a persistent boot nonce; this class cannot authorize order recovery.</summary>
public sealed class Sbp2AcnhReadSession : IAsyncDisposable
{
    public const ulong AcnhTitle=0x01006F8002326000;
    private readonly Sbp2SwitchTransport transport;
    private readonly SwitchClient client;
    private readonly DeviceLifecycleCoordinator.DeviceLifecycleLease device;
    private readonly Sbp2DeviceIdentity expected;
    private readonly SemaphoreSlim gate=new(1,1);
    private bool closed;
    private Sbp2AcnhReadSession(Sbp2SwitchTransport transport,DeviceLifecycleCoordinator.DeviceLifecycleLease device,Sbp2DeviceIdentity expected)
    {
        this.transport=transport;this.device=device;this.expected=expected;
        client=new SwitchClient(transport,false);
    }
    public static Task<Sbp2AcnhReadSession> OpenAsync(SwitchConnectionConfig config,BotbaseProfile profile,DeviceLifecycleCoordinator.DeviceLifecycleLease device,Sbp2DeviceIdentity expected,CancellationToken ct=default)
        =>OpenCore(new Sbp2SwitchTransport(config,profile,false),device,expected,ct);
    public static Task<Sbp2AcnhReadSession> OpenUsbAsync(IUsbEndpointChannel endpoint,DeviceLifecycleCoordinator.DeviceLifecycleLease device,Sbp2DeviceIdentity expected,CancellationToken ct=default)
        =>OpenCore(new Sbp2SwitchTransport(endpoint,false),device,expected,ct);
    private static async Task<Sbp2AcnhReadSession> OpenCore(Sbp2SwitchTransport transport,DeviceLifecycleCoordinator.DeviceLifecycleLease device,Sbp2DeviceIdentity expected,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(device);ArgumentNullException.ThrowIfNull(expected);
        if(expected.TitleId!=AcnhTitle||expected.ProcessId==0||expected.MainBase==0||expected.HeapBase==0||
            expected.BuildId is not {Length:64}||expected.BuildId.Any(c=>!Uri.IsHexDigit(c))||expected.BuildId.All(c=>c=='0'))
            throw new ArgumentException("Exact nonzero ACNH game identity required.");
        ct.ThrowIfCancellationRequested();device.RequireOrder(device.OrderId);
        var session=new Sbp2AcnhReadSession(transport,device,expected);
        try{
            await transport.ConnectAsync(ct).ConfigureAwait(false);
            await session.CheckIdentity(ct).ConfigureAwait(false);return session;
        }catch{await session.DisposeAsync().ConfigureAwait(false);throw;}
    }
    private async Task CheckIdentity(CancellationToken ct)
    {
        device.RequireOrder(device.OrderId);ct.ThrowIfCancellationRequested();
        if(!client.Connected||await client.Device.GetBinaryIdentityAsync(ct).ConfigureAwait(false)!=expected)
            throw new IOException("ACNH process/build identity changed.");
        device.RequireOrder(device.OrderId);ct.ThrowIfCancellationRequested();
    }
    private async Task<T> Read<T>(Func<CancellationToken,Task<T>> action,CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{
            ObjectDisposedException.ThrowIf(closed,this);
            try{
                await CheckIdentity(ct).ConfigureAwait(false);
                var value=await action(ct).ConfigureAwait(false);
                await CheckIdentity(ct).ConfigureAwait(false);return value;
            }catch{closed=true;client.Dispose();throw;}
        }finally{gate.Release();}
    }
    public Task<byte[]> ReadHeapAsync(uint offset,int length,CancellationToken ct=default)
        =>Read(t=>client.Memory.ReadHeapAsync(offset,length,t),ct);
    public Task<SceneReadResult> ReadSceneAsync(IEnumerable<long> coordinateJumps,CancellationToken ct=default)
    {
        var reader=new SceneStateReader(client,coordinateJumps);
        return Read(reader.ReadAsync,ct);
    }
    public Task<byte[]> CaptureAsync(CancellationToken ct=default)=>Read(client.Screen.CaptureAsync,ct);
    public Task<DodoSessionEvidence> VerifyDodoAsync(uint onlineOffset,uint codeOffset,string expectedCode,CancellationToken ct=default)
    {
        if(!DodoSessionVerifier.IsValidCode(expectedCode))throw new ArgumentException("Known valid code required.");
        var verifier=new DodoSessionVerifier(async t=>{await CheckIdentity(t).ConfigureAwait(false);return "current-session";},
            t=>client.Memory.ReadHeapAsync(onlineOffset,1,t),t=>client.Memory.ReadHeapAsync(codeOffset,5,t));
        return Read(t=>verifier.VerifyAsync("current-session",expectedCode,t),ct);
    }
    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try{if(!closed){closed=true;client.Dispose();}}
        finally{gate.Release();}
    }
}
