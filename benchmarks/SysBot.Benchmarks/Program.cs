using System.Buffers.Binary;
using System.Text;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using SysBot.Base;

BenchmarkSwitcher.FromAssembly(typeof(CodecBenchmarks).Assembly).Run(args);

[MemoryDiagnoser]
public class CodecBenchmarks
{
    [Params(8, 32, 1024, 4096, 65536, 1048576, 2097152)]
    public int Size { get; set; }
    private byte[] hex = [];
    private byte[] usb = [];
    private byte[] expected = [];
    private byte[] destination = [];
    [GlobalSetup]
    public void Setup()
    {
        destination=new byte[Size];
        expected = Enumerable.Range(0, Size).Select(i => (byte)(i * 31 + 7)).ToArray();
        hex = Encoding.ASCII.GetBytes(Convert.ToHexString(expected) + "\n");
        usb = new byte[Size + 4];
        BinaryPrimitives.WriteInt32LittleEndian(usb, Size);
        expected.CopyTo(usb, 4);
        if (!Hex().AsSpan().SequenceEqual(expected) || !Usb().AsSpan().SequenceEqual(expected))
            throw new InvalidDataException("Invalid benchmark fixture");
    }
    [Benchmark]
    public byte[] HexInto(){TcpFrameCodec.DecodeHexInto(hex,destination);return destination;}
    [Benchmark]
    public byte[] Hex() => TcpFrameCodec.DecodeHex(hex, Size);
    [Benchmark]
    public byte[] Usb()
    {
        int position = 0;
        return UsbFrameCodec.ReadFrame((buffer, offset, count, _) =>
        {
            int n = Math.Min(Math.Min(count, 512), usb.Length - position);
            usb.AsSpan(position, n).CopyTo(buffer.AsSpan(offset, n));
            position += n;
            return n;
        }, maxBytes: Size);
    }
}
