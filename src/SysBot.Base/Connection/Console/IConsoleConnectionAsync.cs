using System.Threading;
using System.Threading.Tasks;

namespace SysBot.Base;

/// <summary>
/// Bare minimum methods required to interact with a <see cref="IConsoleConnection"/> in an asynchronous manner.
/// </summary>
public interface IConsoleConnectionAsync : IConsoleConnection
{
#if ACNH_LEGACY
    Task<byte[]> PixelPeek(CancellationToken token) =>
        this is ISwitchConnectionAsync sw ? sw.PixelPeek(token) :
        Task.FromException<byte[]>(new System.NotSupportedException("This connection does not provide screenshots."));
#else
    Task<byte[]> PixelPeek(CancellationToken token);
#endif

    Task<byte[]> ReadBytesAsync(uint offset, int length, CancellationToken token);

#if ACNH_LEGACY
    Task<int> SendAsync(byte[] buffer, CancellationToken token);
#else
    ValueTask<int> SendAsync(byte[] buffer, CancellationToken token);
#endif

    Task WriteBytesAsync(byte[] data, uint offset, CancellationToken token);
}
