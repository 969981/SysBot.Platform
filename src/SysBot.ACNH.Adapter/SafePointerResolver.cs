using SysBot.Base;

namespace SysBot.ACNH.Adapter;

/// <summary>Legacy pointer resolution without caching. The caller must own the connection lifecycle
/// (no concurrent reconnect or process change); a resolved pointer is not a permanent handle.</summary>
public sealed class SafePointerResolver(SwitchClient client)
{
    private readonly SwitchClient client=client??throw new ArgumentNullException(nameof(client));
    internal static long[] Snapshot(IEnumerable<long> jumps)
    {
        ArgumentNullException.ThrowIfNull(jumps);
        long[] chain=jumps.Take(65).ToArray();
        if(chain.Length is <2 or >64)throw new ArgumentException("Expected 2..64 pointer jumps.",nameof(jumps));
        return chain;
    }
    public static ulong? CheckedAddress(ulong pointer,long offset,int length)
    {
        if(length<=0)throw new ArgumentOutOfRangeException(nameof(length));
        if(pointer==0)return null;
        ulong address;
        if(offset>=0){
            if((ulong)offset>ulong.MaxValue-pointer)throw new InvalidDataException("Pointer offset overflows.");
            address=pointer+(ulong)offset;
        }else{
            ulong magnitude=unchecked((ulong)(-(offset+1)))+1;
            if(magnitude>pointer)throw new InvalidDataException("Pointer offset underflows.");
            address=pointer-magnitude;
        }
        if(address==0||((ulong)length-1)>ulong.MaxValue-address)throw new InvalidDataException("Invalid pointer read range.");
        return address;
    }
    public async Task<ulong?> ResolveAddressAsync(IEnumerable<long> jumps,long fieldOffset,int length,CancellationToken token=default)
    {
        if(client.Capabilities.IsBinary)throw new NotSupportedException("SBP/2 uses a combined typed pointer read, not raw PointerAll.");
        if(length<=0)throw new ArgumentOutOfRangeException(nameof(length));
        var chain=Snapshot(jumps);token.ThrowIfCancellationRequested();
        if(!client.Connected)throw new IOException("Scene device not connected.");
        ulong pointer=await client.Pointer.ResolveAllAsync(chain,token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if(!client.Connected)throw new IOException("Scene connection lost during pointer resolution.");
        return CheckedAddress(pointer,fieldOffset,length);
    }
}
