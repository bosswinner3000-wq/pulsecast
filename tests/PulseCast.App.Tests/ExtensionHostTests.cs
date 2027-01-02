using System.Reflection;
using PulseCast.App.Capture;
using PulseCast.App.Extensions;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public sealed class ExtensionHostTests : IDisposable
{
    private static readonly byte[] Frame = [10, 20, 30, 255, 40, 50, 60, 255];
    private readonly PreviewFrameSlot _preview = new();
    private readonly ExtensionHost _host;

    public ExtensionHostTests()
    {
        SafeMode.IsActive = false;
        _host = new ExtensionHost(_preview, new Version(1, 2, 0));
    }

    public void Dispose()
    {
        _host.Dispose();
        SafeMode.IsActive = false;
    }

    private static ExtensionDefinition Def(string id, Func<IExtension> create, string min = "1.0.0", string max = "1.9.9") =>
        new(id, new ExtensionCompatibility("Clock", min, max), create);

    private T Load<T>(string id, T extension) where T : IExtension
    {
        Assert.True(_host.TryLoad(Def(id, () => extension), out _));
        return extension;
    }

    [Fact]
    public async Task BuiltInExtension_Loads_AndFollowsServicePrivacy()
    {
        await using var service = new StreamService();
        using var host = ExtensionHost.LoadBuiltIn(service);
        Assert.Contains(BuiltInExtensions.BlackAndWhiteId, host.LoadedIds);
        Assert.Empty(host.Problems);

        Assert.True(host.TryApplyFilter(BuiltInExtensions.BlackAndWhiteId, Frame, 2, 1, out var gray));
        Assert.Equal(gray[0], gray[1]);
        Assert.Equal(gray[0], gray[2]);
        Assert.Equal(255, gray[3]);

        service.PrivacyOff();
        Assert.False(host.TryApplyFilter(BuiltInExtensions.BlackAndWhiteId, Frame, 2, 1, out _));
        service.ReleasePrivacyCover();
        Assert.True(host.TryApplyFilter(BuiltInExtensions.BlackAndWhiteId, Frame, 2, 1, out _));
    }

    [Theory]
    [InlineData("2.0.0", "2.9.9", "needs PulseCast 2.0.0 or newer")]
    [InlineData("0.9.0", "1.0.0", "made for PulseCast 1.0.0 or older")]
    [InlineData("", "", "doesn't say which")]
    public void IncompatibleExtension_IsRefusedWithoutBeingCreated(string min, string max, string expected)
    {
        var created = false;
        Assert.False(_host.TryLoad(Def("clock", () => { created = true; return new FakeFilter(); }, min, max), out var reason));
        Assert.False(created);
        Assert.Contains(expected, reason);
        Assert.Equal(reason, Assert.Single(_host.Problems));
        Assert.Empty(_host.LoadedIds);
    }

    [Fact]
    public async Task SafeMode_LoadsNothing_AndStopsLoadedExtensions()
    {
        Load("f", new FakeFilter());
        SafeMode.IsActive = true;

        Assert.False(_host.TryApplyFilter("f", Frame, 2, 1, out _));
        Assert.False(_host.TryLoad(Def("g", () => throw new InvalidOperationException()), out var reason));
        Assert.Contains("Safe Mode", reason);

        await using var service = new StreamService();
        using var host = ExtensionHost.LoadBuiltIn(service);
        Assert.Empty(host.LoadedIds);
    }

    [Fact]
    public void Duplicates_BadSizes_AndBrokenFactories_AreRefused()
    {
        Load("f", new FakeFilter());
        Assert.False(_host.TryLoad(Def("F", () => new FakeFilter()), out _));
        Assert.False(_host.TryLoad(Def("s", () => new FakeSource { Width = 100_000 }), out _));
        Assert.False(_host.TryLoad(Def("x", () => throw new InvalidOperationException("dummy-secret")), out var reason));
        Assert.DoesNotContain("dummy-secret", reason);
        Assert.Equal(["f"], _host.LoadedIds);
    }

    [Fact]
    public void SourceFilterAndOutput_Work()
    {
        Load("s", new FakeSource());
        Load("f", new FakeFilter());
        var output = Load("o", new FakeOutput());

        Assert.True(_host.TryRenderSource("s", out var pixels, out var w, out var h));
        Assert.Equal((2, 1, 7), (w, h, (int)pixels[0]));
        Assert.True(_host.TryApplyFilter("f", pixels, w, h, out var filtered));
        Assert.Equal(8, filtered[0]);
        Assert.Equal(7, pixels[0]);
        Assert.False(_host.TryApplyFilter("f", pixels, 50, 50, out _));

        _preview.Publish(filtered, w, h);
        Assert.Equal(0, _host.DeliverToOutputs());
        Assert.True(_host.SetOutputEnabled("o", true));
        Assert.Equal(1, _host.DeliverToOutputs());
        Assert.Equal(filtered, output.Held);
        Assert.True(_host.SetOutputEnabled("o", false));
        Assert.Null(output.Held);
    }

    [Fact]
    public void PrivacyOff_ClearsEveryExtension_AndBlocksFrames()
    {
        var source = Load("s", new FakeSource());
        var filter = Load("f", new FakeFilter());
        var output = Load("o", new FakeOutput());
        _host.SetOutputEnabled("o", true);
        _preview.Publish(Frame, 2, 1);
        Assert.Equal(1, _host.DeliverToOutputs());

        _preview.ShowPrivacyCover();

        Assert.Null(output.Held);
        Assert.Equal((1, 1, 1), (source.Clears, filter.Clears, output.Clears));
        Assert.False(_host.TryRenderSource("s", out _, out _, out _));
        Assert.False(_host.TryApplyFilter("f", Frame, 2, 1, out _));
        Assert.Equal(0, _host.DeliverToOutputs());
        Assert.Equal(0, source.Calls + filter.Calls);
    }

    [Fact]
    public void FrameHeldAcrossPrivacyOff_IsDropped()
    {
        var filter = Load("f", new FakeFilter());
        filter.During = () => { _preview.ShowPrivacyCover(); _preview.ClearPrivacyCover(); };
        Assert.False(_host.TryApplyFilter("f", Frame, 2, 1, out var filtered));
        Assert.Empty(filtered);
        Assert.Equal(1, filter.Clears);
    }

    [Fact]
    public async Task PrivacyOff_DoesNotWaitForABusyOutput_AndClearsAfterIt()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var output = Load("o", new FakeOutput());
        var released = false;
        output.During = () => { entered.Set(); released = release.Wait(TimeSpan.FromSeconds(10)); };
        _host.SetOutputEnabled("o", true);
        _preview.Publish(Frame, 2, 1);

        var delivery = Task.Run(_host.DeliverToOutputs);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
        _preview.ShowPrivacyCover();
        Assert.False(delivery.IsCompleted);
        release.Set();

        Assert.Equal(0, await delivery);
        Assert.True(released);
        Assert.Null(output.Held);
    }

    [Fact]
    public void FailingExtension_IsTurnedOffAlone()
    {
        var bad = Load("bad", new FakeOutput { During = () => throw new InvalidOperationException("dummy-secret") });
        var good = Load("good", new FakeOutput());
        _host.SetOutputEnabled("bad", true);
        _host.SetOutputEnabled("good", true);
        _preview.Publish(Frame, 2, 1);

        Assert.Equal(1, _host.DeliverToOutputs());
        Assert.Equal(1, _host.DeliverToOutputs());
        Assert.Equal((1, 2, 1), (bad.Calls, good.Calls, bad.Clears));
        var problem = Assert.Single(_host.Problems);
        Assert.Contains("stopped working", problem);
        Assert.DoesNotContain("dummy-secret", problem);
    }

    [Fact]
    public void Dispose_ClearsAndStopsExtensions()
    {
        var output = Load("o", new FakeOutput());
        _host.SetOutputEnabled("o", true);
        _preview.Publish(Frame, 2, 1);
        _host.DeliverToOutputs();

        _host.Dispose();

        Assert.Null(output.Held);
        Assert.Equal(0, _host.DeliverToOutputs());
    }

    [Fact]
    public void Dispose_WhileAnOutputIsBeingSwitched_StillClearsIt()
    {
        var output = Load("o", new FakeOutput());
        // Another thread disposes while SetOutputEnabled holds the entry's lock.
        output.DuringClear = () =>
        {
            output.DuringClear = null;
            var disposer = new Thread(_host.Dispose);
            disposer.Start();
            disposer.Join();
        };

        _host.SetOutputEnabled("o", false);

        Assert.Equal(2, output.Clears);
    }

    [Fact]
    public void CoverEpoch_ChangesOnlyWhenTheCoverGoesUp()
    {
        _preview.ShowPrivacyCover();
        _preview.ShowPrivacyCover();
        Assert.Equal(1, _preview.CoverEpoch);
        _preview.ClearPrivacyCover();
        Assert.False(_preview.IsPrivacyCoverVisible);
        Assert.Equal(1, _preview.CoverEpoch);
        _preview.ShowPrivacyCover();
        _preview.ResetIdle();
        Assert.False(_preview.IsPrivacyCoverVisible);
        Assert.Equal(2, _preview.CoverEpoch);
    }

    [Fact]
    public void Contracts_AreInternal_AndPassOnlyPixels()
    {
        Type[] contracts = [typeof(IExtension), typeof(IExtensionSource), typeof(IExtensionFilter), typeof(IExtensionOutput)];
        Type[] allowed = [typeof(void), typeof(bool), typeof(int), typeof(Span<byte>), typeof(ReadOnlySpan<byte>)];
        foreach (var contract in contracts)
        {
            Assert.False(contract.IsPublic);
            foreach (var method in contract.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.Contains(method.ReturnType, allowed);
                Assert.All(method.GetParameters(), p => Assert.Contains(p.ParameterType, allowed));
            }
        }
    }

    private abstract class Fake : IExtension
    {
        public Action? During;
        public int Calls;
        public int Clears;
        protected void Enter() { Calls++; During?.Invoke(); }
        public virtual void Clear() => Clears++;
    }

    private sealed class FakeSource : Fake, IExtensionSource
    {
        public int Width { get; init; } = 2;
        public int Height => 1;
        public bool TryRender(Span<byte> bgra) { Enter(); bgra.Fill(7); return true; }
    }

    private sealed class FakeFilter : Fake, IExtensionFilter
    {
        public void Apply(Span<byte> bgra, int width, int height) { Enter(); bgra[0]++; }
    }

    private sealed class FakeOutput : Fake, IExtensionOutput
    {
        public byte[]? Held;
        public void Receive(ReadOnlySpan<byte> bgra, int width, int height) { Enter(); Held = bgra.ToArray(); }
        public Action? DuringClear;
        public override void Clear() { base.Clear(); Held = null; DuringClear?.Invoke(); }
    }
}
