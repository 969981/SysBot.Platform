using NUnit.Framework;
using SysBot.Base;
namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class UsbDedicatedWorkerTests
{
    [Test]
    public async Task DedicatedWorkerSerializesAndUsesOneThread()
    {
        var ids=new HashSet<int>();
        var endpoint=new FakeUsbEndpoint{ReadFragment=1,Respond=_=>new byte[]{1,2},OnRead=()=>ids.Add(Environment.CurrentManagedThreadId)};
        var usb=new SwitchUSBAsync(1,endpoint,true);
        Assert.That(usb.DedicatedIoEnabled,Is.True);
        usb.Connect();
        try{
            var tasks=Enumerable.Range(0,12).Select(_=>usb.ReadBytesMainAsync(0x10,2,default)).ToArray();
            foreach(var bytes in await Task.WhenAll(tasks))Assert.That(bytes,Is.EqualTo(new byte[]{1,2}));
            Assert.That(ids.Count,Is.EqualTo(1));
            Assert.That(endpoint.Commands.Count,Is.EqualTo(12));
        }finally{usb.Disconnect();}
    }
    [Test]
    public async Task QueueIsBoundedAndCanceledJobNeverSends()
    {
        using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();using var canceled=new CancellationTokenSource();
        var endpoint=new FakeUsbEndpoint{Respond=_=>new byte[]{1,2},OnRead=()=>{entered.Set();if(!release.Wait(5000))throw new TimeoutException("test gate");}};
        var usb=new SwitchUSBAsync(1,endpoint,true);usb.Connect();
        var active=usb.ReadBytesMainAsync(0x10,2,default);
        try{
            Assert.That(entered.Wait(5000),Is.True);
            var queued=Enumerable.Range(0,15).Select(_=>usb.ReadBytesMainAsync(0x10,2,canceled.Token)).ToArray();
            Assert.ThrowsAsync<InvalidOperationException>(async()=>await usb.ReadBytesMainAsync(0x10,2,default));
            canceled.Cancel();release.Set();await active;
            foreach(var task in queued)Assert.CatchAsync<OperationCanceledException>(async()=>await task);
            Assert.That(endpoint.Commands.Count,Is.EqualTo(1));
        }finally{release.Set();usb.Disconnect();}
    }
    [Test]
    public async Task FailedSessionRejectsQueuedMutationAndFreshSessionWorks()
    {
        using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();
        var endpoint=new FakeUsbEndpoint{Respond=_=>new byte[]{1,2},OnRead=()=>{
            entered.Set();if(!release.Wait(5000))throw new TimeoutException("test gate");throw new IOException("injected read failure");
        }};
        var usb=new SwitchUSBAsync(1,endpoint,true);usb.Connect();
        var active=usb.ReadBytesMainAsync(0x10,2,default);
        try{
            Assert.That(entered.Wait(5000),Is.True);
            var mutation=usb.WriteBytesMainAsync(new byte[]{9},0x10,default);
            release.Set();
            Assert.ThrowsAsync<IOException>(async()=>await active);
            // Reconnect is explicit. Regardless of scheduling, old mutation must never send.
            endpoint.OnRead=null;usb.Connect();
            Assert.ThrowsAsync<IOException>(async()=>await mutation);
            Assert.That(await usb.ReadBytesMainAsync(0x10,2,default),Is.EqualTo(new byte[]{1,2}));
            Assert.That(endpoint.Commands.Count,Is.EqualTo(2));
            Assert.That(endpoint.Commands.All(x=>x.StartsWith("peekMain ")),Is.True);
        }finally{release.Set();usb.Disconnect();}
    }
    [Test]
    public void ExistingConstructorsRemainThreadPool()
    {
        var usb=new SwitchUSBAsync(1,new FakeUsbEndpoint());
        Assert.That(usb.DedicatedIoEnabled,Is.False);
    }
    [Test]
    public async Task FaultInvalidatesAlreadyQueuedOperations()
    {
        using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();
        var endpoint=new FakeUsbEndpoint{Respond=_=>new byte[]{1,2},OnRead=()=>{entered.Set();if(!release.Wait(5000))throw new TimeoutException("test gate");throw new IOException("injected");}};
        var usb=new SwitchUSBAsync(1,endpoint,true);usb.Connect();
        var active=usb.ReadBytesMainAsync(0x10,2,default);
        try{
            Assert.That(entered.Wait(5000),Is.True);
            var queued=usb.ReadBytesMainAsync(0x10,2,default);
            release.Set();
            Assert.ThrowsAsync<IOException>(async()=>await active);
            Assert.ThrowsAsync<IOException>(async()=>await queued);
            Assert.That(endpoint.Commands.Count,Is.EqualTo(1));
            Assert.That(usb.Connected,Is.False);
        }finally{release.Set();usb.Disconnect();}
        await Task.CompletedTask;
    }
}
