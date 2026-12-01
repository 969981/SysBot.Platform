using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SysBot.ACNH.Adapter;

public enum OrvilleNormalInput { A, B, Up, Down }
public sealed record OrvilleNormalStep(string Before, OrvilleNormalInput Input, string After);
public sealed record OrvilleObservation(string DeviceIdentity, string Boundary, Guid CaptureId, bool VerifiedOnlineRoute);
public enum OrvilleStepOutcome { Observed, Reconciled }
public sealed record OrvilleStepReceipt([property:JsonRequired] int Index,[property:JsonRequired] Guid OperationId,
    [property:JsonRequired] Guid BeforeCapture,[property:JsonRequired] Guid? AfterCapture,[property:JsonRequired] OrvilleStepOutcome? Outcome);
public sealed record OrvilleDialogueJournal([property:JsonRequired] int Schema,[property:JsonRequired] string OrderId,
    [property:JsonRequired] string DeviceIdentity,[property:JsonRequired] long OrderRevision,[property:JsonRequired] string PlanHash,
    [property:JsonRequired] OrvilleStepReceipt[] Steps);

/// <summary>Opt-in, host-only Normal dialogue orchestration candidate. A downstream caller
/// must provide an independently verified build-specific plan, fresh observation classifier
/// and a bounded single-input executor under the same cooperative device lease.
/// No real menu IDs, text-speed writes, HID transport or Dodo publication are supplied here.
/// Receipt proves only caller-observed dialogue progress; not network session or delivery.
/// Local private filesystem only; no distributed fencing, directory fsync or tamper resistance.</summary>
public sealed class OrvilleNormalDialogue
{
    private readonly string root;
    private readonly OrderCheckpointStore orders;
    private readonly DeviceLifecycleCoordinator.DeviceLifecycleLease device;
    private readonly OrvilleNormalStep[] plan;
    private readonly string hash;
    private static readonly JsonSerializerOptions Json=new(){
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Converters={new JsonStringEnumConverter(allowIntegerValues:false)}
    };
    private static bool ValidBoundary(string? s)=>s is {Length:>3 and <=96}&&s.StartsWith("ui.",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-');
    public OrvilleNormalDialogue(string directory,OrderCheckpointStore orders,DeviceLifecycleCoordinator.DeviceLifecycleLease device,
        IEnumerable<OrvilleNormalStep> verifiedPlan)
        :this(directory,orders,device,verifiedPlan,null){}
    internal OrvilleNormalDialogue(string directory,OrderCheckpointStore orders,DeviceLifecycleCoordinator.DeviceLifecycleLease device,
        IEnumerable<OrvilleNormalStep> verifiedPlan,string? nativeProfileHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        this.orders=orders??throw new ArgumentNullException(nameof(orders));
        this.device=device??throw new ArgumentNullException(nameof(device));
        ArgumentNullException.ThrowIfNull(verifiedPlan);
        plan=verifiedPlan.Take(65).ToArray();
        if(plan.Length is <1 or >64||plan.Any(s=>s is null||!ValidBoundary(s.Before)||!ValidBoundary(s.After)||!Enum.IsDefined(s.Input))
            ||plan[0].Before!="ui.orville"||plan[^1].After!="ui.gate-active")
            throw new ArgumentException("Explicit bounded Normal dialogue plan required.",nameof(verifiedPlan));
        var boundaries=new HashSet<string>(StringComparer.Ordinal){plan[0].Before};
        for(int i=0;i<plan.Length;i++){
            if((i>0&&plan[i-1].After!=plan[i].Before)||!boundaries.Add(plan[i].After))
                throw new ArgumentException("Plan must be contiguous and acyclic.",nameof(verifiedPlan));
        }
        var planText=string.Join("\n",plan.Select(s=>$"{s.Before}|{s.Input}|{s.After}"));
        if(nativeProfileHash is not null){
            if(nativeProfileHash.Length!=64||!nativeProfileHash.All(Uri.IsHexDigit))throw new ArgumentException("Invalid native profile hash.");
            planText+="\nnative:"+nativeProfileHash;
        }
        hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(planText)));
        root=Path.GetFullPath(directory);Directory.CreateDirectory(root);
    }
    private string Key=>Path.Combine(root,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(device.OrderId))));
    private OrderCheckpointRecord RequireOrder(OrderCheckpointRecord? expected=null)
    {
        device.RequireOrder(device.OrderId);
        var order=orders.Load(device.OrderId)??throw new InvalidOperationException("Order checkpoint missing.");
        if(order.Checkpoint!=DeliveryCheckpoint.MutationConfirmed||order.Freeze.State is not (FreezeLeaseState.None or FreezeLeaseState.Released))
            throw new InvalidOperationException("Independently reconcile previous airport mutation and freeze before Normal dialogue.");
        if(expected is not null&&order!=expected)throw new InvalidOperationException("Order revision changed during dialogue.");
        return order;
    }
    private void Validate(OrvilleDialogueJournal j,OrderCheckpointRecord order)
    {
        if(j.Schema!=1||j.OrderId!=order.OrderId||j.DeviceIdentity!=order.DeviceIdentity||j.OrderRevision!=order.Revision||
            j.PlanHash!=hash||j.Steps is null||j.Steps.Length>plan.Length)
            throw new InvalidDataException("Dialogue journal identity, revision, schema or plan mismatch.");
        var ids=new HashSet<Guid>();var captures=new HashSet<Guid>();
        for(int i=0;i<j.Steps.Length;i++){
            var s=j.Steps[i];
            if(s is null||s.Index!=i||s.OperationId==Guid.Empty||!ids.Add(s.OperationId)||s.BeforeCapture==Guid.Empty||!captures.Add(s.BeforeCapture)
                ||(s.AfterCapture.HasValue!=s.Outcome.HasValue)||(!s.Outcome.HasValue&&i!=j.Steps.Length-1)
                ||(s.Outcome.HasValue&&(!Enum.IsDefined(s.Outcome.Value)||s.AfterCapture!.Value==Guid.Empty||!captures.Add(s.AfterCapture.Value))))
                throw new InvalidDataException("Invalid dialogue step receipt.");
        }
    }
    private OrvilleDialogueJournal Read(OrderCheckpointRecord order,bool guarded)
    {
        try{
            using var f=new FileStream(Key+".json",FileMode.Open,FileAccess.Read,FileShare.Read);
            if(f.Length is <1 or >65536)throw new InvalidDataException("Invalid dialogue journal size.");
            var j=JsonSerializer.Deserialize<OrvilleDialogueJournal>(f,Json)??throw new InvalidDataException("Empty dialogue journal.");
            Validate(j,order);
            if(!guarded||j.Steps.Length==0)throw new InvalidDataException("Journal lacks matching active guard or pending/observed steps.");
            return j;
        }catch(FileNotFoundException){
            if(guarded)throw new InvalidDataException("Active dialogue guard without journal; operator reconciliation required.");
            return new(1,order.OrderId,order.DeviceIdentity,order.Revision,hash,[]);
        }
    }
    private void Save(OrvilleDialogueJournal j,OrderCheckpointRecord order,bool overwrite)
    {
        Validate(j,order);
        string path=Key+".json",temp=Key+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                JsonSerializer.Serialize(f,j,Json);f.Flush(flushToDisk:true);
            }
            File.Move(temp,path,overwrite);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    private static bool Pending(OrvilleDialogueJournal j)=>j.Steps.Length>0&&j.Steps[^1].Outcome is null;
    private static bool Fresh(OrvilleDialogueJournal j,Guid id)=>id!=Guid.Empty&&j.Steps.All(s=>s.BeforeCapture!=id&&s.AfterCapture!=id);
    private async Task<Guid> Observe(OrvilleDialogueJournal j,OrderCheckpointRecord order,string boundary,
        Func<CancellationToken,Task<OrvilleObservation>> observe,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();RequireOrder(order);
        var o=await observe(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();RequireOrder(order);
        if(o is null||!o.VerifiedOnlineRoute||o.DeviceIdentity!=order.DeviceIdentity||o.Boundary!=boundary||!Fresh(j,o.CaptureId))
            throw new InvalidOperationException("Fresh verified dialogue boundary not established.");
        return o.CaptureId;
    }
    /// <summary>One input only. Persists intent before invoking executor; any exception or
    /// unverified post-state leaves pending receipt. Never automatically replays it.</summary>
    public async Task<OrvilleDialogueJournal> ExecuteNextAsync(Func<CancellationToken,Task<OrvilleObservation>> observe,
        Func<OrvilleNormalInput,Guid,CancellationToken,Task> execute,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(observe);ArgumentNullException.ThrowIfNull(execute);
        token.ThrowIfCancellationRequested();
        using var lease=new FileStream(Key+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var order=RequireOrder();bool guarded=orders.HasActiveDialogue(order,hash,Key+".json");var j=Read(order,guarded);
        if(Pending(j)||j.Steps.Length==plan.Length)throw new InvalidOperationException("Pending or completed dialogue; no new input.");
        int index=j.Steps.Length;var step=plan[index];
        var capture=await Observe(j,order,step.Before,observe,token).ConfigureAwait(false);
        var receipt=new OrvilleStepReceipt(index,Guid.NewGuid(),capture,null,null);
        j=j with{Steps=[..j.Steps,receipt]};
        RequireOrder(order);token.ThrowIfCancellationRequested();
        // If the process stops between creating guard and saving first intent,
        // a missing journal is deliberately blocked rather than reconstructed.
        if(!guarded)orders.BeginDialogue(order,hash,Key+".json");
        Save(j,order,index>0);
        RequireOrder(order);token.ThrowIfCancellationRequested();
        await execute(step.Input,receipt.OperationId,token).ConfigureAwait(false);
        return await Confirm(j,order,observe,OrvilleStepOutcome.Observed,token).ConfigureAwait(false);
    }
    /// <summary>Read-only recovery, no executor accepted. A pre-state or ambiguous observation
    /// cannot clear intent; it is not proof that a prior action did not execute.</summary>
    public async Task<OrvilleDialogueJournal> ReconcilePendingAsync(Func<CancellationToken,Task<OrvilleObservation>> observe,
        CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(observe);token.ThrowIfCancellationRequested();
        using var lease=new FileStream(Key+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var order=RequireOrder();var j=Read(order,orders.HasActiveDialogue(order,hash,Key+".json"));
        if(!Pending(j))throw new InvalidOperationException("No pending dialogue intent.");
        return await Confirm(j,order,observe,OrvilleStepOutcome.Reconciled,token).ConfigureAwait(false);
    }
    /// <summary>Read-only completion candidate: all steps observed, fresh gate boundary,
    /// then independently verify online flag and caller-provisioned code. Does not publish
    /// code or advance order. Callback provenance remains a downstream responsibility.</summary>
    public async Task<DodoSessionEvidence> VerifyCompletionAsync(Func<CancellationToken,Task<OrvilleObservation>> observe,
        DodoSessionVerifier verifier,string expectedCode,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(observe);ArgumentNullException.ThrowIfNull(verifier);
        if(!DodoSessionVerifier.IsValidCode(expectedCode))throw new ArgumentException("Expected five-character Dodo code required.");
        token.ThrowIfCancellationRequested();
        using var lease=new FileStream(Key+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var order=RequireOrder();var j=Read(order,orders.HasActiveDialogue(order,hash,Key+".json"));
        if(Pending(j)||j.Steps.Length!=plan.Length)throw new InvalidOperationException("Dialogue has unresolved or incomplete steps.");
        if(orders.GetPublication(order,hash,Key+".json") is not null)
            throw new InvalidOperationException("Publication pending; query receipt only.");
        _=await Observe(j,order,"ui.gate-active",observe,token).ConfigureAwait(false);
        var evidence=await verifier.VerifyAsync(order.DeviceIdentity,expectedCode,token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();RequireOrder(order);
        if(evidence.Verified)orders.CompleteDialogue(order,hash,Key+".json",evidence);
        return evidence;
    }
    /// <summary>Discover a stable code and send through an explicitly supplied downstream
    /// publisher once. The publisher owns recipient authorization, idempotency and durable
    /// receipt storage. On any ambiguous outcome the local guard remains active.
    /// No raw code in the local intent or result; never retry a send automatically.</summary>
    public Task<DodoPublicationResult> PublishDiscoveredCodeAsync(Func<CancellationToken,Task<OrvilleObservation>> observe,
        DodoSessionVerifier verifier,Guid recipientId,DodoPublicationAction publish,CancellationToken token=default)
        =>PublicationAsync(observe,verifier,recipientId,publish,false,token);
    /// <summary>Read-only downstream receipt lookup. The callback must not send anything and
    /// must establish that the original operation delivered the currently observed code
    /// to the bound recipient. An unknown/negative receipt never authorizes a resend.</summary>
    public Task<DodoPublicationResult> ReconcilePublicationAsync(Func<CancellationToken,Task<OrvilleObservation>> observe,
        DodoSessionVerifier verifier,Guid recipientId,DodoPublicationAction queryReceipt,CancellationToken token=default)
        =>PublicationAsync(observe,verifier,recipientId,queryReceipt,true,token);
    private async Task<DodoPublicationResult> PublicationAsync(Func<CancellationToken,Task<OrvilleObservation>> observe,
        DodoSessionVerifier verifier,Guid recipientId,DodoPublicationAction action,bool reconcile,CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(observe);ArgumentNullException.ThrowIfNull(verifier);ArgumentNullException.ThrowIfNull(action);
        if(recipientId==Guid.Empty)throw new ArgumentException("Explicit recipient identifier required.");
        token.ThrowIfCancellationRequested();
        using var lease=new FileStream(Key+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var order=RequireOrder();var j=Read(order,orders.HasActiveDialogue(order,hash,Key+".json"));
        if(Pending(j)||j.Steps.Length!=plan.Length)throw new InvalidOperationException("Dialogue unresolved.");
        var intent=orders.GetPublication(order,hash,Key+".json");
        if(reconcile?(intent is null||intent.RecipientId!=recipientId):intent is not null)
            throw new InvalidOperationException("Publication intent missing, pending, or recipient mismatch.");
        _=await Observe(j,order,"ui.gate-active",observe,token).ConfigureAwait(false);
        var discovered=await verifier.DiscoverAsync(order.DeviceIdentity,token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();RequireOrder(order);
        if(!discovered.Available)return new(discovered.Evidence,intent?.OperationId,false);
        if(!reconcile)intent=orders.BeginPublication(order,hash,Key+".json",recipientId);
        RequireOrder(order);token.ThrowIfCancellationRequested();
        // Only this explicitly authorized downstream callback sees the secret.
        var receipt=await action(intent!,discovered.RequireCode(),token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();RequireOrder(order);
        if(receipt is null||receipt.Intent!=intent||!receipt.ConfirmedForCurrentCode)
            return new(discovered.Evidence,intent!.OperationId,false);
        // Fresh device observation after downstream receipt. Do not unlock if
        // the active code changed during notification/lookup.
        var current=await verifier.VerifyAsync(order.DeviceIdentity,discovered.RequireCode(),token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();RequireOrder(order);
        if(!current.Verified)return new(current,intent!.OperationId,false);
        orders.ConfirmPublication(order,hash,Key+".json",intent!,receipt);
        return new(current,intent!.OperationId,true);
    }
    private async Task<OrvilleDialogueJournal> Confirm(OrvilleDialogueJournal j,OrderCheckpointRecord order,
        Func<CancellationToken,Task<OrvilleObservation>> observe,OrvilleStepOutcome outcome,CancellationToken token)
    {
        var last=j.Steps[^1];
        Guid capture=await Observe(j,order,plan[last.Index].After,observe,token).ConfigureAwait(false);
        j.Steps[^1]=last with{AfterCapture=capture,Outcome=outcome};
        RequireOrder(order);token.ThrowIfCancellationRequested();Save(j,order,true);return j;
    }
}
