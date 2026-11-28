using System;
using System.Buffers.Binary;
using System.IO;
namespace SysBot.Base.Protocol;

public static class Sbp2ScreenshotCodec
{
    public const int MaxJpegBytes=0x7d000, MaxPayload=MaxJpegBytes+4;
    public static void Validate(ReadOnlySpan<byte> body)
    {
        if(body.Length<8||body.Length>MaxPayload||BinaryPrimitives.ReadUInt32LittleEndian(body)!=(uint)(body.Length-4)||
            body[4]!=255||body[5]!=216||body[^2]!=255||body[^1]!=217)
            throw new InvalidDataException("Invalid screenshot length or JPEG envelope.");
    }
    public static byte[] Decode(ReadOnlySpan<byte> body){Validate(body);return body[4..].ToArray();}
}
