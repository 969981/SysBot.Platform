using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

/// <summary>Read-only gate for actual first worker write/readback of one installed
/// generation. Does not resume freeze, reconnect, advance order or prove delivery.
/// Caller holds the same exclusive physical device lease until all I/O drains.</summary>
public sealed class FreezeWorkerVerifier(Sbp2SwitchTransport transport)
{
    public async Task<Sbp2FreezeWorkerMetrics> WaitForVerifiedGenerationAsync(
        DeviceLifecycleCoordinator.DeviceLifecycleLease lease,Sbp2FreezeDeviceKey key,ulong generation,
        uint totalBytes,TimeSpan timeout,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if(generation==0||totalBytes==0||totalBytes>Sbp2FreezeMapV2Codec.MaxBytes||
            timeout<=TimeSpan.Zero||timeout>TimeSpan.FromMinutes(2))throw new ArgumentException("Invalid verification target/budget.");
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(timeout);var ct=budget.Token;
        try{
            while(true){
                ct.ThrowIfCancellationRequested();lease.RequireOrder(lease.OrderId);
                var before=await transport.FreezeIdentityAsync(key.Pid,key.Title,false,ct).ConfigureAwait(false);
                if(Sbp2FreezeDeviceKey.FromIdentity(before)!=key||before.Generation!=generation)
                    throw new IOException("Installed generation or device identity changed.");
                var m=await transport.GetFreezeMetricsAsync(ct).ConfigureAwait(false);
                var after=await transport.FreezeIdentityAsync(key.Pid,key.Title,false,ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();lease.RequireOrder(lease.OrderId);
                if(after!=before||m.CurrentGeneration!=generation||m.ActiveBytes!=totalBytes||
                    m.ActiveCount!=(totalBytes+4095)/4096||m.StagingBytes!=0||m.StagingCount!=0||m.Mode!=1)
                    throw new IOException("Freeze worker state not verified; stop before delivery.");
                if(m.CurrentGenerationVerified)return m;
                await Task.Delay(250,ct).ConfigureAwait(false);
            }
        }catch(OperationCanceledException ex) when(!token.IsCancellationRequested&&budget.IsCancellationRequested){
            throw new TimeoutException("Freeze generation has no verified worker cycle.",ex);
        }
    }
}
