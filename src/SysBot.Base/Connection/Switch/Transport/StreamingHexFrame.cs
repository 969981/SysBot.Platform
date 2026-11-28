using System;
using System.Buffers;
using System.IO;

namespace SysBot.Base;

/// <summary>Incremental bounded LF hexadecimal response decoder. Never expose partial output.</summary>
public sealed class StreamingHexFrame
{
    private readonly int limit;
    private readonly ArrayBufferWriter<byte> output=new();
    private int pending=-1;
    private bool complete,failed;
    public int WireBytes {get;private set;}
    public StreamingHexFrame(int maxWireBytes)
    {
        if(maxWireBytes<1||maxWireBytes>16*1024*1024)throw new ArgumentOutOfRangeException(nameof(maxWireBytes));
        limit=maxWireBytes;
    }
    public bool Append(ReadOnlySpan<byte> fragment)
    {
        if(complete||failed)throw new InvalidOperationException("Frame is terminal.");
        try{
            if(fragment.Length>limit-WireBytes)throw new InvalidDataException("Frame exceeds limit.");
            WireBytes+=fragment.Length;
            int lf=fragment.IndexOf((byte)10);
            if(lf>=0){
                if(lf!=fragment.Length-1)throw new InvalidDataException("Trailing bytes after LF.");
                fragment=fragment[..lf];
            }
            if(pending>=0&&!fragment.IsEmpty){
                Span<byte> pair=stackalloc byte[2];pair[0]=(byte)pending;pair[1]=fragment[0];
                Decode(pair);pending=-1;fragment=fragment[1..];
            }
            int even=fragment.Length&~1;
            if(even!=0)Decode(fragment[..even]);
            if(even!=fragment.Length)pending=fragment[^1];
            if(lf>=0){
                if(pending>=0)throw new InvalidDataException("Odd hex digit count.");
                complete=true;
            }else if(WireBytes==limit)throw new InvalidDataException("Missing LF.");
            return complete;
        }catch{failed=true;throw;}
    }
    private void Decode(ReadOnlySpan<byte> data)
    {
        int count=data.Length/2;
        var status=Convert.FromHexString(data,output.GetSpan(count)[..count],out int consumed,out int written);
        if(status!=OperationStatus.Done||consumed!=data.Length||written!=count)throw new InvalidDataException("Invalid hexadecimal payload.");
        output.Advance(written);
    }
    public byte[] Finish()
    {
        if(!complete||failed)throw new InvalidOperationException("Incomplete frame.");
        return output.WrittenSpan.ToArray();
    }
}
