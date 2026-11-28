using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SysBot.ACNH.Adapter;

public sealed record NativeOrderJournalStatus(int Total,int Confirmed,int? UncertainStep,bool Complete);
/// <summary>Append-only per-order markers. Exact plan digest and revision are bound before
/// execution; every step intent is flushed before I/O, ACK separately after observation.
/// Existing journal always blocks automatic execution, including fully confirmed prefix.
/// Private local directory only; no distributed durability or tamper resistance.</summary>
public sealed class NativeOrderExecutionJournal
{
    private readonly string root;
    private sealed record Header(int Schema,string OrderId,string Identity,long Revision,string Digest,int Count);
    public NativeOrderExecutionJournal(string directory){ArgumentException.ThrowIfNullOrWhiteSpace(directory);root=Path.GetFullPath(directory);Directory.CreateDirectory(root);}
    private string Key(string order)=>Path.Combine(root,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(order))));
    private static void Create(string path,byte[] bytes){
        using var s=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);s.Write(bytes);s.Flush(true);
    }
    private static byte[]? Read(string path){
        try{using var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(s.Length is <1 or >8192)throw new InvalidDataException("Invalid native plan marker.");
            var bytes=new byte[(int)s.Length];s.ReadExactly(bytes);return bytes;
        }catch(FileNotFoundException){return null;}
    }
    private static byte[] Marker(string digest,int index,string state)=>Encoding.UTF8.GetBytes($"{digest}:{index:D4}:{state}");
    internal void Begin(OrderCheckpointRecord pending,string digest,int count)
        =>Create(Key(pending.OrderId)+".plan",JsonSerializer.SerializeToUtf8Bytes(new Header(1,pending.OrderId,pending.DeviceIdentity,pending.Revision,digest,count)));
    internal void Intent(string order,string digest,int index)=>Create(Key(order)+$".{index:D4}.intent",Marker(digest,index,"intent"));
    internal void Confirm(string order,string digest,int index)=>Create(Key(order)+$".{index:D4}.ack",Marker(digest,index,"ack"));
    internal void Complete(string order,string digest,int count)=>Create(Key(order)+".complete",Marker(digest,count,"complete"));
    public NativeOrderJournalStatus Inspect(OrderCheckpointRecord order){
        string k=Key(order.OrderId);
        var h=JsonSerializer.Deserialize<Header>(Read(k+".plan")??throw new InvalidOperationException("No native plan."))??throw new InvalidDataException("Invalid plan.");
        if(h.Schema!=1||h.OrderId!=order.OrderId||h.Identity!=order.DeviceIdentity||h.Revision>order.Revision||h.Count is <1 or >256||h.Digest.Length!=64||h.Digest.Any(x=>!Uri.IsHexDigit(x)))
            throw new InvalidDataException("Native plan identity mismatch.");
        int confirmed=0;int? unknown=null;bool gap=false;
        for(int i=0;i<h.Count;i++){
            var intent=Read(k+$".{i:D4}.intent");var ack=Read(k+$".{i:D4}.ack");
            if(intent!=null&&!intent.AsSpan().SequenceEqual(Marker(h.Digest,i,"intent"))||ack!=null&&!ack.AsSpan().SequenceEqual(Marker(h.Digest,i,"ack"))||
                ack!=null&&intent==null||gap&&(intent!=null||ack!=null))throw new InvalidDataException("Inconsistent plan step markers.");
            if(ack!=null)confirmed++;
            else {gap=true;if(intent!=null)unknown=i;}
        }
        var complete=Read(k+".complete");
        if(complete!=null&&(confirmed!=h.Count||!complete.AsSpan().SequenceEqual(Marker(h.Digest,h.Count,"complete"))))throw new InvalidDataException("Invalid plan completion.");
        return new(h.Count,confirmed,unknown,complete!=null);
    }
}
