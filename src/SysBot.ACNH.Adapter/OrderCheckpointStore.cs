using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SysBot.ACNH.Adapter;

public enum FreezeLeaseState { None, AcquirePending, OwnedPaused, ReleasePending, Uncertain, Released }
public sealed record FreezeLeaseRecord([property:JsonRequired] FreezeLeaseState State,[property:JsonRequired] string? Token);
public sealed record OrderCheckpointRecord([property:JsonRequired] int Schema,[property:JsonRequired] string OrderId,[property:JsonRequired] string DeviceIdentity,[property:JsonRequired] long Revision,
    [property:JsonRequired] DeliveryCheckpoint Checkpoint,[property:JsonRequired] int RecoveryAttempts,[property:JsonRequired] FreezeLeaseRecord Freeze,[property:JsonRequired] string Evidence,[property:JsonRequired] DateTimeOffset UpdatedUtc);

/// <summary>Local filesystem checkpoint ledger. Exclusive per-order lock and revision CAS.
/// Flushes temporary file before same-directory rename. No network filesystem, directory fsync,
/// tamper resistance or distributed exactly-once guarantee. Keep directory private and backed up.
/// Caller must persist MutationInFlight BEFORE any mutation and stop on any store exception.</summary>
public sealed class OrderCheckpointStore
{
    private readonly string root;
    // Separate, immutable-identity dialogue fence; all ordinary checkpoint mutations
    // consult it under the same order lock. Kept after completion to prevent replay.
    private sealed record DialogueGuard([property:JsonRequired] int Schema,[property:JsonRequired] string OrderId,
        [property:JsonRequired] string DeviceIdentity,[property:JsonRequired] long OrderRevision,
        [property:JsonRequired] string PlanHash,[property:JsonRequired] string JournalPath,
        [property:JsonRequired] bool Completed)
    {
        public DodoPublicationIntent? Publication{get;init;}
        public bool PublicationConfirmed{get;init;}
    }
    private static DialogueGuard? ReadGuard(string key,OrderCheckpointRecord order)
    {
        try{
            using var s=new FileStream(key+".dialogue",FileMode.Open,FileAccess.Read,FileShare.Read);
            if(s.Length is <1 or >32768)throw new InvalidDataException("Invalid dialogue guard size.");
            var g=JsonSerializer.Deserialize<DialogueGuard>(s,Json)??throw new InvalidDataException("Empty dialogue guard.");
            if(g.Schema!=1||g.OrderId!=order.OrderId||g.DeviceIdentity!=order.DeviceIdentity||
                g.OrderRevision<0||g.OrderRevision>order.Revision||(!g.Completed&&g.OrderRevision!=order.Revision)||
                g.PlanHash is not {Length:64}||!g.PlanHash.All(Uri.IsHexDigit)||
                string.IsNullOrWhiteSpace(g.JournalPath)||!Path.IsPathFullyQualified(g.JournalPath)||
                (g.Publication is not null&&(g.Publication.OperationId==Guid.Empty||g.Publication.RecipientId==Guid.Empty||
                    g.Publication.OrderId!=order.OrderId||g.Publication.DeviceIdentity!=order.DeviceIdentity||
                    g.Publication.OrderRevision!=g.OrderRevision||g.Publication.PlanHash!=g.PlanHash||
                    g.PublicationConfirmed!=g.Completed))||
                (g.Publication is null&&g.PublicationConfirmed))
                throw new InvalidDataException("Invalid dialogue guard identity or revision.");
            return g;
        }catch(FileNotFoundException){return null;}
    }
    private static void SaveGuard(string key,DialogueGuard g,bool overwrite)
    {
        string path=key+".dialogue",temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var s=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                JsonSerializer.Serialize(s,g,Json);s.Flush(flushToDisk:true);
            }
            File.Move(temp,path,overwrite);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    private static void CheckGuard(DialogueGuard g,OrderCheckpointRecord order,string hash,string journalPath)
    {
        if(g.PlanHash!=hash||g.JournalPath!=journalPath||g.OrderRevision!=order.Revision)
            throw new InvalidDataException("Dialogue guard plan, location or revision mismatch.");
        if(g.Completed)throw new InvalidOperationException("Dialogue already completed; no replay.");
    }
    private static void RequireDialogueOrder(OrderCheckpointRecord current,OrderCheckpointRecord expected)
    {
        if(current!=expected||current.Checkpoint!=DeliveryCheckpoint.MutationConfirmed||
            current.Freeze.State is not (FreezeLeaseState.None or FreezeLeaseState.Released))
            throw new InvalidOperationException("Order changed or airport/freeze unresolved.");
    }
    internal bool HasActiveDialogue(OrderCheckpointRecord expected,string hash,string journalPath)
    {
        string key=Key(expected.OrderId);using var l=Lock(key);
        var current=Read(key,expected.OrderId)??throw new InvalidOperationException("Order missing.");
        RequireDialogueOrder(current,expected);
        var g=ReadGuard(key,current);if(g is null)return false;
        CheckGuard(g,current,hash,journalPath);return true;
    }
    internal void BeginDialogue(OrderCheckpointRecord expected,string hash,string journalPath)
    {
        string key=Key(expected.OrderId);using var l=Lock(key);
        var current=Read(key,expected.OrderId)??throw new InvalidOperationException("Order missing.");
        RequireDialogueOrder(current,expected);
        if(ReadGuard(key,current)!=null)throw new InvalidOperationException("Existing dialogue guard; no new execution.");
        SaveGuard(key,new(1,current.OrderId,current.DeviceIdentity,current.Revision,hash,journalPath,false),false);
    }
    internal void CompleteDialogue(OrderCheckpointRecord expected,string hash,string journalPath,DodoSessionEvidence evidence)
    {
        if(!evidence.Verified)throw new InvalidOperationException("Fresh verified online session and matching code required.");
        string key=Key(expected.OrderId);using var l=Lock(key);
        var current=Read(key,expected.OrderId)??throw new InvalidOperationException("Order missing.");
        RequireDialogueOrder(current,expected);
        var g=ReadGuard(key,current)??throw new InvalidOperationException("Dialogue guard missing.");
        CheckGuard(g,current,hash,journalPath);
        if(g.Publication is not null)throw new InvalidOperationException("Pending publication cannot be bypassed by known-code verification.");
        SaveGuard(key,g with{Completed=true},true);
    }
    internal DodoPublicationIntent? GetPublication(OrderCheckpointRecord expected,string hash,string journalPath)
    {
        string key=Key(expected.OrderId);using var l=Lock(key);
        var current=Read(key,expected.OrderId)??throw new InvalidOperationException("Order missing.");
        RequireDialogueOrder(current,expected);
        var g=ReadGuard(key,current)??throw new InvalidOperationException("Dialogue guard missing.");
        CheckGuard(g,current,hash,journalPath);return g.Publication;
    }
    internal DodoPublicationIntent BeginPublication(OrderCheckpointRecord expected,string hash,string journalPath,Guid recipientId)
    {
        if(recipientId==Guid.Empty)throw new ArgumentException("Explicit recipient identifier required.");
        string key=Key(expected.OrderId);using var l=Lock(key);
        var current=Read(key,expected.OrderId)??throw new InvalidOperationException("Order missing.");
        RequireDialogueOrder(current,expected);
        var g=ReadGuard(key,current)??throw new InvalidOperationException("Dialogue guard missing.");
        CheckGuard(g,current,hash,journalPath);
        if(g.Publication is not null)throw new InvalidOperationException("Publication pending; query receipt only.");
        var intent=new DodoPublicationIntent(Guid.NewGuid(),recipientId,current.OrderId,current.DeviceIdentity,current.Revision,hash);
        SaveGuard(key,g with{Publication=intent},true);return intent;
    }
    internal void ConfirmPublication(OrderCheckpointRecord expected,string hash,string journalPath,DodoPublicationIntent intent,DodoPublicationReceipt receipt)
    {
        if(receipt is null||receipt.Intent!=intent||!receipt.ConfirmedForCurrentCode)
            throw new InvalidOperationException("Publication receipt not verified.");
        string key=Key(expected.OrderId);using var l=Lock(key);
        var current=Read(key,expected.OrderId)??throw new InvalidOperationException("Order missing.");
        RequireDialogueOrder(current,expected);
        var g=ReadGuard(key,current)??throw new InvalidOperationException("Dialogue guard missing.");
        CheckGuard(g,current,hash,journalPath);
        if(g.Publication!=intent)throw new InvalidOperationException("Publication intent changed.");
        SaveGuard(key,g with{Completed=true,PublicationConfirmed=true},true);
    }
    private static readonly JsonSerializerOptions Json=new(){
        WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Converters={new JsonStringEnumConverter(allowIntegerValues:false)}
    };
    public OrderCheckpointStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        root=Path.GetFullPath(directory);Directory.CreateDirectory(root);
    }
    private static void Text(string value,int max,string field)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>max||value.Any(char.IsControl))throw new ArgumentException("Invalid "+field);
    }
    private string Key(string orderId)
    {
        Text(orderId,256,"order ID");
        return Path.Combine(root,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(orderId))));
    }
    private static FileStream Lock(string key)=>new(key+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    private static void Validate(OrderCheckpointRecord r,string id)
    {
        if(r.Schema!=1||r.OrderId!=id||r.Revision<0||r.RecoveryAttempts<0||r.Revision<(long)r.Checkpoint+r.RecoveryAttempts||r.UpdatedUtc==default||!Enum.IsDefined(r.Checkpoint)||r.Freeze==null||!Enum.IsDefined(r.Freeze.State))
            throw new InvalidDataException("Invalid checkpoint schema or identity.");
        Text(r.OrderId,256,"order ID");Text(r.DeviceIdentity,256,"device identity");Text(r.Evidence,1024,"evidence");
        if(r.Freeze.State==FreezeLeaseState.None){if(r.Freeze.Token!=null)throw new InvalidDataException("Unexpected freeze token.");}
        else if(!Guid.TryParseExact(r.Freeze.Token,"N",out _))throw new InvalidDataException("Missing freeze token.");
    }
    private static OrderCheckpointRecord? Read(string key,string id)
    {
        string path=key+".json";
        // File.Exists masks permission failures; only a genuine missing file is absence.
        try{
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length is <1 or >32768)throw new InvalidDataException("Invalid checkpoint size.");
            var r=JsonSerializer.Deserialize<OrderCheckpointRecord>(stream,Json)??throw new InvalidDataException("Missing checkpoint.");
            Validate(r,id);return r;
        }catch(FileNotFoundException){return null;}
    }
    private static void Save(string key,OrderCheckpointRecord r,bool overwrite)
    {
        Validate(r,r.OrderId);
        string path=key+".json",temp=key+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                JsonSerializer.Serialize(stream,r,Json);stream.Flush(flushToDisk:true);
            }
            File.Move(temp,path,overwrite);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public OrderCheckpointRecord? Load(string orderId)
    {
        string key=Key(orderId);using var lease=Lock(key);return Read(key,orderId);
    }
    public OrderCheckpointRecord Create(string orderId,string deviceIdentity)
    {
        Text(deviceIdentity,256,"device identity");string key=Key(orderId);using var lease=Lock(key);
        if(Read(key,orderId)!=null)throw new InvalidOperationException("Order already exists; load and reconcile instead.");
        var r=new OrderCheckpointRecord(1,orderId,deviceIdentity,0,DeliveryCheckpoint.BeforeMutation,0,new(FreezeLeaseState.None,null),"Created",DateTimeOffset.UtcNow);
        Save(key,r,false);return r;
    }
    private OrderCheckpointRecord Change(string orderId,string deviceIdentity,long revision,string evidence,Func<OrderCheckpointRecord,OrderCheckpointRecord> update)
    {
        Text(evidence,1024,"evidence");Text(deviceIdentity,256,"device identity");
        string key=Key(orderId);using var lease=Lock(key);
        var old=Read(key,orderId)??throw new InvalidOperationException("Order checkpoint missing.");
        if(old.Revision!=revision||old.DeviceIdentity!=deviceIdentity)throw new InvalidOperationException("Checkpoint revision or device identity mismatch.");
        if(ReadGuard(key,old) is {Completed:false})
            throw new InvalidOperationException("Active dialogue guard; reconcile and verify Dodo before changing checkpoint.");
        var next=update(old) with{Revision=checked(old.Revision+1),Evidence=evidence,UpdatedUtc=DateTimeOffset.UtcNow};
        Save(key,next,true);return next;
    }
    public OrderCheckpointRecord Advance(string orderId,string deviceIdentity,long revision,DeliveryCheckpoint next,string evidence)
        =>Change(orderId,deviceIdentity,revision,evidence,old=>{
            if(!Enum.IsDefined(next)||(int)next!=(int)old.Checkpoint+1)throw new InvalidOperationException("Checkpoint must advance exactly one stage; never rewind.");
            if(old.Freeze.State is FreezeLeaseState.AcquirePending or FreezeLeaseState.ReleasePending or FreezeLeaseState.Uncertain)
                throw new InvalidOperationException("Unresolved freeze state; reconcile first.");
            if(next==DeliveryCheckpoint.DeliveryCommitted&&old.Freeze.State==FreezeLeaseState.OwnedPaused)
                throw new InvalidOperationException("Resolve owned freeze before commit.");
            return old with{Checkpoint=next};
        });
    public OrderCheckpointRecord CountRecovery(string orderId,string deviceIdentity,long revision,int maximum,string evidence)
        =>Change(orderId,deviceIdentity,revision,evidence,old=>{
            if(maximum is <1 or >10||old.RecoveryAttempts>=maximum||old.Checkpoint==DeliveryCheckpoint.DeliveryCommitted)
                throw new InvalidOperationException("Recovery budget exhausted or order committed.");
            return old with{RecoveryAttempts=checked(old.RecoveryAttempts+1)};
        });
    internal OrderCheckpointRecord ChangeFreeze(OrderCheckpointRecord expected,FreezeLeaseRecord next,string evidence)
        =>Change(expected.OrderId,expected.DeviceIdentity,expected.Revision,evidence,old=>{
            var state=old.Freeze.State;
            bool start=state is FreezeLeaseState.None or FreezeLeaseState.Released;
            bool valid=start?next.State==FreezeLeaseState.AcquirePending&&old.Checkpoint!=DeliveryCheckpoint.DeliveryCommitted:
                old.Freeze.Token==next.Token&&((state,next.State) is
                (FreezeLeaseState.AcquirePending,FreezeLeaseState.OwnedPaused or FreezeLeaseState.Uncertain) or
                (FreezeLeaseState.OwnedPaused,FreezeLeaseState.ReleasePending or FreezeLeaseState.Uncertain) or
                (FreezeLeaseState.ReleasePending,FreezeLeaseState.Released or FreezeLeaseState.Uncertain or FreezeLeaseState.OwnedPaused) or
                (FreezeLeaseState.Uncertain,FreezeLeaseState.Released or FreezeLeaseState.OwnedPaused));
            if(!valid)throw new InvalidOperationException("Invalid freeze state transition.");
            return old with{Freeze=next};
        });
}
