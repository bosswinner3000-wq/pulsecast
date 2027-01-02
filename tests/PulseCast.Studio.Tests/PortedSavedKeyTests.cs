using System.Windows.Controls;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

/// <summary>Saved-key regressions, driven through the window's own controls.</summary>
[Collection("WPF")]
public class PortedSavedKeyTests
{
    private const string Secret = "ported-dummy-key";
    private const string AlsoSecret = "ported-second-dummy-key";
    private const string Broken = "{ not-json";

    private static string Primary => StreamKeyStore.FilePath(StreamKeySlot.Primary);
    private static string Also => StreamKeyStore.FilePath(StreamKeySlot.Also);
    private static string Config => ConfigurationService.ConfigFilePath;

    private static void SavePrefs(bool also = false) => ConfigurationService.Save(new StreamPreferences
    {
        FirstRunCompleted = true,
        SaveKeyForReuse = true,
        SaveAlsoKeyForReuse = also,
        AlsoSendTo = also ? OutputDestination.YouTube : DualOutput.Off
    });

    private static void Corrupt(string path) => File.WriteAllBytes(path, "corrupt"u8.ToArray());

    private static void Store(StreamKeySlot slot, string key) => Assert.True(StreamKeyStore.TrySave(slot, key, out _));

    private static (ViewModels.ShellViewModel, MainWindow) Open(Rig rig, bool app = false)
    {
        var vm = rig.Open(app: app);
        var w = new MainWindow(vm);
        vm.IsAdvancedOpen = true;
        Layout(w);
        return (vm, w);
    }

    private static CheckBox AlsoToggle(MainWindow w) => w.AlsoDetails.Children.OfType<CheckBox>().Single();

    private static void Remember(MainWindow w)
    {
        w.KeyBox.Password = Secret;
        w.RememberKeyBox.IsChecked = true;
        Rig.Pump();
        Assert.True(File.Exists(Primary));
    }

    [Fact]
    public void Toggles_AreOffByDefault_AndKeysStayMasked() => Run(rig =>
    {
        var (_, w) = Open(rig);
        Assert.False(w.RememberKeyBox.IsChecked);
        Assert.False(AlsoToggle(w).IsChecked);
        Assert.IsType<PasswordBox>(w.KeyBox);
        Assert.IsType<PasswordBox>(w.AlsoKeyBox);
        w.KeyBox.Password = Secret;
        Assert.False(File.Exists(Primary));
        w.Close();
    });

    [Fact]
    public void Enabling_EncryptsTheKey_AndDisablingDeletesIt() => Run(rig =>
    {
        var (_, w) = Open(rig);
        Remember(w);
        Assert.DoesNotContain(Secret, File.ReadAllText(Primary), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, File.ReadAllText(Config), StringComparison.Ordinal);
        w.RememberKeyBox.IsChecked = false;
        Rig.Pump();
        Assert.False(File.Exists(Primary));
        w.Close();
    });

    [Fact]
    public void ClearingTheKey_DeletesTheSavedBlob() => Run(rig =>
    {
        var (_, w) = Open(rig);
        Remember(w);
        w.KeyBox.Password = string.Empty;
        Rig.Pump();
        Assert.False(File.Exists(Primary));
        w.Close();
    });

    [Fact]
    public void NextLaunch_RestoresTheKeyAndToggle() => Run(rig =>
    {
        var (vm, w) = Open(rig);
        Remember(w);
        Close(vm, w);

        var (again, next) = Open(rig);
        Assert.True(next.RememberKeyBox.IsChecked);
        Assert.Equal(Secret, next.KeyBox.Password);
        Assert.DoesNotContain(Secret, again.Status, StringComparison.Ordinal);
        // The checkbox alone states reuse, so the label never contradicts it.
        Assert.Equal("Stream key", again.KeyLabel);
        next.Close();
    });

    [Fact]
    public void SecondDestination_EncryptsAndDeletesItsOwnKey() => Run(rig =>
    {
        var (vm, w) = Open(rig);
        vm.AlsoSendTo = OutputDestination.YouTube;
        Layout(w);
        Assert.Equal(System.Windows.Visibility.Visible, w.AlsoDetails.Visibility);
        w.AlsoKeyBox.Password = AlsoSecret;
        AlsoToggle(w).IsChecked = true;
        Rig.Pump();
        Assert.True(File.Exists(Also));
        Assert.False(File.Exists(Primary));
        Assert.DoesNotContain(AlsoSecret, File.ReadAllText(Also), StringComparison.Ordinal);
        AlsoToggle(w).IsChecked = false;
        Rig.Pump();
        Assert.False(File.Exists(Also));
        w.Close();
    });

