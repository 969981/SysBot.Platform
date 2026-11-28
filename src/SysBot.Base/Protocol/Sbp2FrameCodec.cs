using System;
using System.Buffers.Binary;
using System.IO;

namespace SysBot.Base.Protocol;

public readonly record struct Sbp2Header(ushort Flags, uint RequestId, ushort Command,
    ushort Status, uint PayloadLength, uint SessionEpoch);

/// <summary>Pure framing only. No transport, authentication, mutation or device execution.</summary>
public static class Sbp2FrameCodec
{
    public const int HeaderSize=32;
    public const int MaxPayload=2*1024*1024;
    public const ushort Response=1;
    private static bool Valid(Sbp2Header h)
    {
        if(h.Flags>Response || h.RequestId==0 || h.Command==0 || h.PayloadLength>MaxPayload) return false;
        bool response=h.Flags==Response;
        if(!response && h.Status!=(ushort)Sbp2Status.Ok) return false;
        if(response && h.Status>(ushort)Sbp2Status.OutcomeUnknown) return false;
        if(response && h.Status!=(ushort)Sbp2Status.Ok && h.PayloadLength!=0) return false;
        if(h.Command==(ushort)Sbp2Command.Hello)
            return h.SessionEpoch==0 ? (!response || h.Status!=(ushort)Sbp2Status.Ok) : (response && h.Status==(ushort)Sbp2Status.Ok);
        return h.SessionEpoch!=0;
    }
    public static bool TryEncode(Sbp2Header h, Span<byte> output)
    {
        if(output.Length!=HeaderSize || !Valid(h)) return false;
        output.Clear(); "SBP2"u8.CopyTo(output);
        BinaryPrimitives.WriteUInt16LittleEndian(output[4..],2);
        BinaryPrimitives.WriteUInt16LittleEndian(output[6..],h.Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(output[8..],h.RequestId);
        BinaryPrimitives.WriteUInt16LittleEndian(output[12..],h.Command);
        BinaryPrimitives.WriteUInt16LittleEndian(output[14..],h.Status);
        BinaryPrimitives.WriteUInt32LittleEndian(output[16..],h.PayloadLength);
        BinaryPrimitives.WriteUInt32LittleEndian(output[20..],h.SessionEpoch);
        return true;
    }
    public static bool TryDecode(ReadOnlySpan<byte> input,out Sbp2Header h)
    {
        h=default;
        if(input.Length!=HeaderSize || !input[..4].SequenceEqual("SBP2"u8) ||
            BinaryPrimitives.ReadUInt16LittleEndian(input[4..])!=2 ||
            BinaryPrimitives.ReadUInt64LittleEndian(input[24..])!=0) return false;
        var candidate=new Sbp2Header(BinaryPrimitives.ReadUInt16LittleEndian(input[6..]),
            BinaryPrimitives.ReadUInt32LittleEndian(input[8..]),BinaryPrimitives.ReadUInt16LittleEndian(input[12..]),
            BinaryPrimitives.ReadUInt16LittleEndian(input[14..]),BinaryPrimitives.ReadUInt32LittleEndian(input[16..]),
            BinaryPrimitives.ReadUInt32LittleEndian(input[20..]));
        if(!Valid(candidate)) return false;
        h=candidate; return true;
    }
    public static Sbp2Header Decode(ReadOnlySpan<byte> input) =>
        TryDecode(input,out var header) ? header : throw new InvalidDataException("Invalid SBP/2 header.");
    public static bool Matches(Sbp2Header request,Sbp2Header response) =>
        Valid(request) && Valid(response) && request.Flags==0 && response.Flags==Response &&
        request.RequestId==response.RequestId && request.Command==response.Command &&
        (request.Command==(ushort)Sbp2Command.Hello || request.SessionEpoch==response.SessionEpoch);
    public static bool IsKnownCommand(ushort command) => Enum.IsDefined((Sbp2Command)command);
}
