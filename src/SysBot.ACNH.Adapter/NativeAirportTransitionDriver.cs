using SysBot.Base;
using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

/// <summary>One airport transition on the existing native session. Decoder is
/// supplied by application and must be a pure JPEG loading-pixel classifier.
/// Caller must hold the session gate and device lease for the entire driver.</summary>
internal sealed class NativeAirportTransitionDriver
{
    private readonly Sbp2SwitchTransport transport;
    private readonly Func<CancellationToken,Task<string?>> identity;
    private readonly string expected;
    private readonly SceneStateReader scene;
    private readonly AirportAnchorVerifier anchors;
    private readonly Func<byte[],bool> classifyLoading;
    internal NativeAirportTransitionDriver(Sbp2SwitchTransport transport,IEnumerable<long> chain,
        string expected,Func<CancellationToken,Task<string?>> identity,
        IEnumerable<byte[]> inside,IEnumerable<byte[]> outside,Func<byte[],bool> classifyLoading)
    {
        this.transport=transport;this.expected=expected;this.identity=identity;
        this.classifyLoading=classifyLoading??throw new ArgumentNullException(nameof(classifyLoading));
        // Non-owning facade; AcnhNativeTransport alone closes shared transport.
        var client=new SwitchClient(transport,false);
        var path=SafePointerResolver.Snapshot(chain);
        scene=new(client,path);anchors=new(client,path,expected,identity,inside,outside);
    }
    private async Task Check(CancellationToken ct){
        if(await identity(ct).ConfigureAwait(false)!=expected)throw new IOException("Airport identity changed.");
    }
    private async Task<SceneReadResult> Scene(CancellationToken ct){
        await Check(ct).ConfigureAwait(false);var result=await scene.ReadAsync(ct).ConfigureAwait(false);await Check(ct).ConfigureAwait(false);return result;
    }
    private async Task<bool?> Loading(CancellationToken ct){
        await Check(ct).ConfigureAwait(false);bool result=classifyLoading(await transport.CaptureScreenAsync(ct).ConfigureAwait(false));await Check(ct).ConfigureAwait(false);return result;
    }
    internal async Task RequireOutsideAsync(CancellationToken ct){
        if((await Scene(ct).ConfigureAwait(false)).State!=AcnhSceneState.Overworld||await Loading(ct).ConfigureAwait(false)!=false||
            await anchors.VerifyAsync(AirportDirection.Exit,ct).ConfigureAwait(false)!=DestinationEvidence.Match)
            throw new IOException("Airport source anchor or scene not verified.");
    }
    internal async Task<AirportMonitorResult> EnterOnceAsync(Sbp2ControllerStep[] motion,CancellationToken ct){
        await RequireOutsideAsync(ct).ConfigureAwait(false);
        if(await transport.ControllerAsync(Sbp2ControllerOperation.Acquire,default,ct).ConfigureAwait(false)!=Sbp2ControllerResult.Applied||
            await transport.ControllerSequenceAsync(motion,ct).ConfigureAwait(false)!=Sbp2ControllerResult.Applied)
            throw new IOException("Airport motion not acknowledged.");
        // Start observation immediately after bounded motion; if transition was
        // missed or destination cannot be proven, fail closed, never move again.
        var monitor=new AirportTransitionMonitor(Scene,Loading,anchors.VerifyAsync);
        return await monitor.ObserveAsync(AirportDirection.Enter,ct).ConfigureAwait(false);
    }
}
