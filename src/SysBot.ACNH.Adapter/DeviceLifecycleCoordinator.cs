using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SysBot.ACNH.Adapter;

/// <summary>Cooperative exclusive access on one host and one private local directory.
/// Stable physical-device slot must be provisioned identically for TCP/USB and all processes;
/// never derive it from session epoch, PID, or reboot nonce. OS handle is held for full
/// lifecycle. Persistent order reservation survives process exit and never expires.
/// Does not fence other hosts, uncooperative clients, or firmware requests still executing.</summary>
public sealed class DeviceLifecycleCoordinator
{
    private readonly string root;
    public DeviceLifecycleCoordinator(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        root=Path.GetFullPath(directory);Directory.CreateDirectory(root);
    }
    private static void Validate(string value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>256||value.Any(char.IsControl))throw new ArgumentException("Invalid device slot or order ID.");
    }
    public DeviceLifecycleLease Open(string deviceSlot,string orderId)
    {
        Validate(deviceSlot);Validate(orderId);
        string key=Path.Combine(root,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(deviceSlot))));
        var handle=new FileStream(key+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        try{
            // The original bot compatibility branch shares this physical slot lock.
            // A legacy unresolved intent must block native startup as well.
            try { using var prior=File.OpenRead(key+".legacy-intent"); throw new InvalidOperationException("Unresolved legacy device intent; operator reconciliation required."); }
            catch(FileNotFoundException) { }
            var lease=new DeviceLifecycleLease(handle,key+".reservation",deviceSlot,orderId);
            lease.Reserve();return lease;
        }catch{handle.Dispose();throw;}
    }
    public sealed class DeviceLifecycleLease : IDisposable
    {
        private readonly FileStream handle;
        private readonly string path;
        private readonly object sync=new();
        private bool disposed,completed;
        public string DeviceSlot{get;}
        public string OrderId{get;}
        private sealed record Reservation(int Schema,string DeviceSlot,string OrderId);
        internal DeviceLifecycleLease(FileStream handle,string path,string deviceSlot,string orderId)
        {this.handle=handle;this.path=path;DeviceSlot=deviceSlot;OrderId=orderId;}
        private Reservation? Read(){
            try{
                using var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(s.Length is <1 or >8192)throw new InvalidDataException("Invalid device reservation size.");
                var r=JsonSerializer.Deserialize<Reservation>(s)??throw new InvalidDataException("Empty device reservation.");
                if(r.Schema!=1||r.DeviceSlot!=DeviceSlot||string.IsNullOrWhiteSpace(r.OrderId))throw new InvalidDataException("Corrupt device reservation.");
                return r;
            }catch(FileNotFoundException){return null;}
        }
        internal void Reserve(){
            var existing=Read();
            if(existing!=null){
                if(existing.OrderId!=OrderId)throw new InvalidOperationException("Device reserved for an unresolved order; reconcile original order first.");
                return;
            }
            // CreateNew before I/O; partial/corrupt record fails closed rather than being overwritten.
            using var s=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            JsonSerializer.Serialize(s,new Reservation(1,DeviceSlot,OrderId));s.Flush(flushToDisk:true);
        }
        public void RequireOrder(string orderId){
            lock(sync){
                ObjectDisposedException.ThrowIf(disposed,this);
                if(completed||OrderId!=orderId||Read()?.OrderId!=OrderId)throw new InvalidOperationException("Device lifecycle reservation mismatch.");
            }
        }
        /// <summary>Explicit completion only after authoritative committed ledger and clean freeze.
        /// Never called by Dispose; caller must first stop and drain all device I/O.</summary>
        public void Complete(OrderCheckpointStore store){
            ArgumentNullException.ThrowIfNull(store);
            lock(sync){
                RequireOrder(OrderId);
                var r=store.Load(OrderId)??throw new InvalidOperationException("Checkpoint missing.");
                if(r.Checkpoint!=DeliveryCheckpoint.DeliveryCommitted||r.Freeze.State is not (FreezeLeaseState.None or FreezeLeaseState.Released))
                    throw new InvalidOperationException("Unresolved device reservation; no release.");
                File.Delete(path);completed=true;
            }
        }
        public void Dispose(){
            lock(sync){if(disposed)return;disposed=true;handle.Dispose();}
        }
    }
}
