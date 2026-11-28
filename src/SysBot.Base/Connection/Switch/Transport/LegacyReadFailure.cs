using System;
using System.IO;

namespace SysBot.Base;

public enum LegacyReadFailureKind { EmptyResponse, ShortResponse }

/// <summary>Structured diagnostic for a consumed LF-terminated fixed-length read.
/// Preserves the existing InvalidDataException contract. Other failures are not classified here.</summary>
public sealed record LegacyReadFailure(LegacyReadFailureKind Kind,string Command,int ExpectedWireBytes,int ReceivedWireBytes)
{
    private const string Key="SysBot.Base.LegacyReadFailure.v1";
    internal static InvalidDataException CreateShortFrame(string command,int expected,int received,InvalidDataException error)
    {
        error.Data[Key]=new LegacyReadFailure(received==1?LegacyReadFailureKind.EmptyResponse:LegacyReadFailureKind.ShortResponse,command,expected,received);
        return error;
    }
    public static LegacyReadFailure? FromException(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error is InvalidDataException ? error.Data[Key] as LegacyReadFailure : null;
    }
}
