using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using NUnit.Framework;
using SysBot.Base;
using static SysBot.Base.SwitchOffsetTypeUtil;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class UsbBinaryCompatibilityTests
{
    private sealed class LegacySubclass(IUsbEndpointChannel endpoint) : SwitchUSB(1, endpoint)
    {
        public byte[] LegacyRead(ulong offset, int length) => Read(Main, offset, length);
        public byte[] LegacyReadMulti(IReadOnlyDictionary<ulong, int> ranges) => ReadMulti(Main, ranges);
        public void LegacyWrite(ReadOnlySpan<byte> data, ulong offset) => Write(Main, data, offset);
        public byte[] CancellableRead(ulong offset, int length, CancellationToken token) => Read(Main, offset, length, token);
    }

    private static readonly IReadOnlyDictionary<ulong, int> Ranges = new Dictionary<ulong, int>
    {
        [0x10] = 1, [0x20] = 1
    };

    [Test]
    public void OriginalAndCancellableClrSignaturesRemainProtected()
    {
        var signatures = new (string name, Type returnType, Type[] parameters)[]
        {
            ("Read", typeof(byte[]), [typeof(ICommandBuilder), typeof(ulong), typeof(int)]),
            ("ReadMulti", typeof(byte[]), [typeof(ICommandBuilder), typeof(IReadOnlyDictionary<ulong, int>)]),
            ("Write", typeof(void), [typeof(ICommandBuilder), typeof(ReadOnlySpan<byte>), typeof(ulong)])
        };
        foreach (var (name, returnType, parameters) in signatures)
        {
            foreach (var types in new[] { parameters, (Type[])[.. parameters, typeof(CancellationToken)] })
            {
                var method = typeof(SwitchUSB).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    binder: null, types: types, modifiers: null);
                Assert.That(method, Is.Not.Null, name);
                Assert.That(method!.IsFamily, Is.True, name);
                Assert.That(method.ReturnType, Is.EqualTo(returnType), name);
            }
        }
    }

    [Test]
    public void LegacyCallsUseValidatedSharedEngine()
    {
        var read = Encoding.ASCII.GetString(Main.Peek(0x10, 2, false));
        var multi = Encoding.ASCII.GetString(Main.PeekMulti(Ranges, false));
        var write = Encoding.ASCII.GetString(Main.Poke(0x10, new byte[] { 9 }, false));
        var endpoint = new FakeUsbEndpoint
        {
            Respond = cmd => cmd == read || cmd == multi ? new byte[] { 1, 2 }
                : cmd == write ? null : throw new InvalidDataException("Unexpected command")
        };
        var usb = new LegacySubclass(endpoint);
        usb.Connect();
        try
        {
            Assert.That(usb.LegacyRead(0x10, 2), Is.EqualTo(new byte[] { 1, 2 }));
            Assert.That(usb.LegacyReadMulti(Ranges), Is.EqualTo(new byte[] { 1, 2 }));
            usb.LegacyWrite(new byte[] { 9 }, 0x10);
            Assert.That(endpoint.Commands, Is.EqualTo(new[] { read, multi, write }));
            Assert.That(usb.Connected, Is.True);
        }
        finally { usb.Disconnect(); }
    }

    [Test]
    public void LegacyReadFailureStillQuarantinesConnection()
    {
        var endpoint = new FakeUsbEndpoint { Respond = _ => new byte[] { 1 } };
        var usb = new LegacySubclass(endpoint);
        usb.Connect();
        Assert.Catch<Exception>(() => usb.LegacyRead(0x10, 2));
        Assert.That(usb.Connected, Is.False);
        Assert.That(endpoint.IsOpen, Is.False);
        Assert.That(endpoint.Commands.Count, Is.EqualTo(1));
    }

    [Test]
    public void ExplicitCancellationStillSendsNothing()
    {
        var endpoint = new FakeUsbEndpoint();
        var usb = new LegacySubclass(endpoint);
        usb.Connect();
        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.Catch<OperationCanceledException>(() => usb.CancellableRead(0x10, 2, cts.Token));
            Assert.That(endpoint.Commands, Is.Empty);
            Assert.That(usb.Connected, Is.True);
        }
        finally { usb.Disconnect(); }
    }
}
