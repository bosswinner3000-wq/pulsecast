using System.Windows;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Validation;
using PulseCast.Studio.ViewModels;
using Xunit;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class PolishTests
{
    private static void Run(Action<Rig> test) => Sta.Run(() =>
    {
        using var rig = new Rig();
        test(rig);
    });

    [Fact]
    public void DeveloperOptions_AreHiddenByDefault() => Run(rig =>
    {
        Assert.False(new SessionHost { Post = _ => { }, PickSource = () => Task.FromResult(rig.NextPick) }.DeveloperOptions);
        var vm = rig.Open(developer: false);
        Assert.DoesNotContain(OutputDestination.LocalTest, vm.Destinations);
        Assert.DoesNotContain(OutputDestination.LocalTest, vm.AlsoDestinations);
        Assert.Contains(OutputDestination.CustomRtmp, vm.Destinations);
        Assert.Equal(OutputDestination.Twitch, vm.Destination);
        Assert.Equal(OutputDestination.SuggestedServerUrl(OutputDestination.Twitch), vm.ServerUrl);

        var w = new MainWindow(vm);
        Rig.Pump();
        Assert.Equal(Visibility.Collapsed, w.DeveloperInput.Visibility);
        Assert.Equal(Visibility.Collapsed, w.DeveloperSecurity.Visibility);
        w.Close();

        var dev = new MainWindow(rig.Open());
        Rig.Pump();
        Assert.Equal(Visibility.Visible, dev.DeveloperInput.Visibility);
        Assert.Equal(Visibility.Visible, dev.DeveloperSecurity.Visibility);
        dev.Close();
    });

    [Fact]
    public void SavedLocalTest_KeepsItsServerAndKey() => Run(rig =>
    {
        ConfigurationService.Save(new StreamPreferences
        {
            FirstRunCompleted = true,
            SaveKeyForReuse = true,
            AlsoSendTo = OutputDestination.LocalTest,
            AlsoServerUrl = "rtmp://localhost:1936/live",
            TlsVerify = false
        });
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, Rig.Key, out _));

        var vm = rig.Open(developer: false);
        Assert.Equal(OutputDestination.CustomRtmp, vm.Destination);
        Assert.Equal("rtmp://localhost/live", vm.ServerUrl);
        Assert.Equal(Rig.Key, vm.StreamKey);
        Assert.Equal(OutputDestination.CustomRtmp, vm.AlsoSendTo);
        Assert.Equal("rtmp://localhost:1936/live", vm.AlsoServerUrl);
        Assert.True(vm.TlsVerify);
    });

    [Theory]
    [InlineData("rtmp://a b/live", OutputProtocol.Rtmp)]
    [InlineData("not an address", OutputProtocol.Rtmp)]
    [InlineData("nonsense", OutputProtocol.Rtmp)]
    [InlineData("ftp://example.com/live", OutputProtocol.Rtmp)]
    [InlineData("rtmp://user@example.com/live", OutputProtocol.Rtmp)]
    [InlineData("rtmp://example.com/live#x", OutputProtocol.Rtmp)]
    [InlineData("", OutputProtocol.Srt)]
    [InlineData("rtmp://example.com", OutputProtocol.Srt)]
    [InlineData("http://example.com/whip", OutputProtocol.Whip)]
    [InlineData("whip://example.com/whip", OutputProtocol.Whip)]
    public void AddressErrors_UsePlainWords(string url, OutputProtocol protocol)
    {
        var error = StreamConfigValidator.ValidateUrl(url, protocol)!;
        var plain = PlainMessages.Describe(error);
        Assert.NotEqual(error, plain);
        Assert.DoesNotContain("URL", plain);
        Assert.Equal("Second destination: " + plain, PlainMessages.Describe("Also send to: " + error));
    }

    [Fact]
    public void EngineMessages_UsePlainWords()
    {
        foreach (var code in new[] { FfmpegExitMessage.Wsaeconnaborted, FfmpegExitMessage.Wsaeconnreset, FfmpegExitMessage.Wsaeconnrefused, 1 })
        {
            var plain = PlainMessages.Describe(FfmpegExitMessage.Describe(code));
            Assert.DoesNotContain("RTMP", plain);
            Assert.DoesNotContain("FFmpeg", plain);
        }

        Assert.Equal(PlainMessages.ReconnectFailed,
            PlainMessages.Describe(FfmpegExitMessage.Describe(FfmpegExitMessage.Wsaeconnreset) + " Republish failed: x"));
        Assert.Equal(PlainMessages.RepairNeeded, PlainMessages.Describe(FfmpegLocator.DescribeMissing(System.IO.Path.GetTempPath())));
        Assert.Equal(PlainMessages.Unexpected, PlainMessages.Describe("InvalidOperationException: Display went away"));
        Assert.Equal("Twitch (Vertical): Failed — " + PlainMessages.CaptureLost,
            PlainMessages.Lane("Twitch (Vertical): Failed — Capture source closed or audio device lost."));
        Assert.Equal(PlainMessages.QualityLowered, PlainMessages.Health(StepDownResult.AppliedFooter));
        Assert.Equal(PlainMessages.Struggled, PlainMessages.Notice("Session health: 2 event(s)."));
        Assert.Equal("Could not save the replay. Try again.", PlainMessages.Command("FFmpeg could not write a playable replay MP4."));
        Assert.Equal(EncoderLabels.FallbackUnavailableHelp, PlainMessages.Describe(EncoderLabels.FallbackUnavailableHelp));
    }

    [Fact]
    public void StatusLine_ShowsPlainValidation() => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.Destination = OutputDestination.CustomRtmp;
        vm.ServerUrl = "example";
        Assert.Equal("Enter the full server address. It should start with rtmp or rtmps.", vm.Status);
    });
}
