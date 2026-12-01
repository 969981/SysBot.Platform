using NUnit.Framework;
using SysBot.ACNH.Adapter;
using System.Text;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class DodoSessionVerifierTests
{
    [TestCase("")]
    [TestCase("ABCD")]
    [TestCase("ABCDE1")]
    [TestCase("ab123")]
    [TestCase("AB 12")]
    public void RejectsInvalidCode(string value)=>Assert.That(DodoSessionVerifier.IsValidCode(value),Is.False);
    private static DodoSessionVerifier Create(byte[][] flags,string[] codes,string[]? identities=null)
    {
        var f=new Queue<byte[]>(flags);var c=new Queue<string>(codes);
        var i=new Queue<string>(identities??new[]{"device","device","device"});
        return new(_=>Task.FromResult<string?>(i.Dequeue()),_=>Task.FromResult(f.Dequeue()),_=>Task.FromResult(Encoding.ASCII.GetBytes(c.Dequeue())));
    }
    [Test]
    public async Task StableActiveMatchingCodeIsVerified()
    {
        var v=Create(new[]{new byte[]{1},new byte[]{1},new byte[]{1}},new[]{"AB123","AB123"});
        Assert.That((await v.VerifyAsync("device","AB123")).Verified,Is.True);
    }
    [Test]
    public async Task ChangedCodeIsNotVerified()
    {
        var v=Create(new[]{new byte[]{1},new byte[]{1},new byte[]{1}},new[]{"AB123","CD456"});
        Assert.That((await v.VerifyAsync("device","AB123")).Code,Is.EqualTo(DodoCodeEvidence.Changed));
    }
    [Test]
    public async Task InactiveDoesNotReadStaleCode()
    {
        var v=Create(new[]{new byte[]{0},new byte[]{0},new byte[]{0}},Array.Empty<string>());
        Assert.That((await v.VerifyAsync("device","AB123")).Session,Is.EqualTo(SessionObservation.Inactive));
    }
    [Test]
    public async Task IdentityChangeDiscardsEvidence()
    {
        var v=Create(new[]{new byte[]{1}},new[]{"AB123"},new[]{"device","other"});
        Assert.That((await v.VerifyAsync("device","AB123")).Device,Is.EqualTo(DeviceObservation.IdentityMismatch));
    }
    [Test]
    public async Task OnlineFlagChangesDuringRead()
    {
        var v=Create(new[]{new byte[]{1},new byte[]{1},new byte[]{0}},new[]{"AB123","AB123"});
        Assert.That((await v.VerifyAsync("device","AB123")).Session,Is.EqualTo(SessionObservation.Unknown));
    }
    [Test]
    public async Task MissingExpectedCodeCannotVerify()
    {
        var v=Create(new[]{new byte[]{1},new byte[]{1},new byte[]{1}},new[]{"AB123","AB123"});
        Assert.That((await v.VerifyAsync("device",null)).Verified,Is.False);
    }
    [Test]
    public async Task DiscoverStableCodeWithoutExpectedValueDoesNotExposeSecretInDiagnostics()
    {
        var v=Create(new[]{new byte[]{1},new byte[]{1},new byte[]{1}},new[]{"AB123","AB123"});
        var result=await v.DiscoverAsync("device");
        Assert.That(result.Available,Is.True);
        Assert.That(result.Evidence.Code,Is.EqualTo(DodoCodeEvidence.Stable));
        Assert.That(result.Evidence.Verified,Is.False);
        Assert.That(result.ToString(),Does.Not.Contain("AB123"));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(result),Does.Not.Contain("AB123"));
    }
    [TestCase("AB123","CD456",DodoCodeEvidence.Changed)]
    [TestCase("ab123","ab123",DodoCodeEvidence.Invalid)]
    public async Task UnstableOrInvalidDiscoveryUnavailable(string first,string second,DodoCodeEvidence expected)
    {
        var v=Create(new[]{new byte[]{1},new byte[]{1},new byte[]{1}},new[]{first,second});
        var result=await v.DiscoverAsync("device");
        Assert.That(result.Available,Is.False);Assert.That(result.Evidence.Code,Is.EqualTo(expected));
    }
    [Test]
    public async Task WrongStableCodeCannotVerify()
    {
        var v=Create(new[]{new byte[]{1},new byte[]{1},new byte[]{1}},new[]{"CD456","CD456"});
        Assert.That((await v.VerifyAsync("device","AB123")).Code,Is.EqualTo(DodoCodeEvidence.Mismatch));
    }
}
