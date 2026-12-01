using System;
using System.IO;

namespace SysBot.Base.Protocol;

/// <summary>Single-owner, single-flight protocol state. A transport must close on Faulted.</summary>
public sealed class Sbp2ClientSession
{
    private Sbp2Header? pending;
    private uint last, expectedBytes, requestedLimit;
    private Sbp2Capability requested;
    public uint Epoch { get; private set; }
    public Sbp2Negotiation Negotiated { get; private set; }
    public bool Faulted { get; private set; }
    public bool Active=>Epoch!=0 && !Faulted;
    public bool InFlight=>pending.HasValue;
    public void Close(){Faulted=true;Epoch=0;Negotiated=default;pending=null;}
    private Sbp2Header Begin(Sbp2Command command,uint size,uint expected)
    {
        if(Faulted || pending.HasValue)throw new InvalidOperationException("Session closed or request in flight.");
        if(last==uint.MaxValue){Close();throw new InvalidOperationException("Request ID exhausted; reconnect.");}
        var h=new Sbp2Header(0,++last,(ushort)command,0,size,Epoch);pending=h;expectedBytes=expected;return h;
    }
    public Sbp2Header BeginHello(Sbp2Capability capabilities,uint limit,out byte[] payload)
    {
        if(Active || Faulted || InFlight)throw new InvalidOperationException("Hello requires a fresh connection.");
        payload=Sbp2PayloadCodec.EncodeHello(capabilities,limit);requested=capabilities;requestedLimit=limit;
        return Begin(Sbp2Command.Hello,8,16);
    }
    public Sbp2Header BeginRead(Sbp2Command command,ReadOnlySpan<byte> payload)
    {
        if(!Active)throw new InvalidOperationException("Handshake required.");
        Sbp2Capability cap=command switch
        {
            Sbp2Command.ReadMain or Sbp2Command.ReadHeap or Sbp2Command.ReadAbsolute=>Sbp2Capability.ReadMemory,
            Sbp2Command.ReadBatch=>Sbp2Capability.ReadBatch,
            Sbp2Command.ReadPointer or Sbp2Command.ReadPointerBatch=>Sbp2Capability.ReadPointer,
            _=>throw new NotSupportedException("Not a read command.")
        };
        if((Negotiated.Capabilities&cap)==0)throw new NotSupportedException("Capability not negotiated.");
        if(!Sbp2PayloadCodec.TryReadSize(command,payload,Negotiated.MaxPayload,out uint bytes,out bool reuse))
            throw new ArgumentException("Invalid payload.");
        if(reuse && (Negotiated.Capabilities&Sbp2Capability.PointerPrefixReuse)==0)throw new NotSupportedException("Prefix reuse not negotiated.");
        return Begin(command,(uint)payload.Length,bytes);
    }
    public Sbp2Header BeginMetadata(Sbp2Command command)
    {
        if(!Active)throw new InvalidOperationException("Handshake required.");
        var (cap,size)=command switch
        {
            Sbp2Command.GetDeviceIdentity=>(Sbp2Capability.DeviceIdentity,72u),
            Sbp2Command.GetPerformanceMetrics=>(Sbp2Capability.Metrics,120u),
            Sbp2Command.GetRuntimeMetrics=>(Sbp2Capability.RuntimeMetrics,144u),
            _=>throw new NotSupportedException("Not a metadata command.")
        };
        if((Negotiated.Capabilities&cap)==0 || Negotiated.MaxPayload<size)throw new NotSupportedException("Metadata capability not negotiated.");
        return Begin(command,0,size);
    }
    public Sbp2Header BeginScreenshot()
    {
        if(!Active)throw new InvalidOperationException("Handshake required.");
        if((Negotiated.Capabilities&Sbp2Capability.Screenshot)==0||Negotiated.MaxPayload<Sbp2ScreenshotCodec.MaxPayload)
            throw new NotSupportedException("Screenshot capability not negotiated.");
        return Begin(Sbp2Command.CaptureScreenshot,0,0);
    }
    public Sbp2Header BeginHidSequence(ReadOnlySpan<byte> payload)
    {
        if(!Active)throw new InvalidOperationException("Handshake required.");
        if((Negotiated.Capabilities&(Sbp2Capability.HidControl|Sbp2Capability.HidSequence))!=(Sbp2Capability.HidControl|Sbp2Capability.HidSequence))
            throw new NotSupportedException("HID sequence not negotiated.");
        if(payload.Length>Negotiated.MaxPayload||!Sbp2HidCodec.ValidateSequence(payload))throw new ArgumentException("Invalid HID sequence.");
        return Begin(Sbp2Command.HidSequence,(uint)payload.Length,4);
    }
    public Sbp2Header BeginHid(ReadOnlySpan<byte> payload)
    {
        if(!Active)throw new InvalidOperationException("Handshake required.");
        if((Negotiated.Capabilities&Sbp2Capability.HidControl)==0||Negotiated.MaxPayload<24)
            throw new NotSupportedException("HID capability not negotiated.");
        if(!Sbp2HidCodec.Validate(payload))throw new ArgumentException("Invalid HID payload.");
        return Begin(Sbp2Command.HidControl,24,4);
    }
    public Sbp2Header BeginWrite(Sbp2Command command,ReadOnlySpan<byte> payload)
    {
        if(!Active)throw new InvalidOperationException("Handshake required.");
        if((Negotiated.Capabilities&Sbp2Capability.WriteAck)==0 || (Negotiated.Capabilities&Sbp2Capability.DeviceIdentity)==0)
            throw new NotSupportedException("Write ACK capability not negotiated.");
        if(!Sbp2WriteCodec.TryValidate(command,payload,Negotiated.MaxPayload,out int count,out bool verify))
            throw new ArgumentException("Invalid write payload.");
        if(verify && (Negotiated.Capabilities&Sbp2Capability.WriteReadback)==0)throw new NotSupportedException("Write readback not negotiated.");
        return Begin(command,(uint)payload.Length,(uint)(8+4*count));
    }
    internal Sbp2Header BeginFreeze(Sbp2Command command,ReadOnlySpan<byte> payload)
    {
        if(!Active)throw new InvalidOperationException("Handshake required.");
        var (required,expected)=command switch
        {
            Sbp2Command.FreezeIdentity=>(Sbp2Capability.FreezeOwnership,48u),
            Sbp2Command.FreezeOwnership=>(Sbp2Capability.FreezeOwnership,56u),
            Sbp2Command.FreezeMapV2=>(Sbp2Capability.FreezeOwnership|Sbp2Capability.FreezeMapV2,96u),
            Sbp2Command.GetFreezeReadback=>(Sbp2Capability.FreezeOwnership|Sbp2Capability.FreezeMapV2,48u),
            _=>throw new NotSupportedException("Not a freeze command.")
        };
        required|=Sbp2Capability.DeviceIdentity|Sbp2Capability.WriteAck;
        if((Negotiated.Capabilities&required)!=required||Negotiated.MaxPayload<expected||payload.Length>Negotiated.MaxPayload)
            throw new NotSupportedException("Freeze capability not negotiated.");
        // Only typed transport methods supply validated, privately owned payloads.
        return Begin(command,(uint)payload.Length,expected);
    }
    public Sbp2Header BeginCapabilities()
    {
        if(!Active)throw new InvalidOperationException("Handshake required.");
        return Begin(Sbp2Command.GetCapabilities,0,16);
    }
    public Sbp2Status Accept(Sbp2Header response,ReadOnlySpan<byte> payload)
    {
        try
        {
            if(Faulted || pending is not Sbp2Header req || !Sbp2FrameCodec.Matches(req,response) || response.PayloadLength!=payload.Length)
                throw new InvalidDataException("Unmatched SBP/2 response.");
            pending=null;
            var status=(Sbp2Status)response.Status;
            if(status!=Sbp2Status.Ok)
            {
                if(req.Command==(ushort)Sbp2Command.Hello || status==Sbp2Status.InvalidSession)Close();
                return status;
            }
            if(req.Command==(ushort)Sbp2Command.CaptureScreenshot)Sbp2ScreenshotCodec.Validate(payload);
            else if(payload.Length!=expectedBytes)throw new InvalidDataException("Unexpected response payload length.");
            if(req.Command==(ushort)Sbp2Command.Hello)
            {
                var value=Sbp2PayloadCodec.DecodeNegotiation(payload);
                if(value.MaxPayload>requestedLimit || (value.Capabilities&~requested)!=0)
                    throw new InvalidDataException("Server selected unrequested capabilities or limit.");
                Negotiated=value;Epoch=response.SessionEpoch;
            }
            else if(req.Command==(ushort)Sbp2Command.GetCapabilities && Sbp2PayloadCodec.DecodeNegotiation(payload)!=Negotiated)
                throw new InvalidDataException("Capabilities changed inside a session.");
            return status;
        }
        catch { Close();throw; }
    }
}
