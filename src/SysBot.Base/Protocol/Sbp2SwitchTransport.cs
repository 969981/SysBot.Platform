using System.Buffers;
using System.Collections.Generic;
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using SysBot.Base;

namespace SysBot.Base.Protocol;

/// <summary>Explicit binary read-only connection. One transaction at a time,
/// close on ambiguous framing or timeout. USB firmware restart may be required.</summary>
public sealed class Sbp2SwitchTransport : ISwitchTransport
{
    private readonly SemaphoreSlim gate=new(1,1);
    private readonly SemaphoreSlim admission=new(16,16);
    // Only Exchange under gate accesses these exact-size buffers.
    private readonly byte[] requestHeader=new byte[Sbp2FrameCodec.HeaderSize];
    private readonly byte[] replyHeader=new byte[Sbp2FrameCodec.HeaderSize];
    private readonly IPAddress? ip;
    private readonly int port;
    private readonly bool allowWrites,allowFreeze;
    private readonly IUsbEndpointChannel? usb;
    private TcpClient? tcp;
    private NetworkStream? stream;
    private volatile Sbp2ClientSession? session;
    private volatile bool connected;
    private readonly TimeSpan timeout=TimeSpan.FromSeconds(5);
    public BotbaseCapabilities Capabilities { get; }
    public bool Connected=>connected;
    public Sbp2Negotiation? Negotiated=>connected?session?.Negotiated:null;
    public Sbp2SwitchTransport(SwitchConnectionConfig config,BotbaseProfile profile):this(config,profile,false){}
    public Sbp2SwitchTransport(SwitchConnectionConfig config,BotbaseProfile profile,bool allowWrites):this(config,profile,allowWrites,false){}
    public Sbp2SwitchTransport(SwitchConnectionConfig config,BotbaseProfile profile,bool allowWrites,bool allowFreeze)
    {
        if(allowFreeze&&!allowWrites)throw new ArgumentException("Freeze requires explicit binary write permission.");
        this.allowWrites=allowWrites;this.allowFreeze=allowFreeze;
        ArgumentNullException.ThrowIfNull(config);
        Capabilities=new(profile);
        if(!Capabilities.IsBinary || Capabilities.IsTcp!=config.UseCRLF)throw new ArgumentException("Explicit matching binary profile required.");
        port=config.Port;
        if(port<1 || port>65535 || (!Capabilities.IsTcp && port==65535))throw new ArgumentOutOfRangeException(nameof(config));
        if(Capabilities.IsTcp)
        {
            if(!IPAddress.TryParse(config.IP,out var parsed) || parsed.AddressFamily!=AddressFamily.InterNetwork ||
               parsed.Equals(IPAddress.Any) || parsed.Equals(IPAddress.Broadcast))throw new ArgumentException("Explicit IPv4 address required.");
            ip=parsed;
        }
        else usb=new LibUsbEndpointChannel(port);
    }
    public Sbp2SwitchTransport(IUsbEndpointChannel endpoint):this(endpoint,false){}
    public Sbp2SwitchTransport(IUsbEndpointChannel endpoint,bool allowWrites):this(endpoint,allowWrites,false){}
    public Sbp2SwitchTransport(IUsbEndpointChannel endpoint,bool allowWrites,bool allowFreeze)
    {
        if(allowFreeze&&!allowWrites)throw new ArgumentException("Freeze requires explicit binary write permission.");
        this.allowWrites=allowWrites;this.allowFreeze=allowFreeze;
        usb=endpoint??throw new ArgumentNullException(nameof(endpoint));
        Capabilities=new(BotbaseProfile.PlatformUsb2);
    }
    public void Connect()=>ConnectAsync().GetAwaiter().GetResult();
    public async Task ConnectAsync(CancellationToken token=default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if(connected)return;
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(timeout);
            if(usb is not null) await Task.Run(usb.Open,deadline.Token).ConfigureAwait(false);
            else
            {
                tcp=new TcpClient(AddressFamily.InterNetwork){NoDelay=true};
                await tcp.ConnectAsync(ip!,port,deadline.Token).ConfigureAwait(false);stream=tcp.GetStream();
            }
            session=new();
            var header=session.BeginHello(Sbp2PayloadCodec.ReadCapabilities|Sbp2Capability.DeviceIdentity|Sbp2Capability.Metrics|Sbp2Capability.DualTransport|Sbp2Capability.RuntimeMetrics|Sbp2Capability.Screenshot|(allowWrites?(Sbp2Capability.WriteAck|Sbp2Capability.WriteReadback|Sbp2Capability.HidControl|Sbp2Capability.HidSequence):0)|(allowFreeze?(Sbp2Capability.FreezeOwnership|Sbp2Capability.FreezeMapV2):0),Sbp2FrameCodec.MaxPayload,out var payload);
            await Exchange(header,payload,deadline.Token).ConfigureAwait(false);
            connected=session.Active;
            if(!connected)throw new IOException("SBP/2 handshake failed.");
        }
        catch { CloseCore();throw; }
        finally {gate.Release();}
    }
    public void Disconnect()
    {
        gate.Wait();
        try {CloseCore();}
        finally {gate.Release();}
    }
    private void CloseCore()
    {
        connected=false;session?.Close();session=null;
        try {stream?.Dispose();tcp?.Dispose();}
        finally {stream=null;tcp=null;usb?.Close();}
    }
    private async Task<byte[]> Exchange(Sbp2Header header,byte[] payload,CancellationToken token)
    {
        byte[] request=requestHeader;
        if(!Sbp2FrameCodec.TryEncode(header,request))throw new InvalidDataException("Invalid request header.");
        byte[] responseHeader=replyHeader;
        byte[] body;
        Sbp2Header reply;
        if(usb is not null)
        {
            (reply,body)=await Task.Run(()=>
            {
                long start=Stopwatch.GetTimestamp();
                int Remaining()
                {
                    token.ThrowIfCancellationRequested();
                    int ms=(int)(timeout-Stopwatch.GetElapsedTime(start)).TotalMilliseconds;
                    if(ms<=0)throw new TimeoutException("USB binary deadline.");
                    return ms;
                }
                void Write(byte[] data)
                {
                    if(data.Length!=0 && usb.Write(data,Remaining())!=data.Length)throw new IOException("Short USB binary write.");
                }
                void Read(byte[] data)
                {
                    int pos=0;
                    while(pos<data.Length)
                    {
                        int count=Math.Min(16*1024,data.Length-pos);
                        int n=usb.Read(data,pos,count,Remaining());
                        if(n<=0 || n>count)throw new IOException("Short USB binary read.");
                        pos+=n;
                    }
                }
                Write(request);Write(payload);Read(responseHeader);
                var h=ValidateReply(header,responseHeader);
                var b=new byte[checked((int)h.PayloadLength)];Read(b);Remaining();return (h,b);
            },token).ConfigureAwait(false);
        }
        else
        {
            var channel=stream??throw new IOException("TCP binary channel closed.");
            // Coalesce header and small bounded request into one TCP write.
            // USB preserves separate endpoint transfers and exact lengths.
            int length=request.Length+payload.Length;
            byte[] packet=ArrayPool<byte>.Shared.Rent(length);
            try {
                request.CopyTo(packet,0);payload.CopyTo(packet,request.Length);
                await channel.WriteAsync(packet.AsMemory(0,length),token).ConfigureAwait(false);
            }
            finally {ArrayPool<byte>.Shared.Return(packet,clearArray:true);}
            await channel.ReadExactlyAsync(responseHeader,token).ConfigureAwait(false);
            reply=ValidateReply(header,responseHeader);
            body=new byte[checked((int)reply.PayloadLength)];
            await channel.ReadExactlyAsync(body,token).ConfigureAwait(false);
        }
        token.ThrowIfCancellationRequested();
        var status=session!.Accept(reply,body);
        if(status!=Sbp2Status.Ok)throw new Sbp2CommandException(status);
        return body;
    }
    private Sbp2Header ValidateReply(Sbp2Header request,byte[] header)
    {
        var reply=Sbp2FrameCodec.Decode(header);
        uint limit=session!.Active?session.Negotiated.MaxPayload:16u;
        if(request.Command==(ushort)Sbp2Command.CaptureScreenshot)limit=Math.Min(limit,(uint)Sbp2ScreenshotCodec.MaxPayload);
        uint freezeLimit=(Sbp2Command)request.Command switch
        {
            Sbp2Command.FreezeIdentity or Sbp2Command.GetFreezeReadback=>48u,
            Sbp2Command.FreezeOwnership=>56u,
            Sbp2Command.FreezeMapV2=>96u,
            _=>0u
        };
        if(freezeLimit!=0)limit=Math.Min(limit,freezeLimit);
        if(!Sbp2FrameCodec.Matches(request,reply) || reply.PayloadLength>limit)
            throw new InvalidDataException("Unmatched or oversized SBP/2 response.");
        return reply;
    }
    // The session object itself is the local connection-generation token,
    // independent of a remote epoch which may repeat after a firmware reboot.
    private sealed record RequestContext(Sbp2ClientSession Owner,Sbp2Command Command,byte[] Payload,bool Metadata,bool Write=false,int Count=0,bool Verify=false,bool Hid=false,Action<byte[]>? FreezeValidate=null,bool FreezeMutation=false);
    private Sbp2ClientSession CaptureOwner()
    {
        var owner=session;
        if(!connected || owner is null)throw new IOException("SBP/2 not connected.");
        return owner;
    }
    public async Task<byte[]> ReadAsync(Sbp2Command command,byte[] payload,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if(payload.Length>8+Sbp2PayloadCodec.MaxBatch*(8+8*Sbp2PayloadCodec.MaxJumps))
            throw new ArgumentOutOfRangeException(nameof(payload));
        token.ThrowIfCancellationRequested();
        var owner=CaptureOwner();
        if(!admission.Wait(0))throw new InvalidOperationException("SBP/2 local request queue full.");
        try {return await ExecuteAsync(new(owner,command,(byte[])payload.Clone(),false),token).ConfigureAwait(false);}
        finally {admission.Release();}
    }
    public async Task<byte[]> MetadataAsync(Sbp2Command command,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var owner=CaptureOwner();
        if(!admission.Wait(0))throw new InvalidOperationException("SBP/2 local request queue full.");
        try {return await ExecuteAsync(new(owner,command,Array.Empty<byte>(),true),token).ConfigureAwait(false);}
        finally {admission.Release();}
    }
    public async Task<Sbp2WriteAcknowledgement> WriteAcknowledgedAsync(Sbp2DeviceIdentity expected,IReadOnlyList<Sbp2WriteItem> items,bool verify=true,CancellationToken token=default)
    {
        if(!allowWrites)throw new InvalidOperationException("Binary mutation is not enabled.");
        token.ThrowIfCancellationRequested();
        var owner=CaptureOwner();
        if(!admission.Wait(0))throw new InvalidOperationException("SBP/2 local request queue full.");
        try {
            byte[] payload=Sbp2WriteCodec.Encode(expected,items,verify);
            int count=checked((int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(76)));
            var command=count==1?Sbp2Command.WriteMemory:Sbp2Command.WriteBatch;
            var response=await ExecuteAsync(new(owner,command,payload,false,true,count,verify),token).ConfigureAwait(false);
            return Sbp2WriteCodec.Decode(response,count,verify);
        }
        finally {admission.Release();}
    }
    public async Task<Sbp2ControllerResult> ControllerAsync(Sbp2ControllerOperation operation,Sbp2ControllerState state=default,CancellationToken token=default)
    {
        if(!allowWrites)throw new InvalidOperationException("Binary mutation is not enabled.");
        token.ThrowIfCancellationRequested();
        var owner=CaptureOwner();
        if(!admission.Wait(0))throw new InvalidOperationException("SBP/2 local request queue full.");
        try {
            var payload=Sbp2HidCodec.Encode(operation,state);
            return Sbp2HidCodec.Decode(await ExecuteAsync(new(owner,Sbp2Command.HidControl,payload,false,Hid:true),token).ConfigureAwait(false));
        }
        finally {admission.Release();}
    }
    public async Task<byte[]> CaptureScreenAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();var owner=CaptureOwner();
        if(!admission.Wait(0))throw new InvalidOperationException("SBP/2 local request queue full.");
        try{return Sbp2ScreenshotCodec.Decode(await ExecuteAsync(new(owner,Sbp2Command.CaptureScreenshot,Array.Empty<byte>(),false),token).ConfigureAwait(false));}
        finally{admission.Release();}
    }
    public async Task<Sbp2ControllerResult> ControllerSequenceAsync(IReadOnlyList<Sbp2ControllerStep> steps,CancellationToken token=default)
    {
        if(!allowWrites)throw new InvalidOperationException("Binary mutation is not enabled.");
        token.ThrowIfCancellationRequested();var owner=CaptureOwner();
        if(!admission.Wait(0))throw new InvalidOperationException("SBP/2 local request queue full.");
        try{return Sbp2HidCodec.Decode(await ExecuteAsync(new(owner,Sbp2Command.HidSequence,Sbp2HidCodec.EncodeSequence(steps),false,Hid:true),token).ConfigureAwait(false));}
        finally{admission.Release();}
    }
    public Task<Sbp2FreezeIdentity> FreezeIdentityAsync(ulong pid,ulong title,bool bind,CancellationToken token=default)
        =>FreezeAsync(Sbp2Command.FreezeIdentity,()=>Sbp2FreezeReceiptCodec.EncodeIdentity(pid,title,bind),
            b=>Sbp2FreezeReceiptCodec.DecodeIdentity(b,pid,title),bind,token);
    public Task<Sbp2FreezeAck> FreezeOwnershipAsync(Sbp2FreezeRequest request,CancellationToken token=default)
        =>FreezeAsync(Sbp2Command.FreezeOwnership,()=>Sbp2FreezeOwnershipCodec.Encode(request),
            b=>Sbp2FreezeOwnershipCodec.Decode(b,request),request.Operation!=Sbp2FreezeOperation.Observe,token);
    public Task<Sbp2FreezeMapV2Ack> FreezeMapV2Async(Sbp2FreezeMapV2Request request,CancellationToken token=default)
        =>FreezeAsync(Sbp2Command.FreezeMapV2,()=>Sbp2FreezeMapV2Codec.Encode(request),
            b=>Sbp2FreezeMapV2Codec.DecodeAck(b,request),request.Operation!=Sbp2FreezeMapV2Operation.Status,token);
    public Task<Sbp2FreezeReadback> FreezeReadbackAsync(FreezeNonce boot,ulong process,ulong generation,uint expectedBytes,CancellationToken token=default)
    {
        if(expectedBytes==0||expectedBytes>Sbp2FreezeMapV2Codec.MaxBytes)throw new ArgumentOutOfRangeException(nameof(expectedBytes));
        return FreezeAsync(Sbp2Command.GetFreezeReadback,()=>Sbp2FreezeReceiptCodec.EncodeReadback(boot,process,generation),
            b=>Sbp2FreezeReceiptCodec.DecodeReadback(b,boot,process,generation,expectedBytes),false,token);
    }
    private async Task<T> FreezeAsync<T>(Sbp2Command command,Func<byte[]> encode,Func<byte[],T> decode,bool mutation,CancellationToken token)
    {
        if(!allowFreeze||!allowWrites)throw new InvalidOperationException("Native Freeze is not explicitly enabled.");
        token.ThrowIfCancellationRequested();var owner=CaptureOwner();
        if(!admission.Wait(0))throw new InvalidOperationException("SBP/2 local request queue full.");
        try{
            T result=default!;
            await ExecuteAsync(new(owner,command,encode(),false,FreezeValidate:b=>result=decode(b),FreezeMutation:mutation),token).ConfigureAwait(false);
            return result;
        }
        finally{admission.Release();}
    }
    private async Task<byte[]> ExecuteAsync(RequestContext request,CancellationToken token)
    {
        // The same deadline covers the queue and transfer. Cancellation
        // before Begin sends nothing and must not fault another request.
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        await gate.WaitAsync(deadline.Token).ConfigureAwait(false);
        try
        {
            if(!connected || !ReferenceEquals(session,request.Owner) || !request.Owner.Active)
                throw new IOException("Request belongs to a closed SBP/2 connection generation.");
            deadline.Token.ThrowIfCancellationRequested();
            Sbp2Header header;
            try
            {
                header=request.FreezeValidate is not null?request.Owner.BeginFreeze(request.Command,request.Payload):request.Command==Sbp2Command.CaptureScreenshot?request.Owner.BeginScreenshot():request.Command==Sbp2Command.HidSequence?request.Owner.BeginHidSequence(request.Payload):request.Hid?request.Owner.BeginHid(request.Payload):request.Write?request.Owner.BeginWrite(request.Command,request.Payload):request.Metadata?request.Owner.BeginMetadata(request.Command):
                    request.Owner.BeginRead(request.Command,request.Payload);
            }
            catch when(request.Owner.Faulted){CloseCore();throw;}
            try {
                var response=await Exchange(header,request.Payload,deadline.Token).ConfigureAwait(false);
                if(request.Write)Sbp2WriteCodec.Decode(response,request.Count,request.Verify);
                if(request.Hid)Sbp2HidCodec.Decode(response);
                request.FreezeValidate?.Invoke(response);
                return response;
            }
            catch(Sbp2CommandException ex) when(request.Owner.Active && (!(request.Write||request.Hid||request.FreezeMutation) && (request.FreezeValidate is null || ex.Status!=Sbp2Status.OutcomeUnknown) ||
                ex.Status is Sbp2Status.UnsupportedCommand or Sbp2Status.InvalidArgument or Sbp2Status.InternalError)){throw;}
            catch(Exception ex) when(request.FreezeMutation)
            {
                try{CloseCore();}catch{}
                throw new Sbp2FreezeOutcomeUnknownException(header.RequestId,header.SessionEpoch,ex);
            }
            catch(Exception ex) when(request.Hid)
            {
                try {CloseCore();} catch { }
                throw new Sbp2HidOutcomeUnknownException(header.RequestId,header.SessionEpoch,ex);
            }
            catch(Exception ex) when(request.Write)
            {
                try {CloseCore();} catch { /* Preserve unknown outcome on cleanup failure. */ }
                throw new Sbp2WriteOutcomeUnknownException(header.RequestId,header.SessionEpoch,ex);
            }
            catch {CloseCore();throw;}
        }
        finally {gate.Release();}
    }
    public Task SendAsync(byte[] command,bool allowMutation,CancellationToken token)=>throw new NotSupportedException("Binary writes not implemented.");
    public Task<byte[]> QueryAsync(byte[] command,bool allowMutation,CancellationToken token)=>throw new NotSupportedException("Use typed SBP/2 read commands; metadata is pending.");
    public Task<byte[]> QueryBytesAsync(byte[] command,int expectedBytes,CancellationToken token)=>throw new NotSupportedException("Use typed SBP/2 read commands.");
}
public sealed class Sbp2CommandException(Sbp2Status status):IOException($"SBP/2 command failed: {status}.")
{
    public Sbp2Status Status { get; }=status;
}
