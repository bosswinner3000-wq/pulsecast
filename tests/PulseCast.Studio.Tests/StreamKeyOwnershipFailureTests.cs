using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class StreamKeyOwnershipFailureTests
{
    private const string Key = "ownership-dummy-key";
    private const StreamKeySlot Primary = StreamKeySlot.Primary;
    private static string Blob => StreamKeyStore.FilePath(Primary);
    private static string Binding => Path.Combine(StreamKeyStore.StorageDirectory, StreamKeyBinding.FileName(Primary));

    [Fact]
    public void FailedDelete_KeepsTheOlderKeysDestination() => Run(rig =>
    {
        ConfigurationService.Save(new StreamPreferences
        {
            FirstRunCompleted = true,
            Destination = OutputDestination.Twitch,
            Platform = StreamingPlatform.Twitch,
            ServerUrl = OutputDestination.SuggestedServerUrl(OutputDestination.Twitch)!,
            SaveKeyForReuse = true
        });
        Assert.True(StreamKeyStore.TrySave(Primary, Key, out _));
        var vm = rig.Open(developer: false);
        using (new FileStream(Blob, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            vm.StreamKey = string.Empty;
            vm.Destination = OutputDestination.YouTube;
            vm.OpenSettings.Execute(null);
            vm.CloseSettings.Execute(null);
        }

        Assert.Equal(OutputDestination.Twitch, ConfigurationService.Load().Destination);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LockedKeyWithStaleBinding_KeepsItsLaunchDestination(bool stillLocked) => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.StreamKey = Key;
        vm.RememberKey = true;
        // An earlier version rewrites the key and leaves the binding behind.
        Assert.True(StreamKeyStore.TrySave(Primary, "rewritten-dummy-key", out _));

        var locked = new FileStream(Blob, FileMode.Open, FileAccess.Read, FileShare.None);
        try
        {
            var again = rig.Open(developer: false);
            if (!stillLocked) locked.Dispose();
            again.Destination = OutputDestination.YouTube;
            again.OpenSettings.Execute(null);
            again.CloseSettings.Execute(null);
        }
        finally { locked.Dispose(); }

        var next = rig.Open(developer: false);
        Assert.Equal(stillLocked ? OutputDestination.Twitch : OutputDestination.YouTube, next.Destination);
        Assert.Equal(stillLocked ? "rewritten-dummy-key" : string.Empty, next.StreamKey);
    });

    [Fact]
    public void LockedKey_KeepsItsValidBinding() => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.StreamKey = Key;
        vm.RememberKey = true;
        vm.Destination = OutputDestination.YouTube;
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);

        ViewModels.ShellViewModel again;
        using (new FileStream(Blob, FileMode.Open, FileAccess.Read, FileShare.None)) again = rig.Open(developer: false);
        again.Destination = OutputDestination.CustomRtmp;
        again.OpenSettings.Execute(null);
        again.CloseSettings.Execute(null);
        Assert.Equal(OutputDestination.Twitch, StreamKeyBinding.Read(Primary)?.Destination);
    });

    [Fact]
    public void LocalHttpWhipKey_StaysWithItsServer() => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.Destination = OutputDestination.CustomWhip;
        vm.ServerUrl = "http://localhost:8080/whip";
        vm.StreamKey = Key;
        vm.RememberKey = true;
        vm.SettleServer(Primary);
        vm.ServerUrl = "https://other.example.com/whip";
        Assert.Equal(string.Empty, vm.StreamKey);
        Assert.Equal("http://localhost:8080/whip", StreamKeyBinding.Read(Primary)?.ServerUrl);
        vm.ServerUrl = "http://localhost:8080/whip";
        Assert.Equal(Key, vm.StreamKey);
    });

    [Fact]
    public void SetAsideCustomKey_NamesOnlyTheHost() => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.Destination = OutputDestination.CustomRtmp;
        vm.ServerUrl = "rtmps://someone:hidden@ingest.example.com:4443/private-path?token=abc";
        vm.StreamKey = Key;
        vm.RememberKey = true;
        vm.Destination = OutputDestination.YouTube;
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);

        var status = rig.Open(developer: false).Status;
        Assert.Contains("ingest.example.com:4443", status);
        foreach (var hidden in new[] { "someone", "hidden", "private-path", "token", Key }) Assert.DoesNotContain(hidden, status);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void FailedReplacement_KeepsUnknownOwnershipUnknown(int attempts) => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.StreamKey = Key;
        vm.RememberKey = true;
        vm.Destination = OutputDestination.YouTube;
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
        File.WriteAllText(Binding, "garbage");

        var again = rig.Open(developer: false);
        Directory.CreateDirectory(Blob + ".tmp");
        for (var i = 0; i < attempts; i++) again.StreamKey = "replacement-dummy-" + i;
        Directory.Delete(Blob + ".tmp");

        Assert.False(StreamKeyBinding.TryRead(Primary, out _));
        var next = rig.Open(developer: false);
        Assert.Equal(string.Empty, next.StreamKey);

        next.StreamKey = "replacement-dummy-ok";
        Assert.Equal("replacement-dummy-ok", rig.Open(developer: false).StreamKey);
    });
}
