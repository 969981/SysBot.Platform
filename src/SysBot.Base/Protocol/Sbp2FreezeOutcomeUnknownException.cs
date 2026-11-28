using System;
using System.IO;
namespace SysBot.Base.Protocol;
public sealed class Sbp2FreezeOutcomeUnknownException(uint requestId,uint sessionEpoch,Exception inner)
    :IOException("Freeze outcome unknown; reconnect and observe before any further mutation.",inner)
{
    public uint RequestId{get;}=requestId;
    public uint SessionEpoch{get;}=sessionEpoch;
}