    [Fact]
    public void CorruptKey_AsksForTheKeyAgain() => Run(rig =>
    {
        SavePrefs();
        Corrupt(Primary);
        var (vm, w) = Open(rig);
        Assert.Equal(string.Empty, w.KeyBox.Password);
        Assert.Contains("could not be restored", vm.Status, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("corrupt", vm.Status, StringComparison.OrdinalIgnoreCase);
        w.Close();
    });

    [Fact]
    public void FailedPrimaryRestore_StillRestoresTheSecondKey() => Run(rig =>
    {
        SavePrefs(also: true);
        Corrupt(Primary);
        Store(StreamKeySlot.Also, AlsoSecret);
        var (vm, w) = Open(rig);
        Assert.Equal(string.Empty, w.KeyBox.Password);
        Assert.Equal(AlsoSecret, w.AlsoKeyBox.Password);
        Assert.Contains("could not be restored", vm.Status, StringComparison.OrdinalIgnoreCase);
        w.Close();
    });

    [Fact]
    public void UnreadableSettings_KeepTheKeyWhenItIsEdited() => Run(rig =>
    {
        SavePrefs();
        Store(StreamKeySlot.Primary, Secret);
        File.WriteAllText(Config, Broken);
        var (vm, w) = Open(rig);
        Assert.True(w.RememberKeyBox.IsChecked);
        Assert.Equal(Secret, w.KeyBox.Password);
        Assert.Contains("Saved stream keys were kept", vm.Status, StringComparison.OrdinalIgnoreCase);

        w.KeyBox.Password = Secret + "-edit";
        Rig.Pump();
        Assert.True(File.Exists(Primary));
        StreamKeyStore.Protector = new WindowsDpapiSecretProtector();
        var loaded = StreamKeyStore.TryLoad(StreamKeySlot.Primary);
        Assert.True(loaded.Found);
        Assert.True(loaded.Key is Secret or Secret + "-edit", "The saved key must survive unreadable settings.");
        w.Close();
    });

    // PR #20: a second launch used to find reuse off in rewritten defaults and delete both keys.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnreadableSettings_FinishOrSkipGuide_KeepsKeysAcrossTwoLaunches(bool finish) => Run(rig =>
    {
        SavePrefs(also: true);
        Store(StreamKeySlot.Primary, Secret);
        Store(StreamKeySlot.Also, AlsoSecret);
        File.WriteAllText(Config, Broken);

        var (first, w) = Open(rig, app: true);
        Assert.True(first.Guide.IsOpen);
        if (finish) for (var i = 0; i < 3; i++) w.GuideView.NextButton.Command.Execute(null);
        else w.GuideView.SkipButton.Command.Execute(null);
        Rig.Pump();
        Assert.False(first.Guide.IsOpen);
        Assert.Equal(Secret, w.KeyBox.Password);
        Assert.Equal(AlsoSecret, w.AlsoKeyBox.Password);
        Assert.Equal(Broken, File.ReadAllText(Config));
        Close(first, w);
        Assert.True(File.Exists(Primary) && File.Exists(Also));

        var (second, next) = Open(rig, app: true);
        second.Guide.Skip.Execute(null);
        Layout(next);
        Assert.True(next.RememberKeyBox.IsChecked);
        Assert.True(AlsoToggle(next).IsChecked);
        Assert.Equal(Secret, next.KeyBox.Password);
        Assert.Equal(AlsoSecret, next.AlsoKeyBox.Password);
        Assert.True(File.Exists(Primary) && File.Exists(Also));
        Assert.Equal(Broken, File.ReadAllText(Config));
        next.Close();
    });

    [Fact]
    public void FailedReSave_KeepsThePreviousKey() => Run(rig =>
    {
        var (vm, w) = Open(rig);
        Remember(w);
        var previous = File.ReadAllBytes(Primary);
        StreamKeyStore.Protector = new FailingProtector();
        w.KeyBox.Password = Secret + "-next";
        Rig.Pump();
        Assert.Equal(previous, File.ReadAllBytes(Primary));
        StreamKeyStore.Protector = new WindowsDpapiSecretProtector();
        var loaded = StreamKeyStore.TryLoad(StreamKeySlot.Primary);
        Assert.True(loaded.Found);
        Assert.Equal(Secret, loaded.Key);
        Assert.DoesNotContain(Secret, vm.Status, StringComparison.Ordinal);
        Assert.Contains("will come back next time", vm.Status, StringComparison.Ordinal);
        w.Close();
    });

    [Fact]
    public void FailedFirstSave_DoesNotPromiseAPreviousKey() => Run(rig =>
    {
        var (vm, w) = Open(rig);
        StreamKeyStore.Protector = new FailingProtector();
        w.KeyBox.Password = Secret;
        w.RememberKeyBox.IsChecked = true;
        Rig.Pump();
        Assert.Contains("not saved", vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("will come back", vm.Status, StringComparison.Ordinal);
        w.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothRestoreFailures_AreReportedTogether(bool unreadable) => Run(rig =>
    {
        SavePrefs(also: true);
        if (unreadable) File.WriteAllText(Config, Broken);
        Corrupt(Primary);
        Corrupt(Also);
        var vm = rig.Open();
        Assert.Contains("Saved stream key could not be restored", vm.Status, StringComparison.Ordinal);
        Assert.Contains("Saved also-send-to key could not be restored", vm.Status, StringComparison.Ordinal);
        if (unreadable) Assert.Contains("Could not read preferences", vm.Status, StringComparison.Ordinal);
    });

    private sealed class FailingProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext) => throw new InvalidOperationException("protect failed");
        public byte[] Unprotect(byte[] protectedBytes) => new WindowsDpapiSecretProtector().Unprotect(protectedBytes);
    }
}
