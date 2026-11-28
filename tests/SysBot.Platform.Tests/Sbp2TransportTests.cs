using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using SysBot.Base;
using SysBot.Base.Protocol;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class Sbp2TransportTests
{
    private static (Sbp2Header Header,byte[] Body) Respond(Sbp2Header req,byte[] body,uint epoch=42)
    {
        if(req.Command==(ushort)Sbp2Command.Hello)
        {
            Assert.That(req.SessionEpoch,Is.Zero);
            Assert.That(body.Length,Is.EqualTo(8));
            byte[] selected=new byte[16];
            BinaryPrimitives.WriteUInt32LittleEndian(selected,15);
            BinaryPrimitives.WriteUInt32LittleEndian(selected.AsSpan(4),65536);
            return (req with{Flags=1,SessionEpoch=epoch,PayloadLength=16},selected);
        }
        Assert.That(req.SessionEpoch,Is.EqualTo(epoch));
        if(!Sbp2PayloadCodec.TryReadSize((Sbp2Command)req.Command,body,65536,out uint length,out _))
            throw new InvalidDataException("Unexpected read payload.");
        byte[] data=Enumerable.Range(0,(int)length).Select(i=>(byte)i).ToArray();
        return (req with{Flags=1,PayloadLength=length},data);
    }
    private static byte[] Encode(Sbp2Header header)
    {
        byte[] bytes=new byte[32];Assert.That(Sbp2FrameCodec.TryEncode(header,bytes),Is.True);return bytes;
    }
    [Test]
    public async Task TcpFacadeReadsFragmentedRawFrames()
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var server=Task.Run(async()=>
        {
            using var peer=await listener.AcceptTcpClientAsync(stop.Token);
            using var stream=peer.GetStream();
            for(int i=0;i<4;i++)
            {
                byte[] bytes=new byte[32];await stream.ReadExactlyAsync(bytes,stop.Token);
                var req=Sbp2FrameCodec.Decode(bytes);
                Assert.That(req.RequestId,Is.EqualTo(i+1));
                var body=new byte[(int)req.PayloadLength];await stream.ReadExactlyAsync(body,stop.Token);
                var response=Respond(req,body);
                foreach(var part in new[]{Encode(response.Header),response.Body})
                    for(int pos=0;pos<part.Length;pos+=3)
                        await stream.WriteAsync(part.AsMemory(pos,Math.Min(3,part.Length-pos)),stop.Token);
            }
        },stop.Token);
        try
        {
            using var c=new SwitchClient(new SwitchConnectionConfig{Protocol=SwitchProtocol.WiFi,IP="127.0.0.1",Port=((IPEndPoint)listener.LocalEndpoint).Port},BotbaseProfile.PlatformTcp2);
            c.Connect();
            Assert.That(c.BinaryNegotiation?.MaxPayload,Is.EqualTo(65536));
            Assert.That(await c.Memory.ReadMainAsync(0x100,4,stop.Token),Is.EqualTo(new byte[]{0,1,2,3}));
            Assert.That(await c.Memory.ReadMultiAsync(SwitchOffsetType.Main,new Dictionary<ulong,int>{{16,3},{32,2}},stop.Token),Is.EqualTo(new byte[]{0,1,2,3,4}));
            Assert.That(await c.Pointer.ReadBinaryBatchAsync(new[]{new Sbp2Pointer(3,new long[]{16,-8}),new Sbp2Pointer(3,new long[]{16,24})},true,stop.Token),Has.Length.EqualTo(6));
            await server;
        }
        finally {stop.Cancel();}
    }
    private sealed class BinaryUsb : IUsbEndpointChannel
    {
        private readonly Queue<byte> response=new();
        private Sbp2Header? pending;
        public bool IsOpen{get;private set;}
        public bool FailRead, WrongEpoch, ShortWrite, EnableWrites, DropWriteAck;
        public int WriteOperations;
        public bool EnableHid,EnableRuntime,DropHidAck,EnableScreenshot;
        public int HidOperations;
        public bool EnableFreeze,DropFreezeAck,EnableFreezeV2,DropV2CommitAck;
        public int V2Commits,V2Stages,V2Statuses;
        public bool V2WorkerVerified;
        private byte[]? v2Manifest;
        private readonly List<byte> v2Data=new();
        private uint v2State;
        public int FreezeOperations;
        private ulong freezeGeneration=1;
        private bool freezeOwned;
        private byte[]? freezeOwner;
        public bool ChangeFreezeIdentity;
        public bool EnableAcnhIdentity,ChangeAcnhIdentity;
        public int AcnhReadOperations;
        public bool AirportProbe;
        private int airportSceneReads;
        public int Requests;
        public Action? BeforeRead;
        public void Open(){IsOpen=true;pending=null;response.Clear();}
        public void Close(){IsOpen=false;pending=null;response.Clear();}
        public int Write(byte[] data,int timeoutMs)
        {
            if(!IsOpen)throw new IOException("Closed");
            if(ShortWrite)return data.Length-1;
            if(pending is null)
            {
                Assert.That(response,Is.Empty);
                pending=Sbp2FrameCodec.Decode(data);
                if(pending.Value.PayloadLength==0)Complete(Array.Empty<byte>());
            }
            else Complete(data);
            return data.Length;
        }
        private void Complete(byte[] data)
        {
            var req=pending!.Value;pending=null;Requests++;
            Assert.That(data.Length,Is.EqualTo(req.PayloadLength));
            if(req.Command==(ushort)Sbp2Command.Hello && (EnableWrites||EnableHid||EnableRuntime||EnableScreenshot||EnableFreeze||EnableAcnhIdentity))
            {
                var negotiated=Respond(req,data);
                uint offered=(EnableWrites?0x16fu:15u)|(EnableHid?3072u:0u)|(EnableRuntime?512u:0u)|(EnableScreenshot?4096u:0u)|(EnableFreeze?8192u:0u)|(EnableAcnhIdentity?256u:0u)|(EnableFreezeV2?16384u:0u);
                BinaryPrimitives.WriteUInt32LittleEndian(negotiated.Body,offered & BinaryPrimitives.ReadUInt32LittleEndian(data));
                if(EnableScreenshot||EnableFreeze)BinaryPrimitives.WriteUInt32LittleEndian(negotiated.Body.AsSpan(4),2097152);
                foreach(byte b in Encode(negotiated.Header).Concat(negotiated.Body))response.Enqueue(b);
                return;
            }
            if(req.Command==(ushort)Sbp2Command.GetDeviceIdentity&&EnableAcnhIdentity){
                byte[] identity=new byte[72];
                BinaryPrimitives.WriteUInt64LittleEndian(identity,ChangeAcnhIdentity?99ul:1ul);
                BinaryPrimitives.WriteUInt64LittleEndian(identity.AsSpan(8),SysBot.ACNH.Adapter.Sbp2AcnhReadSession.AcnhTitle);
                BinaryPrimitives.WriteUInt64LittleEndian(identity.AsSpan(16),2);
                BinaryPrimitives.WriteUInt64LittleEndian(identity.AsSpan(24),4096);
                BinaryPrimitives.WriteUInt64LittleEndian(identity.AsSpan(32),8192);
                identity.AsSpan(40).Fill(0xAB);
                foreach(byte b in Encode(req with{Flags=1,PayloadLength=72}).Concat(identity))response.Enqueue(b);
                return;
            }
            if(EnableAcnhIdentity&&req.Command==(ushort)Sbp2Command.ReadHeap)AcnhReadOperations++;
            if(AirportProbe&&req.Command==(ushort)Sbp2Command.ReadPointer){
                Assert.That(Sbp2PayloadCodec.TryReadSize(Sbp2Command.ReadPointer,data,65536,out uint size,out _),Is.True);
                var bytes=new byte[(int)size];
                if(size==4)BinaryPrimitives.WriteUInt32LittleEndian(bytes,HidOperations>=2&&airportSceneReads++==0?0xC906u:0xC0066666u);
                else if(size==64){bytes[0]=HidOperations>=2?(byte)2:(byte)1;bytes[60]=7;}
                else throw new InvalidDataException("Unexpected airport pointer.");
                foreach(byte b in Encode(req with{Flags=1,PayloadLength=size}).Concat(bytes))response.Enqueue(b);
                return;
            }
            if(req.Command==(ushort)Sbp2Command.GetFreezeMetrics){
                Assert.That(EnableFreezeV2&&data.Length==0,Is.True);
                ulong count=(ulong)V2Stages,bytes=(ulong)v2Data.Count;
                ulong[] metrics={V2WorkerVerified?1ul:0ul,0,V2WorkerVerified?bytes:0,V2WorkerVerified?count:0,V2WorkerVerified?count:0,
                    0,0,0,bytes,0,bytes,V2WorkerVerified?freezeGeneration:0,freezeGeneration,0,0,count,0,1};
                byte[] a=new byte[144];for(int i=0;i<metrics.Length;i++)BinaryPrimitives.WriteUInt64LittleEndian(a.AsSpan(i*8),metrics[i]);
                foreach(byte b in Encode(req with{Flags=1,PayloadLength=144}).Concat(a))response.Enqueue(b);
                return;
            }
            if(req.Command==(ushort)Sbp2Command.FreezeMapV2){
                Assert.That(EnableFreezeV2,Is.True);
                uint op=BinaryPrimitives.ReadUInt32LittleEndian(data),total=BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(64)),index=BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(72));
                var manifest=data.AsSpan(8,64).ToArray();
                if(op==0){Assert.That(v2State,Is.Zero);v2Manifest=manifest;v2Data.Clear();v2State=1;}
                else{
                    Assert.That(manifest,Is.EqualTo(v2Manifest));
                    if(op==1){
                        Assert.That(v2State,Is.EqualTo(1));Assert.That(index,Is.EqualTo(V2Stages));V2Stages++;
                        v2Data.AddRange(data.AsSpan(80).ToArray());
                    }else if(op==3){
                        Assert.That(v2Data.Count,Is.EqualTo(total));
                        Assert.That(Sbp2FreezeMapV2Codec.ComputeCrc32(v2Data.ToArray()),Is.EqualTo(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(68))));v2State=2;
                    }else if(op==4){Assert.That(v2State,Is.EqualTo(2));v2State=3;freezeGeneration++;V2Commits++;if(DropV2CommitAck)return;}
                    else if(op==2){V2Statuses++;}
                    else throw new InvalidDataException("Unexpected V2 operation.");
                }
                byte[] a=new byte[96];manifest.CopyTo(a,8);
                BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(4),v2State);
                BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(72),(uint)v2Data.Count);
                BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(76),(uint)V2Stages);
                BinaryPrimitives.WriteUInt64LittleEndian(a.AsSpan(80),freezeGeneration);
                foreach(byte b in Encode(req with{Flags=1,PayloadLength=96}).Concat(a))response.Enqueue(b);
                return;
            }
            if(req.Command==(ushort)Sbp2Command.FreezeIdentity){
                Assert.That(EnableFreeze,Is.True);Assert.That(data[0],Is.EqualTo(1)); // recovery may only observe
                byte[] ack=new byte[48];
                BinaryPrimitives.WriteUInt64LittleEndian(ack,ChangeFreezeIdentity?99ul:1ul);
                BinaryPrimitives.WriteUInt64LittleEndian(ack.AsSpan(8),2);
                BinaryPrimitives.WriteUInt64LittleEndian(ack.AsSpan(16),3);
                BinaryPrimitives.WriteUInt64LittleEndian(ack.AsSpan(24),freezeGeneration);
                data.AsSpan(8,16).CopyTo(ack.AsSpan(32));
                foreach(byte b in Encode(req with{Flags=1,PayloadLength=48}).Concat(ack))response.Enqueue(b);
                return;
            }
            if(req.Command==(ushort)Sbp2Command.FreezeOwnership){
                Assert.That(EnableFreeze,Is.True);
                var op=BinaryPrimitives.ReadUInt32LittleEndian(data);
                var ack=data.ToArray();
                if(op==1){Assert.That(freezeOwned,Is.False);freezeOwned=true;freezeOwner=data.AsSpan(40,16).ToArray();freezeGeneration++;FreezeOperations++;}
                if(op==2){Assert.That(freezeOwned,Is.True);Assert.That(data.AsSpan(40,16).ToArray(),Is.EqualTo(freezeOwner));freezeOwned=false;freezeOwner=null;freezeGeneration++;FreezeOperations++;}
                BinaryPrimitives.WriteUInt32LittleEndian(ack,op==0?0u:1u);
                BinaryPrimitives.WriteUInt32LittleEndian(ack.AsSpan(4),freezeOwned?(data.AsSpan(40,16).SequenceEqual(freezeOwner)?3u:4u):1u);
                BinaryPrimitives.WriteUInt64LittleEndian(ack.AsSpan(32),freezeGeneration);
                if(DropFreezeAck&&op!=0)return;
                foreach(byte b in Encode(req with{Flags=1,PayloadLength=56}).Concat(ack))response.Enqueue(b);
                return;
            }
            if(req.Command==(ushort)Sbp2Command.WriteMemory || req.Command==(ushort)Sbp2Command.WriteBatch)
            {
                Assert.That(EnableWrites,Is.True);
                Assert.That(Sbp2WriteCodec.TryValidate((Sbp2Command)req.Command,data,65536,out int count,out bool verify),Is.True);
                WriteOperations++;
                if(DropWriteAck)return;
                byte[] ack=new byte[8+4*count];
                BinaryPrimitives.WriteUInt32LittleEndian(ack.AsSpan(4),(uint)count);
                for(int i=0;i<count;i++)BinaryPrimitives.WriteUInt32LittleEndian(ack.AsSpan(8+4*i),verify?2u:1u);
                foreach(byte b in Encode(req with{Flags=1,PayloadLength=(uint)ack.Length}).Concat(ack))response.Enqueue(b);
                return;
            }
            if(req.Command==(ushort)Sbp2Command.CaptureScreenshot){
                Assert.That(EnableScreenshot && data.Length==0,Is.True);
                byte[] shot={4,0,0,0,255,216,255,217};
                foreach(byte b in Encode(req with{Flags=1,PayloadLength=8}).Concat(shot))response.Enqueue(b);
                return;
            }
            if(req.Command==(ushort)Sbp2Command.HidSequence){
                Assert.That(EnableHid && Sbp2HidCodec.ValidateSequence(data),Is.True);HidOperations++;
                foreach(byte b in Encode(req with{Flags=1,PayloadLength=4}).Concat(new byte[4]))response.Enqueue(b);
                return;
            }
            if(req.Command==(ushort)Sbp2Command.HidControl){
                Assert.That(EnableHid && Sbp2HidCodec.Validate(data),Is.True);HidOperations++;
                if(DropHidAck)return;
                foreach(byte b in Encode(req with{Flags=1,PayloadLength=4}).Concat(new byte[4]))response.Enqueue(b);
                return;
            }
            if(req.Command==(ushort)Sbp2Command.GetRuntimeMetrics){
                Assert.That(EnableRuntime,Is.True);byte[] stats=new byte[144];
                BinaryPrimitives.WriteUInt64LittleEndian(stats.AsSpan(88),2097152);
                foreach(byte b in Encode(req with{Flags=1,PayloadLength=144}).Concat(stats))response.Enqueue(b);
                return;
            }
            var r=Respond(req,data);
            if(FailRead && req.Command!=(ushort)Sbp2Command.Hello)
                r=(r.Header with{Status=(ushort)Sbp2Status.ReadFailed,PayloadLength=0},Array.Empty<byte>());
            if(WrongEpoch && req.Command!=(ushort)Sbp2Command.Hello)r=(r.Header with{SessionEpoch=43},r.Body);
            foreach(byte b in Encode(r.Header).Concat(r.Body))response.Enqueue(b);
        }
        public int Read(byte[] data,int offset,int count,int timeoutMs)
        {
            BeforeRead?.Invoke();
            int n=Math.Min(3,Math.Min(count,response.Count));
            for(int i=0;i<n;i++)data[offset+i]=response.Dequeue();
            return n;
        }
    }
    [Test]
    public async Task UsbFragmentsReadErrorsAndFaultIsolation()
    {
        var usb=new BinaryUsb();
        using var c=new SwitchClient(new Sbp2SwitchTransport(usb),allowMutation:true);
        c.Connect();
        Assert.That(await c.Memory.ReadAbsoluteAsync(0x100,5),Is.EqualTo(new byte[]{0,1,2,3,4}));
        usb.FailRead=true;
        var ex=Assert.ThrowsAsync<Sbp2CommandException>(async()=>await c.Memory.ReadMainAsync(0x100,4));
        Assert.That(ex!.Status,Is.EqualTo(Sbp2Status.ReadFailed));
        Assert.That(c.Connected,Is.True);
        int requests=usb.Requests;
        Assert.ThrowsAsync<NotSupportedException>(async()=>await c.Memory.WriteMainAsync(0x100,new byte[]{1}));
        Assert.That(usb.Requests,Is.EqualTo(requests));
        usb.FailRead=false;usb.WrongEpoch=true;
        Assert.ThrowsAsync<InvalidDataException>(async()=>await c.Memory.ReadMainAsync(0x100,4));
        Assert.That(c.Connected,Is.False);
        Assert.That(usb.IsOpen,Is.False);
    }
    [Test]
    public async Task SceneStateReaderBinaryReadFailedIsBoundedAndWrongEpochNeverRetries()
    {
        var usb=new BinaryUsb();
        using var c=new SwitchClient(new Sbp2SwitchTransport(usb));
        c.Connect();usb.FailRead=true;
        var reader=new SysBot.ACNH.Adapter.SceneStateReader(c,new long[]{256,8},maxAttempts:2,pollDelay:TimeSpan.Zero);
        var unavailable=await reader.ReadAsync();
        Assert.That(unavailable.State,Is.EqualTo(SysBot.ACNH.Adapter.AcnhSceneState.Unavailable));
        Assert.That(unavailable.UnavailableReason,Is.EqualTo(SysBot.ACNH.Adapter.SceneUnavailableReason.BinaryReadFailed));
        Assert.That(unavailable.Attempts,Is.EqualTo(2));Assert.That(usb.Requests,Is.EqualTo(3));
        usb.FailRead=false;
        var value=await reader.ReadAsync();
        Assert.That(value.RawValue,Is.EqualTo(0x03020100u));Assert.That(value.Attempts,Is.EqualTo(1));
        usb.WrongEpoch=true;int before=usb.Requests;
        Assert.ThrowsAsync<InvalidDataException>(async()=>await reader.ReadAsync());
        Assert.That(usb.Requests,Is.EqualTo(before+1));Assert.That(c.Connected,Is.False);
    }
    [Test]
    public void UsbShortWriteClosesAndLegacyRejectsBinaryProfiles()
    {
        var usb=new BinaryUsb();
        using var c=new SwitchClient(new Sbp2SwitchTransport(usb));
        c.Connect();usb.ShortWrite=true;
        Assert.ThrowsAsync<IOException>(async()=>await c.Memory.ReadMainAsync(0x100,4));
        Assert.That(c.Connected,Is.False);
        Assert.Throws<ArgumentException>(()=>new SwitchTransport(new SwitchConnectionConfig{Protocol=SwitchProtocol.WiFi,IP="127.0.0.1"},BotbaseProfile.PlatformTcp2));
    }
    [Test]
    public async Task QueuedCancellationDoesNotSendOrFaultActiveRequest()
    {
        var usb=new BinaryUsb();
        var transport=new Sbp2SwitchTransport(usb);
        transport.Connect();
        using var entered=new ManualResetEventSlim();
        using var release=new ManualResetEventSlim();
        using var cancel=new CancellationTokenSource();
        var body=Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Main,new(256,4));
        usb.BeforeRead=()=>{entered.Set();if(!release.Wait(TimeSpan.FromSeconds(3)))throw new TimeoutException("Test gate");};
        var active=transport.ReadAsync(Sbp2Command.ReadMain,body);
        try
        {
            Assert.That(entered.Wait(TimeSpan.FromSeconds(2)),Is.True);
            var queued=transport.ReadAsync(Sbp2Command.ReadMain,body,cancel.Token);
            cancel.Cancel();
            try {await queued;Assert.Fail("Queued request must cancel.");}
            catch(OperationCanceledException){}
            Assert.That(usb.Requests,Is.EqualTo(2));
        }
        finally {release.Set();}
        try
        {
            Assert.That(await active,Is.EqualTo(new byte[]{0,1,2,3}));
            Assert.That(transport.Connected,Is.True);
        }
        finally {transport.Disconnect();}
    }
    [Test]
    public async Task QueuedRequestCannotContinueAfterFaultedGeneration()
    {
        var usb=new BinaryUsb();
        var transport=new Sbp2SwitchTransport(usb);
        transport.Connect();usb.WrongEpoch=true;
        using var entered=new ManualResetEventSlim();
        using var release=new ManualResetEventSlim();
        var body=Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Main,new(256,4));
        usb.BeforeRead=()=>{entered.Set();if(!release.Wait(TimeSpan.FromSeconds(3)))throw new TimeoutException("Test gate");};
        var active=transport.ReadAsync(Sbp2Command.ReadMain,body);
        Task<byte[]>? queued=null;
        try
        {
            Assert.That(entered.Wait(TimeSpan.FromSeconds(2)),Is.True);
            queued=transport.ReadAsync(Sbp2Command.ReadMain,body);
        }
        finally {release.Set();}
        Assert.ThrowsAsync<InvalidDataException>(async()=>await active);
        Assert.ThrowsAsync<IOException>(async()=>await queued!);
        Assert.That(usb.Requests,Is.EqualTo(2));
        usb.BeforeRead=null;usb.WrongEpoch=false;
        transport.Connect();
        try {Assert.That(await transport.ReadAsync(Sbp2Command.ReadMain,body),Has.Length.EqualTo(4));}
        finally {transport.Disconnect();}
    }
    [Test]
    public async Task QueueAdmissionIsBoundedBeforePayloadClone()
    {
        var usb=new BinaryUsb();
        var transport=new Sbp2SwitchTransport(usb);
        transport.Connect();
        using var entered=new ManualResetEventSlim();
        using var release=new ManualResetEventSlim();
        using var cancel=new CancellationTokenSource();
        var body=Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Main,new(256,4));
        usb.BeforeRead=()=>{entered.Set();if(!release.Wait(TimeSpan.FromSeconds(3)))throw new TimeoutException("Test gate");};
        var active=transport.ReadAsync(Sbp2Command.ReadMain,body);
        var queued=new List<Task<byte[]>>();
        try
        {
            Assert.That(entered.Wait(TimeSpan.FromSeconds(2)),Is.True);
            for(int i=0;i<15;i++)queued.Add(transport.ReadAsync(Sbp2Command.ReadMain,body,cancel.Token));
            Assert.ThrowsAsync<InvalidOperationException>(async()=>await transport.ReadAsync(Sbp2Command.ReadMain,body));
            cancel.Cancel();
            foreach(var task in queued)
            {
                try{await task;Assert.Fail("Queued request must cancel.");}
                catch(OperationCanceledException){}
            }
            Assert.That(usb.Requests,Is.EqualTo(2));
        }
        finally {cancel.Cancel();release.Set();}
        try
        {
            Assert.That(await active,Has.Length.EqualTo(4));
            usb.BeforeRead=null;
            Assert.That(await transport.ReadAsync(Sbp2Command.ReadMain,body),Has.Length.EqualTo(4));
        }
        finally {transport.Disconnect();}
    }
    [Test]
    public async Task ExplicitWriteAckAndMissingAckNeverReplay()
    {
        var usb=new BinaryUsb{EnableWrites=true};
        using var client=new SwitchClient(new Sbp2SwitchTransport(usb,true),allowMutation:true);
        client.Connect();
        var identity=new Sbp2DeviceIdentity(1,2,0,3,4,new string('A',64));
        var items=new[]{new Sbp2WriteItem(16,new byte[]{1}),new Sbp2WriteItem(18,new byte[]{2})};
        var ack=await client.Memory.WriteAcknowledgedAsync(identity,items);
        Assert.That(ack.AllSucceeded,Is.True);
        Assert.That(ack.Items,Is.EqualTo(new[]{Sbp2WriteItemStatus.Verified,Sbp2WriteItemStatus.Verified}));
        Assert.That(usb.WriteOperations,Is.EqualTo(1));
        usb.DropWriteAck=true;
        var ex=Assert.ThrowsAsync<Sbp2WriteOutcomeUnknownException>(async()=>await client.Memory.WriteAcknowledgedAsync(identity,items));
        Assert.That(ex!.RequestId,Is.EqualTo(3));Assert.That(ex.SessionEpoch,Is.EqualTo(42));
        Assert.That(client.Connected,Is.False);
        Assert.That(usb.WriteOperations,Is.EqualTo(2));
    }
    [Test]
    public void BinaryWritesRemainDisabledWithoutBothOptIns()
    {
        var usb=new BinaryUsb();
        using var client=new SwitchClient(new Sbp2SwitchTransport(usb,true),allowMutation:true);
        client.Connect();
        var identity=new Sbp2DeviceIdentity(1,2,0,3,4,new string('A',64));
        Assert.ThrowsAsync<NotSupportedException>(async()=>await client.Memory.WriteAcknowledgedAsync(identity,new[]{new Sbp2WriteItem(16,new byte[]{1})}));
        Assert.That(usb.WriteOperations,Is.Zero);
    }
    [Test]
    public async Task BinaryControllerAndRuntimeMetricsUseTypedNegotiation()
    {
        var usb=new BinaryUsb{EnableHid=true,EnableRuntime=true};
        using var c=new SwitchClient(new Sbp2SwitchTransport(usb,true),allowMutation:true);
        c.Connect();
        Assert.That(await c.Controller.AcquireBinaryAsync(),Is.EqualTo(Sbp2ControllerResult.Applied));
        Assert.That(await c.Controller.SetBinaryStateAsync(new(Sbp2Buttons.A,120,-120)),Is.EqualTo(Sbp2ControllerResult.Applied));
        Assert.That((await c.Device.GetRuntimeMetricsAsync()).PeakReserved,Is.EqualTo(2097152));
        Assert.That(await c.Controller.ResetBinaryAsync(),Is.EqualTo(Sbp2ControllerResult.Applied));
        usb.DropHidAck=true;
        Assert.ThrowsAsync<Sbp2HidOutcomeUnknownException>(async()=>await c.Controller.ReleaseBinaryAsync());
        Assert.That(c.Connected,Is.False);
        Assert.That(usb.HidOperations,Is.EqualTo(4));
    }
    [Test]
    public async Task ReadOnlyBinaryCanQueryMetricsButNotControl()
    {
        var usb=new BinaryUsb{EnableHid=true,EnableRuntime=true};
        using var c=new SwitchClient(new Sbp2SwitchTransport(usb));
        c.Connect();
        Assert.That((await c.Device.GetRuntimeMetricsAsync()).PeakReserved,Is.EqualTo(2097152));
        Assert.Throws<InvalidOperationException>(()=>c.Controller.AcquireBinaryAsync());
        Assert.That(usb.HidOperations,Is.Zero);
        Assert.Throws<ArgumentException>(()=>Sbp2HidCodec.Encode(Sbp2ControllerOperation.SetState,new(Sbp2Buttons.A,-32768)));
        Assert.Throws<ArgumentException>(()=>Sbp2HidCodec.Encode(Sbp2ControllerOperation.Reset,new(Sbp2Buttons.A)));
    }
    [Test]
    public async Task ScreenshotVariableLengthAndBoundedSequence()
    {
        var usb=new BinaryUsb{EnableHid=true,EnableScreenshot=true};
        using var c=new SwitchClient(new Sbp2SwitchTransport(usb,true),allowMutation:true);
        c.Connect();
        Assert.That(await c.Screen.CaptureAsync(),Is.EqualTo(new byte[]{255,216,255,217}));
        Assert.That(await c.Controller.AcquireBinaryAsync(),Is.EqualTo(Sbp2ControllerResult.Applied));
        Assert.That(await c.Controller.SequenceBinaryAsync(new[]{new Sbp2ControllerStep(50,new(Sbp2Buttons.A)),new Sbp2ControllerStep(50,default)}),Is.EqualTo(Sbp2ControllerResult.Applied));
        Assert.Throws<InvalidDataException>(()=>Sbp2ScreenshotCodec.Decode(new byte[]{5,0,0,0,255,216,255,217}));
        Assert.Throws<ArgumentException>(()=>Sbp2HidCodec.EncodeSequence(Enumerable.Repeat(new Sbp2ControllerStep(250,default),5).ToArray()));
        Assert.That(usb.HidOperations,Is.EqualTo(2));
    }

    [Test]
    public async Task FreezeTransportExplicitOptInAndLostAckReconciliation()
    {
        var usb=new BinaryUsb{EnableWrites=true,EnableFreeze=true};
        var acquire=new Sbp2FreezeRequest(Sbp2FreezeOperation.Acquire,new(1,2),3,1,new(4,5));
        var denied=new Sbp2SwitchTransport(usb,true);
        try{
        await denied.ConnectAsync();
        Assert.That((denied.Negotiated!.Value.Capabilities&Sbp2Capability.FreezeOwnership)==0,Is.True);
        int requests=usb.Requests;
        Assert.ThrowsAsync<InvalidOperationException>(async()=>await denied.FreezeOwnershipAsync(acquire));
        Assert.That(usb.Requests,Is.EqualTo(requests));
        }finally{denied.Disconnect();}
        var transport=new Sbp2SwitchTransport(usb,true,true);
        try{
        await transport.ConnectAsync();
        Assert.That((transport.Negotiated!.Value.Capabilities&Sbp2Capability.FreezeOwnership)!=0,Is.True);
        usb.DropFreezeAck=true;
        Assert.ThrowsAsync<Sbp2FreezeOutcomeUnknownException>(async()=>await transport.FreezeOwnershipAsync(acquire));
        Assert.That(transport.Connected,Is.False);
        Assert.That(usb.FreezeOperations,Is.EqualTo(1));
        usb.DropFreezeAck=false;
        await transport.ConnectAsync();
        var state=await transport.FreezeOwnershipAsync(acquire with{Operation=Sbp2FreezeOperation.Observe,Generation=0});
        Assert.That(state.Evidence,Is.EqualTo(Sbp2FreezeEvidence.Owned));
        Assert.That(state.Generation,Is.EqualTo(2));
        Assert.That(usb.FreezeOperations,Is.EqualTo(1));
        var release=await transport.FreezeOwnershipAsync(acquire with{Operation=Sbp2FreezeOperation.Release,Generation=2});
        Assert.That(release.Evidence,Is.EqualTo(Sbp2FreezeEvidence.Active));
        Assert.That(usb.FreezeOperations,Is.EqualTo(2));
        }finally{transport.Disconnect();}
    }

    [Test]
    public async Task FreezeBackendPersistentOrderLostAcksAndRestartIdentity()
    {
        string directory=Path.Combine(Path.GetTempPath(),"sbp2-order-"+Guid.NewGuid().ToString("N"));
        var usb=new BinaryUsb{EnableWrites=true,EnableFreeze=true};
        var transport=new Sbp2SwitchTransport(usb,true,true);
        try{
            await transport.ConnectAsync();
            var identity=new SysBot.ACNH.Adapter.Sbp2FreezeDeviceKey(new(1,2),3,5,6).ToString();
            var store=new SysBot.ACNH.Adapter.OrderCheckpointStore(directory);
            var backend=new SysBot.ACNH.Adapter.Sbp2VerifiedFreezeBackend(transport);
            var lease=new SysBot.ACNH.Adapter.FreezePauseLease(store,backend);
            var r=store.Create("order",identity);
            usb.DropFreezeAck=true;
            Assert.ThrowsAsync<Sbp2FreezeOutcomeUnknownException>(async()=>await lease.AcquireAsync(r));
            Assert.That(store.Load("order")!.Freeze.State,Is.EqualTo(SysBot.ACNH.Adapter.FreezeLeaseState.Uncertain));
            Assert.That(usb.FreezeOperations,Is.EqualTo(1));
            usb.DropFreezeAck=false;await transport.ConnectAsync();
            var reopened=new SysBot.ACNH.Adapter.OrderCheckpointStore(directory);
            var reopenedLease=new SysBot.ACNH.Adapter.FreezePauseLease(reopened,backend);
            var reconciler=new SysBot.ACNH.Adapter.FreezeLeaseReconciler(reopened,reopenedLease);
            usb.ChangeFreezeIdentity=true;
            var blocked=await reconciler.ReconcileAsync("order",identity);
            Assert.That(blocked.Result,Is.EqualTo(SysBot.ACNH.Adapter.FreezeReconciliationResult.OperatorRequired));
            Assert.That(usb.FreezeOperations,Is.EqualTo(1));
            usb.ChangeFreezeIdentity=false;
            var owned=await reconciler.ReconcileAsync("order",identity);
            Assert.That(owned.Record.Freeze.State,Is.EqualTo(SysBot.ACNH.Adapter.FreezeLeaseState.OwnedPaused));
            Assert.That(usb.FreezeOperations,Is.EqualTo(1));
            usb.DropFreezeAck=true;
            Assert.ThrowsAsync<Sbp2FreezeOutcomeUnknownException>(async()=>await reopenedLease.ReleaseAsync(owned.Record));
            Assert.That(usb.FreezeOperations,Is.EqualTo(2));
            usb.DropFreezeAck=false;await transport.ConnectAsync();
            var active=await reconciler.ReconcileAsync("order",identity);
            Assert.That(active.Record.Freeze.State,Is.EqualTo(SysBot.ACNH.Adapter.FreezeLeaseState.Released));
            Assert.That(usb.FreezeOperations,Is.EqualTo(2));
        }finally{transport.Disconnect();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }

    [Test]
    public async Task AcnhReadSessionRejectsIdentityChangeBeforeReadAndNeverReconnects()
    {
        string root=Path.Combine(Path.GetTempPath(),"acnh-native-read-"+Guid.NewGuid().ToString("N"));
        try{
            var usb=new BinaryUsb{EnableAcnhIdentity=true};
            using var device=new SysBot.ACNH.Adapter.DeviceLifecycleCoordinator(root).Open("switch","maintenance");
            var expected=new Sbp2DeviceIdentity(1,SysBot.ACNH.Adapter.Sbp2AcnhReadSession.AcnhTitle,2,4096,8192,string.Concat(Enumerable.Repeat("AB",32)));
            await using var session=await SysBot.ACNH.Adapter.Sbp2AcnhReadSession.OpenUsbAsync(usb,device,expected);
            Assert.That(await session.ReadHeapAsync(100,4),Is.EqualTo(new byte[]{0,1,2,3}));
            Assert.That(usb.AcnhReadOperations,Is.EqualTo(1));
            usb.ChangeAcnhIdentity=true;
            Assert.ThrowsAsync<IOException>(async()=>await session.ReadHeapAsync(100,4));
            Assert.That(usb.AcnhReadOperations,Is.EqualTo(1));Assert.That(usb.IsOpen,Is.False);
            usb.ChangeAcnhIdentity=false;
            int requests=usb.Requests;
            Assert.ThrowsAsync<ObjectDisposedException>(async()=>await session.ReadHeapAsync(100,4));
            Assert.That(usb.Requests,Is.EqualTo(requests));
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Test]
    public async Task FreezeV2FullMapCommitAckLostReconcilesWithoutReplay()
    {
        string root=Path.Combine(Path.GetTempPath(),"acnh-v2-"+Guid.NewGuid().ToString("N"));
        try{
            var usb=new BinaryUsb{EnableWrites=true,EnableFreeze=true,EnableFreezeV2=true,DropV2CommitAck=true};
            var transport=new Sbp2SwitchTransport(usb,true,true,true);
            await transport.ConnectAsync();
            Assert.That(transport.Negotiated!.Value.Capabilities.HasFlag(Sbp2Capability.FreezeMapV2),Is.True);
            var store=new SysBot.ACNH.Adapter.OrderCheckpointStore(Path.Combine(root,"orders"));
            var devices=new SysBot.ACNH.Adapter.DeviceLifecycleCoordinator(Path.Combine(root,"device"));
            var journal=new SysBot.ACNH.Adapter.FreezeMapV2CommitJournal(Path.Combine(root,"journal"),store);
            var key=new SysBot.ACNH.Adapter.Sbp2FreezeDeviceKey(new(1,2),3,5,6).ToString();
            var order=store.Create("full-map",key);
            var installer=new SysBot.ACNH.Adapter.NativeFreezeMapV2Installer(transport,store,journal);
            using(var lease=devices.Open("switch","full-map")){
                byte[] map=Enumerable.Range(0,344064).Select(i=>(byte)(i*13)).ToArray();
                Assert.ThrowsAsync<Sbp2FreezeOutcomeUnknownException>(async()=>await installer.InstallAsync(lease,order,4096,map));
                Assert.That(store.Load(order.OrderId)!.Checkpoint,Is.EqualTo(SysBot.ACNH.Adapter.DeliveryCheckpoint.MutationInFlight));
                Assert.That(usb.V2Stages,Is.EqualTo(84));Assert.That(usb.V2Commits,Is.EqualTo(1));
                Assert.That(transport.Connected,Is.False);
            }
            usb.DropV2CommitAck=false;await transport.ConnectAsync();
            using(var lease=devices.Open("switch","full-map")){
                var record=await installer.ReconcileAsync(lease);
                Assert.That(record.Checkpoint,Is.EqualTo(SysBot.ACNH.Adapter.DeliveryCheckpoint.MutationConfirmed));
                Assert.That(usb.V2Commits,Is.EqualTo(1));Assert.That(usb.V2Stages,Is.EqualTo(84));Assert.That(usb.V2Statuses,Is.EqualTo(1));
                var verifier=new SysBot.ACNH.Adapter.FreezeWorkerVerifier(transport);
                var deviceKey=SysBot.ACNH.Adapter.Sbp2FreezeDeviceKey.Parse(key);
                Assert.ThrowsAsync<TimeoutException>(async()=>await verifier.WaitForVerifiedGenerationAsync(lease,deviceKey,2,344064,TimeSpan.FromMilliseconds(100)));
                usb.V2WorkerVerified=true;
                var m=await verifier.WaitForVerifiedGenerationAsync(lease,deviceKey,2,344064,TimeSpan.FromSeconds(2));
                Assert.That(m.CurrentGenerationVerified,Is.True);
                Assert.That(m.VerifyCalls,Is.EqualTo(84));
            }
            transport.Disconnect();
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Test] public async Task FreezeV2RequiresSeparateOptInAndCapability()
    {
        var usb=new BinaryUsb{EnableWrites=true,EnableFreeze=true,EnableFreezeV2=true};
        var t=new Sbp2SwitchTransport(usb,true,true);await t.ConnectAsync();
        var q=new Sbp2FreezeMapV2Request(Sbp2FreezeMapV2Operation.Status,new(new(1,2),3,1,new(4,5),4096,5,6),0,default);
        int requests=usb.Requests;
        Assert.ThrowsAsync<InvalidOperationException>(async()=>await t.FreezeMapV2Async(q));
        Assert.That(usb.Requests,Is.EqualTo(requests));t.Disconnect();
        usb.EnableFreezeV2=false;
        var t2=new Sbp2SwitchTransport(usb,true,true,true);await t2.ConnectAsync();requests=usb.Requests;
        Assert.ThrowsAsync<NotSupportedException>(async()=>await t2.FreezeMapV2Async(q));
        Assert.That(usb.Requests,Is.EqualTo(requests));t2.Disconnect();
    }

    [Test]
    public async Task AcnhNativeTransportVerifiedWriteAndNoReplay()
    {
        string root=Path.Combine(Path.GetTempPath(),"acnh-native-"+Guid.NewGuid().ToString("N"));
        try{
            var usb=new BinaryUsb{EnableWrites=true,EnableHid=true,EnableFreeze=true,EnableFreezeV2=true,EnableScreenshot=true,EnableAcnhIdentity=true};
            var store=new SysBot.ACNH.Adapter.OrderCheckpointStore(Path.Combine(root,"orders"));
            var key=new SysBot.ACNH.Adapter.Sbp2FreezeDeviceKey(new(1,2),3,1,SysBot.ACNH.Adapter.Sbp2AcnhReadSession.AcnhTitle);
            var order=store.Create("native",key.ToString());
            using var lease=new SysBot.ACNH.Adapter.DeviceLifecycleCoordinator(Path.Combine(root,"devices")).Open("switch","native");
            var identity=new Sbp2DeviceIdentity(1,key.Title,2,4096,8192,string.Concat(Enumerable.Repeat("AB",32)));
            await using var native=await SysBot.ACNH.Adapter.AcnhNativeTransport.OpenUsbAsync(usb,lease,store,identity);
            Assert.That(await native.ReadHeapAsync(100,4),Is.EqualTo(new byte[]{0,1,2,3}));
            var result=await native.WriteVerifiedAsync(order,new[]{new Sbp2WriteItem(8192,new byte[]{1,2})});
            Assert.That(result.Checkpoint,Is.EqualTo(SysBot.ACNH.Adapter.DeliveryCheckpoint.MutationConfirmed));
            Assert.That(usb.WriteOperations,Is.EqualTo(1));
            Assert.ThrowsAsync<InvalidOperationException>(async()=>await native.ClickAsync(order,Sbp2Buttons.A));
            Assert.That(usb.HidOperations,Is.Zero);Assert.That(usb.IsOpen,Is.False);
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Test]
    public async Task AcnhNativeTransportHidIntentBeforeSequence()
    {
        string root=Path.Combine(Path.GetTempPath(),"acnh-hid-"+Guid.NewGuid().ToString("N"));
        try{
            var usb=new BinaryUsb{EnableWrites=true,EnableHid=true,EnableFreeze=true,EnableFreezeV2=true,EnableScreenshot=true,EnableAcnhIdentity=true};
            var store=new SysBot.ACNH.Adapter.OrderCheckpointStore(Path.Combine(root,"orders"));
            var key=new SysBot.ACNH.Adapter.Sbp2FreezeDeviceKey(new(1,2),3,1,SysBot.ACNH.Adapter.Sbp2AcnhReadSession.AcnhTitle);
            var order=store.Create("hid",key.ToString());
            using var lease=new SysBot.ACNH.Adapter.DeviceLifecycleCoordinator(Path.Combine(root,"devices")).Open("switch","hid");
            var identity=new Sbp2DeviceIdentity(1,key.Title,2,4096,8192,string.Concat(Enumerable.Repeat("AB",32)));
            await using var native=await SysBot.ACNH.Adapter.AcnhNativeTransport.OpenUsbAsync(usb,lease,store,identity);
            usb.DropHidAck=true;
            Assert.ThrowsAsync<Sbp2HidOutcomeUnknownException>(async()=>await native.ClickAsync(order,Sbp2Buttons.A));
            Assert.That(store.Load("hid")!.Checkpoint,Is.EqualTo(SysBot.ACNH.Adapter.DeliveryCheckpoint.MutationInFlight));
            Assert.That(usb.HidOperations,Is.EqualTo(1));Assert.That(usb.IsOpen,Is.False);
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AcnhNativeTransportMultiStepPlan(bool dropHid)
    {
        string root=Path.Combine(Path.GetTempPath(),"native-plan-"+Guid.NewGuid().ToString("N"));
        try{
            var usb=new BinaryUsb{EnableWrites=true,EnableHid=true,EnableFreeze=true,EnableFreezeV2=true,EnableScreenshot=true,EnableAcnhIdentity=true,DropHidAck=dropHid};
            var store=new SysBot.ACNH.Adapter.OrderCheckpointStore(Path.Combine(root,"orders"));
            var key=new SysBot.ACNH.Adapter.Sbp2FreezeDeviceKey(new(1,2),3,1,SysBot.ACNH.Adapter.Sbp2AcnhReadSession.AcnhTitle);
            var order=store.Create("plan",key.ToString());
            using var lease=new SysBot.ACNH.Adapter.DeviceLifecycleCoordinator(Path.Combine(root,"devices")).Open("switch","plan");
            var identity=new Sbp2DeviceIdentity(1,key.Title,2,4096,8192,string.Concat(Enumerable.Repeat("AB",32)));
            await using var native=await SysBot.ACNH.Adapter.AcnhNativeTransport.OpenUsbAsync(usb,lease,store,identity);
            var journal=new SysBot.ACNH.Adapter.NativeOrderExecutionJournal(Path.Combine(root,"journal"));
            var plan=new SysBot.ACNH.Adapter.NativeOrderExecutionPlan(new[]{
                SysBot.ACNH.Adapter.NativeOrderStep.Write(new[]{new Sbp2WriteItem(8192,new byte[]{1,2})}),
                SysBot.ACNH.Adapter.NativeOrderStep.Hid(new[]{new Sbp2ControllerStep(50,new(Sbp2Buttons.A))}),
                SysBot.ACNH.Adapter.NativeOrderStep.AssertHeap(100,new byte[]{0,1,2,3})});
            if(dropHid){
                Assert.ThrowsAsync<Sbp2HidOutcomeUnknownException>(async()=>await native.ExecutePlanAsync(order,plan,journal));
                var pending=store.Load("plan")!;
                Assert.That(pending.Checkpoint,Is.EqualTo(SysBot.ACNH.Adapter.DeliveryCheckpoint.MutationInFlight));
                var status=journal.Inspect(pending);Assert.That(status.Confirmed,Is.EqualTo(1));Assert.That(status.UncertainStep,Is.EqualTo(1));Assert.That(status.Complete,Is.False);
                Assert.That(usb.AcnhReadOperations,Is.Zero);
                usb.DropHidAck=false;
                await using var reopened=await SysBot.ACNH.Adapter.AcnhNativeTransport.OpenUsbAsync(usb,lease,store,identity);
                Assert.ThrowsAsync<InvalidOperationException>(async()=>await reopened.ExecutePlanAsync(order,plan,journal));
                Assert.That(usb.HidOperations,Is.EqualTo(1));
            }else{
                var done=await native.ExecutePlanAsync(order,plan,journal);
                Assert.That(done.Checkpoint,Is.EqualTo(SysBot.ACNH.Adapter.DeliveryCheckpoint.MutationConfirmed));
                var status=journal.Inspect(done);Assert.That(status.Confirmed,Is.EqualTo(3));Assert.That(status.Complete,Is.True);
                Assert.That(usb.HidOperations,Is.EqualTo(2));Assert.That(usb.AcnhReadOperations,Is.EqualTo(1));
            }
            Assert.That(usb.WriteOperations,Is.EqualTo(1));
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AcnhNativeTransportAirportOwnsPauseUntilDestination(bool dropHid)
    {
        string root=Path.Combine(Path.GetTempPath(),"native-airport-"+Guid.NewGuid().ToString("N"));
        try{
            var usb=new BinaryUsb{EnableWrites=true,EnableHid=true,EnableFreeze=true,EnableFreezeV2=true,EnableScreenshot=true,EnableAcnhIdentity=true,AirportProbe=true,DropHidAck=dropHid};
            var store=new SysBot.ACNH.Adapter.OrderCheckpointStore(Path.Combine(root,"orders"));
            var key=new SysBot.ACNH.Adapter.Sbp2FreezeDeviceKey(new(1,2),3,1,SysBot.ACNH.Adapter.Sbp2AcnhReadSession.AcnhTitle);
            var order=store.Create("airport",key.ToString());
            using var lease=new SysBot.ACNH.Adapter.DeviceLifecycleCoordinator(Path.Combine(root,"devices")).Open("switch","airport");
            var identity=new Sbp2DeviceIdentity(1,key.Title,2,4096,8192,string.Concat(Enumerable.Repeat("AB",32)));
            await using var native=await SysBot.ACNH.Adapter.AcnhNativeTransport.OpenUsbAsync(usb,lease,store,identity);
            byte[] outside=new byte[16],inside=new byte[16];outside[0]=1;inside[0]=2;outside[12]=inside[12]=7;
            var motion=new[]{new Sbp2ControllerStep(400,new(Sbp2Buttons.None,20000,20000)),new Sbp2ControllerStep(600,default)};
            if(dropHid){
                Assert.ThrowsAsync<Sbp2HidOutcomeUnknownException>(async()=>await native.EnterAirportAsync(order,new long[]{16,24},new[]{inside},new[]{outside},motion,_=>false));
                Assert.That(store.Load("airport")!.Freeze.State,Is.EqualTo(SysBot.ACNH.Adapter.FreezeLeaseState.OwnedPaused));
                Assert.That(usb.FreezeOperations,Is.EqualTo(1));Assert.That(usb.HidOperations,Is.EqualTo(1));
            }else{
                var result=await native.EnterAirportAsync(order,new long[]{16,24},new[]{inside},new[]{outside},motion,_=>false);
                Assert.That(result.Ready,Is.True);Assert.That(result.Record.Freeze.State,Is.EqualTo(SysBot.ACNH.Adapter.FreezeLeaseState.Released));
                Assert.That(result.Record.Checkpoint,Is.EqualTo(SysBot.ACNH.Adapter.DeliveryCheckpoint.MutationInFlight));
                Assert.That(usb.FreezeOperations,Is.EqualTo(2));Assert.That(usb.HidOperations,Is.EqualTo(2));
            }
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
