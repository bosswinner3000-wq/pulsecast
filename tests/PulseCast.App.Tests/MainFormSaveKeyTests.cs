using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class MainFormSaveKeyTests : IDisposable
{
    public MainFormSaveKeyTests()
    {
        StreamKeyStore.ResetForTests();
        TryDeleteConfig();
    }

    public void Dispose()
    {
        StreamKeyStore.ResetForTests();
        TryDeleteConfig();
    }

    [Fact]
    public void SaveKeyToggles_AreOffByDefault_AndKeysStayMasked()
    {
        RunSta(() =>
        {
            using var form = CreateForm();
            var save = form.Controls.Find("saveStreamKeyCheckBox", true).FirstOrDefault() as CheckBox;
            var alsoSave = form.Controls.Find("saveAlsoStreamKeyCheckBox", true).FirstOrDefault() as CheckBox;
            var key = form.Controls.Find("streamKeyTextBox", true).FirstOrDefault() as TextBox;
            Assert.NotNull(save);
            Assert.NotNull(alsoSave);
            Assert.NotNull(key);
            Assert.False(save!.Checked);
            Assert.False(alsoSave!.Checked);
            Assert.Equal("Save key for reuse", save.Text);
            Assert.True(key!.UseSystemPasswordChar);
            Assert.False(File.Exists(StreamKeyStore.FilePath(StreamKeySlot.Primary)));
        });
    }

    [Fact]
    public void EnablingSave_PersistsEncryptedKey_AndDisablingDeletesIt()
    {
        const string secret = "mainform-save-key-secret";
        RunSta(() =>
        {
            using var form = CreateForm();
            var save = (CheckBox)form.Controls.Find("saveStreamKeyCheckBox", true)[0];
            var key = (TextBox)form.Controls.Find("streamKeyTextBox", true)[0];
            key.Text = secret;
            save.Checked = true;
            Application.DoEvents();

            var path = StreamKeyStore.FilePath(StreamKeySlot.Primary);
            Assert.True(File.Exists(path));
            var blob = File.ReadAllText(path);
            Assert.DoesNotContain(secret, blob, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, File.ReadAllText(ConfigurationService.ConfigFilePath), StringComparison.Ordinal);

            save.Checked = false;
            Application.DoEvents();
            Assert.False(File.Exists(path));
        });
    }

    [Fact]
    public void ClearingKey_DeletesSavedEncryptedBlob()
    {
        RunSta(() =>
        {
            using var form = CreateForm();
            var save = (CheckBox)form.Controls.Find("saveStreamKeyCheckBox", true)[0];
            var key = (TextBox)form.Controls.Find("streamKeyTextBox", true)[0];
            key.Text = "clear-me-key";
            save.Checked = true;
            Application.DoEvents();
            Assert.True(File.Exists(StreamKeyStore.FilePath(StreamKeySlot.Primary)));

            key.Text = string.Empty;
            Application.DoEvents();
            Assert.False(File.Exists(StreamKeyStore.FilePath(StreamKeySlot.Primary)));
        });
    }

    [Fact]
    public void NextLaunch_RestoresKey_WhenReuseWasEnabled()
    {
        const string secret = "restore-on-launch-key";
        RunSta(() =>
        {
            using (var form = CreateForm())
            {
                var save = (CheckBox)form.Controls.Find("saveStreamKeyCheckBox", true)[0];
                var key = (TextBox)form.Controls.Find("streamKeyTextBox", true)[0];
                key.Text = secret;
                save.Checked = true;
                Application.DoEvents();
            }

            using var relaunched = CreateForm();
            var restoredToggle = (CheckBox)relaunched.Controls.Find("saveStreamKeyCheckBox", true)[0];
            var restoredKey = (TextBox)relaunched.Controls.Find("streamKeyTextBox", true)[0];
            Assert.True(restoredToggle.Checked);
            Assert.Equal(secret, restoredKey.Text);
            Assert.DoesNotContain(secret, relaunched.Controls.Find("activityLabel", true)[0].Text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void AlsoSendTo_SaveKeyToggle_EncryptsSecondDestinationKey()
    {
        const string secret = "also-destination-secret";
        RunSta(() =>
        {
            using var form = CreateForm();
            var alsoBox = (ComboBox)form.Controls.Find("alsoSendToComboBox", true)[0];
            alsoBox.SelectedItem = PulseCast.App.Services.OutputDestination.YouTube;
            Application.DoEvents();

            var save = (CheckBox)form.Controls.Find("saveAlsoStreamKeyCheckBox", true)[0];
            var key = (TextBox)form.Controls.Find("alsoStreamKeyTextBox", true)[0];
            Assert.True(save.Visible);
            key.Text = secret;
            save.Checked = true;
            Application.DoEvents();

            var path = StreamKeyStore.FilePath(StreamKeySlot.Also);
            Assert.True(File.Exists(path));
            Assert.DoesNotContain(secret, File.ReadAllText(path), StringComparison.Ordinal);

            save.Checked = false;
            Application.DoEvents();
            Assert.False(File.Exists(path));
        });
    }

    [Fact]
    public void CorruptSavedKey_DoesNotCrash_AndAsksForKeyAgain()
    {
        ConfigurationService.Save(new PulseCast.App.Models.StreamPreferences
        {
            FirstRunCompleted = true,
            SaveKeyForReuse = true
        });
        File.WriteAllBytes(StreamKeyStore.FilePath(StreamKeySlot.Primary), "corrupt"u8.ToArray());

        RunSta(() =>
        {
            using var form = CreateForm();
            var key = (TextBox)form.Controls.Find("streamKeyTextBox", true)[0];
            var activity = form.Controls.Find("activityLabel", true)[0];
            Assert.Equal(string.Empty, key.Text);
            Assert.Contains("could not be restored", activity.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("corrupt", activity.Text, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void RestoredReuseToggle_KeepsReuseOnLabel_NotNotSaved()
    {
        const string secret = "label-reuse-on-key";
        RunSta(() =>
        {
            using (var form = CreateForm())
            {
                var save = (CheckBox)form.Controls.Find("saveStreamKeyCheckBox", true)[0];
                var key = (TextBox)form.Controls.Find("streamKeyTextBox", true)[0];
                key.Text = secret;
                save.Checked = true;
                Application.DoEvents();
            }

            using var relaunched = CreateForm();
            var label = relaunched.Controls.Find("streamKeyLabel", true).FirstOrDefault() as Label
                        ?? relaunched.Controls.OfType<Label>().FirstOrDefault(l =>
                            l.Text.Contains("STREAM KEY", StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(label);
            Assert.Contains("reuse on", label!.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("not saved", label.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("saved encrypted", label.Text, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void FailedPrimaryRestore_StillRestoresAlsoKey()
    {
        const string alsoSecret = "also-survives-primary-fail";
        ConfigurationService.Save(new PulseCast.App.Models.StreamPreferences
        {
            FirstRunCompleted = true,
            SaveKeyForReuse = true,
            SaveAlsoKeyForReuse = true,
            AlsoSendTo = PulseCast.App.Services.OutputDestination.YouTube
        });
        File.WriteAllBytes(StreamKeyStore.FilePath(StreamKeySlot.Primary), "corrupt"u8.ToArray());
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Also, alsoSecret, out _));

        RunSta(() =>
        {
            using var form = CreateForm();
            var primary = (TextBox)form.Controls.Find("streamKeyTextBox", true)[0];
            var also = (TextBox)form.Controls.Find("alsoStreamKeyTextBox", true)[0];
            var activity = form.Controls.Find("activityLabel", true)[0];
            Assert.Equal(string.Empty, primary.Text);
            Assert.Equal(alsoSecret, also.Text);
            Assert.Contains("could not be restored", activity.Text, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void UnreadablePreferences_KeepSavedEncryptedKey_AcrossPersist()
    {
        const string secret = "keep-after-corrupt-prefs";
        ConfigurationService.Save(new PulseCast.App.Models.StreamPreferences
        {
            FirstRunCompleted = true,
            SaveKeyForReuse = true
        });
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, secret, out _));
        var path = StreamKeyStore.FilePath(StreamKeySlot.Primary);
        Assert.True(File.Exists(path));
        File.WriteAllText(ConfigurationService.ConfigFilePath, "{ not-json");

        RunSta(() =>
        {
            using var form = CreateForm();
            var save = (CheckBox)form.Controls.Find("saveStreamKeyCheckBox", true)[0];
            var key = (TextBox)form.Controls.Find("streamKeyTextBox", true)[0];
            var activity = form.Controls.Find("activityLabel", true)[0];
            Assert.True(save.Checked);
            Assert.Equal(secret, key.Text);
            Assert.Contains("Saved stream keys were kept", activity.Text, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(path));

            // Editing the key box used to call PersistSavedStreamKey and wipe the blob
            // when reuse defaults were off after a failed preferences load.
            key.Text = secret + "-edit";
            Application.DoEvents();
            Assert.True(File.Exists(path));

            StreamKeyStore.Protector = new WindowsDpapiSecretProtector();
            var loaded = StreamKeyStore.TryLoad(StreamKeySlot.Primary);
            Assert.True(loaded.Found);
            Assert.True(
                loaded.Key == secret || loaded.Key == secret + "-edit",
                "Encrypted key blob must survive the unreadable-preferences path.");
        });
    }

    [Fact]
    public void FailedReSave_PreservesPreviouslySavedEncryptedKey()
    {
        const string secret = "keep-after-failed-resave";
        RunSta(() =>
        {
            using var form = CreateForm();
            var save = (CheckBox)form.Controls.Find("saveStreamKeyCheckBox", true)[0];
            var key = (TextBox)form.Controls.Find("streamKeyTextBox", true)[0];
            key.Text = secret;
            save.Checked = true;
            Application.DoEvents();

            var path = StreamKeyStore.FilePath(StreamKeySlot.Primary);
            Assert.True(File.Exists(path));
            var previousBlob = File.ReadAllBytes(path);

            StreamKeyStore.Protector = new FailingProtectProtector();
            key.Text = secret + "-next";
            Application.DoEvents();

            Assert.True(File.Exists(path));
            Assert.Equal(previousBlob, File.ReadAllBytes(path));

            StreamKeyStore.Protector = new WindowsDpapiSecretProtector();
            var loaded = StreamKeyStore.TryLoad(StreamKeySlot.Primary);
            Assert.True(loaded.Found);
            Assert.Equal(secret, loaded.Key);
            Assert.DoesNotContain(secret, form.Controls.Find("activityLabel", true)[0].Text, StringComparison.Ordinal);
        });
    }

    private sealed class FailingProtectProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext)
            => throw new InvalidOperationException("protect failed");

        public byte[] Unprotect(byte[] protectedBytes)
            => new WindowsDpapiSecretProtector().Unprotect(protectedBytes);
    }

    private static MainForm CreateForm()
    {
        Application.EnableVisualStyles();
        var form = new MainForm
        {
            SuppressFirstRunGuide = true,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-4000, -4000)
        };
        form.Show();
        form.PerformLayout();
        Application.DoEvents();
        return form;
    }

    private static void RunSta(Action action)
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                threadFault = ex;
            }
            finally
            {
                done.Set();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "STA save-key test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    private static void TryDeleteConfig()
    {
        try
        {
            var configPath = ConfigurationService.ConfigFilePath;
            if (File.Exists(configPath)) File.Delete(configPath);
            if (File.Exists(configPath + ".tmp")) File.Delete(configPath + ".tmp");
        }
        catch
        {
            // best effort
        }
    }
}
