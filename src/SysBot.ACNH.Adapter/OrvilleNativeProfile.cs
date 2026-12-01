using System.Security.Cryptography;
using System.Text.Json;
using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

public sealed record OrvilleScreenEvidence(string Boundary,bool VerifiedOnlineRoute);

/// <summary>Explicit opt-in profile, not a shipped ACNH classifier. The caller must
/// validate the exact game build, captured Orville anchors and classifier revision.
/// The classifier receives a fresh, decoded-envelope-validated JPEG from the session.
/// Its semantic assertion remains trusted caller input; never infer menu identity
/// from the loading pixel or elapsed time. Synthetic profiles are host fixtures only.</summary>
public sealed class OrvilleNativeProfile
{
    internal readonly OrvilleNormalStep[] Plan;
    internal readonly long[] CoordinateJumps;
    internal readonly byte[][] OrvilleAnchors,OtherAnchors;
    internal readonly Func<byte[],OrvilleScreenEvidence?> Classify;
    internal readonly AcnhLoadingScreenClassifier Loading;
    internal readonly string BuildId,Fingerprint;
    internal readonly int HoldMs;
    internal readonly uint OnlineOffset,CodeOffset;
    public OrvilleNativeProfile(string buildId,string classifierRevision,int width,int height,
        IEnumerable<long> coordinateJumps,IEnumerable<byte[]> orvilleAnchors,IEnumerable<byte[]> otherAnchors,
        IEnumerable<OrvilleNormalStep> plan,Func<byte[],OrvilleScreenEvidence?> classify,
        uint onlineOffset,uint codeOffset,int holdMs=80)
    {
        ArgumentNullException.ThrowIfNull(buildId);ArgumentNullException.ThrowIfNull(classifierRevision);
        if(buildId.Length!=64||!buildId.All(Uri.IsHexDigit)||buildId.All(c=>c=='0')||
            classifierRevision.Length is <1 or >128||classifierRevision.Any(char.IsControl)||
            holdMs is <1 or >250||onlineOffset==0||codeOffset==0||codeOffset>uint.MaxValue-4||
            ((ulong)onlineOffset>=codeOffset&&(ulong)onlineOffset<((ulong)codeOffset+5)))
            throw new ArgumentException("Invalid explicit native dialogue profile.");
        BuildId=buildId.ToUpperInvariant();HoldMs=holdMs;OnlineOffset=onlineOffset;CodeOffset=codeOffset;
        Loading=new(width,height);CoordinateJumps=SafePointerResolver.Snapshot(coordinateJumps);
        static byte[][] Copy(IEnumerable<byte[]> a){
            ArgumentNullException.ThrowIfNull(a);
            var b=a.Take(33).Select(x=>x is {Length:16}&&x.Take(12).Any(v=>v!=0)?x.ToArray():throw new ArgumentException("Invalid anchor.")).ToArray();
            if(b.Length is <1 or >32)throw new ArgumentException("Invalid anchor count.");
            return b;
        }
        OrvilleAnchors=Copy(orvilleAnchors);OtherAnchors=Copy(otherAnchors);
        if(OrvilleAnchors.Any(a=>OtherAnchors.Any(b=>a.AsSpan().SequenceEqual(b))))throw new ArgumentException("Overlapping anchors.");
        ArgumentNullException.ThrowIfNull(plan);Plan=plan.Take(65).ToArray();Classify=classify??throw new ArgumentNullException(nameof(classify));
        // Include caller's classifier revision and exact profile data in persisted
        // plan identity. Does not authenticate classifier implementation.
        Fingerprint=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            BuildId,classifierRevision,width,height,CoordinateJumps,OrvilleAnchors,OtherAnchors,HoldMs,OnlineOffset,CodeOffset})));
    }
}
