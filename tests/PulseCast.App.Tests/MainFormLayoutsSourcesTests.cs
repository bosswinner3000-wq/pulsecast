using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.1 UI: named layouts + plain sources; no collection manager.</summary>
[Collection("PulseCastConfigFile")]
public class MainFormLayoutsSourcesTests
{
    [Fact]
    public void PreviewHeader_ExposesNamedLayoutSwitcher_WithoutCollectionManager()
    {
        RunSta(() =>
        {
            using var form = ShowForm();

            var layoutBox = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
            Assert.NotNull(layoutBox);
            Assert.Equal(NamedLayoutCatalog.Entries.Count, layoutBox!.Items.Count);
            var labels = layoutBox.Items.Cast<object>().Select(o => o.ToString() ?? string.Empty).ToArray();
            Assert.Contains(labels, s => s.Contains("Screen and camera", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(labels, s => s.Contains("collection", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(labels, s => s.Contains("scene collection", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("Layout", layoutBox.AccessibleName);
            Assert.Contains("collection manager", layoutBox.AccessibleDescription, StringComparison.OrdinalIgnoreCase);

            var honesty = form.Controls.Find("layoutHonestyLabel", true).FirstOrDefault() as Label;
            Assert.NotNull(honesty);
            Assert.Contains("Screen", honesty!.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("Layout honesty", honesty.AccessibleName);

            var studio = form.Controls.Find("studioModeToggle", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(studio);
            Assert.False(studio!.Checked);
            Assert.NotNull(form.Controls.Find("verticalCanvasToggle", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("startStreamButton", true).FirstOrDefault());
        });
    }

    [Fact]
    public void SourcesCard_UsesPlainAddableNames_AndRearrangeControls()
    {
        RunSta(() =>
        {
            using var form = ShowForm();

            var addBox = form.Controls.Find("addLayerComboBox", true).FirstOrDefault() as ComboBox;
            Assert.NotNull(addBox);
            Assert.Equal(SourceCatalog.Addable.Count, addBox!.Items.Count);
            var names = addBox.Items.Cast<object>()
                .Select(o => o.ToString() ?? string.Empty)
                .ToArray();
            Assert.Contains(names, n => n.Contains("Your camera", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(names, n => n.Contains("Your phone", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(names, n => n.Contains("Capture card", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(names, n => n.Contains("Virtual camera", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(names, n => n.Contains("Display Capture", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(names, n => n.Equals("Your screen", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("Add source", addBox.AccessibleName);

            var up = form.Controls.Find("moveLayerUpButton", true).FirstOrDefault() as Button;
            var down = form.Controls.Find("moveLayerDownButton", true).FirstOrDefault() as Button;
            Assert.NotNull(up);
            Assert.NotNull(down);
            Assert.Equal("Move source up", up!.AccessibleName);
            Assert.Equal("Move source down", down!.AccessibleName);

            var title = form.Controls.Find("layersTitleLabel", true).FirstOrDefault() as Label;
            Assert.NotNull(title);
            Assert.Contains("SOURCE", title!.Text, StringComparison.OrdinalIgnoreCase);

            var list = form.Controls.Find("layerListBox", true).FirstOrDefault() as ListBox;
            Assert.NotNull(list);
            Assert.Equal("Source list", list!.AccessibleName);
        });
    }

    [Fact]
    public void SwitchingLayout_AppliesCameraPip_AndShowsDeferredHonesty()
    {
        RunSta(() =>
        {
            using var form = ShowForm();

            var layoutBox = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
            Assert.NotNull(layoutBox);

            layoutBox!.SelectedIndex = 1;
            Application.DoEvents();

            var list = form.Controls.Find("layerListBox", true).FirstOrDefault() as ListBox;
            Assert.NotNull(list);
            Assert.True(list!.Items.Count >= 1);
            Assert.Equal(NamedLayoutKind.ScreenAndCamera, form.SessionService.Layouts.Current);

            var honesty = form.Controls.Find("layoutHonestyLabel", true).FirstOrDefault() as Label;
            Assert.NotNull(honesty);
            Assert.True(
                honesty!.Text.Contains("plug in", StringComparison.OrdinalIgnoreCase)
                || honesty.Text.Contains("camera", StringComparison.OrdinalIgnoreCase),
                "Screen-and-camera honesty should mention a camera or plug-in wait.");

            layoutBox.SelectedIndex = 2;
            Application.DoEvents();
            Assert.True(
                honesty.Text.Contains("plug in", StringComparison.OrdinalIgnoreCase)
                || honesty.Text.Contains("Camera", StringComparison.OrdinalIgnoreCase),
                "Camera layout honesty should mention plug-in or the bound camera name.");
            Assert.Equal(NamedLayoutKind.Camera, form.SessionService.Layouts.Current);

            var camera = Assert.Single(form.SessionService.Layers.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
            Assert.True(camera.Visible);
            Assert.True(camera.Width >= 0.9f);

            layoutBox.SelectedIndex = 0;
            Application.DoEvents();
            Assert.Equal(NamedLayoutKind.Screen, form.SessionService.Layouts.Current);
            Assert.False(camera.Visible);
            Assert.Contains("your screen", honesty.Text, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void AddHideAndRearrange_AreWiredThroughInspectorButtons()
    {
        RunSta(() =>
        {
            using var form = ShowForm();
            var addBox = form.Controls.Find("addLayerComboBox", true).FirstOrDefault() as ComboBox;
            var addButton = form.Controls.Find("addLayerButton", true).FirstOrDefault() as Button;
            Assert.NotNull(addBox);
            Assert.NotNull(addButton);

            SelectSource(addBox!, "Image");
            addButton!.PerformClick();
            Application.DoEvents();
            SelectSource(addBox, "Text");
            addButton.PerformClick();
            Application.DoEvents();

            var graph = form.SessionService.Layers;
            Assert.Equal(2, graph.Layers.Count);
            var image = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.Image);
            var text = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.Text);
            Assert.Equal(new[] { image.Id, text.Id }, graph.Layers.Select(l => l.Id).ToArray());

            var up = form.Controls.Find("moveLayerUpButton", true).FirstOrDefault() as Button;
            Assert.NotNull(up);
            up!.PerformClick();
            Application.DoEvents();
            Assert.Equal(new[] { text.Id, image.Id }, graph.Layers.Select(l => l.Id).ToArray());

            var visible = form.Controls.Find("layerVisibleCheckBox", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(visible);
            visible!.Checked = false;
            Application.DoEvents();
            Assert.False(graph.Selected!.Visible);

            var list = form.Controls.Find("layerListBox", true).FirstOrDefault() as ListBox;
            Assert.NotNull(list);
            Assert.Contains("hidden", list!.SelectedItem!.ToString(), StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void LayoutSwitch_KeepsPrivacyCover_AndVerticalToggle()
    {
        RunSta(() =>
        {
            using var form = ShowForm();
            var surface = form.Controls.Find("honestPreviewSurface", true).FirstOrDefault() as HonestPreviewSurface;
            var privacy = form.Controls.Find("privacyOffButton", true).FirstOrDefault() as Button;
            var layoutBox = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
            var vertical = form.Controls.Find("verticalCanvasToggle", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(surface);
            Assert.NotNull(privacy);
            Assert.NotNull(layoutBox);
            Assert.NotNull(vertical);

            vertical!.Checked = true;
            Application.DoEvents();
            Assert.True(surface!.ShowsVerticalCanvas);

            privacy!.PerformClick();
            Application.DoEvents();
            Assert.True(surface.IsPrivacyCoverVisible);

            layoutBox!.SelectedIndex = 1;
            Application.DoEvents();
            Assert.True(surface.IsPrivacyCoverVisible);
            Assert.True(surface.ShowsVerticalCanvas);
            Assert.True(form.SessionService.Preview.IsPrivacyCoverVisible);
            Assert.Equal(NamedLayoutKind.ScreenAndCamera, form.SessionService.Layouts.Current);
        });
    }

    [Fact]
    public void AddingCameraAfterScreen_UpdatesHonestyLabelAwayFromScreenOnly()
    {
        RunSta(() =>
        {
            using var form = ShowForm();
            var layoutBox = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
            var honesty = form.Controls.Find("layoutHonestyLabel", true).FirstOrDefault() as Label;
            var addBox = form.Controls.Find("addLayerComboBox", true).FirstOrDefault() as ComboBox;
            var addButton = form.Controls.Find("addLayerButton", true).FirstOrDefault() as Button;
            Assert.NotNull(layoutBox);
            Assert.NotNull(honesty);
            Assert.NotNull(addBox);
            Assert.NotNull(addButton);

            layoutBox!.SelectedIndex = 0;
            Application.DoEvents();
            Assert.Contains("your screen", honesty!.Text, StringComparison.OrdinalIgnoreCase);

            SelectSource(addBox!, "Your camera");
            addButton!.PerformClick();
            Application.DoEvents();

            Assert.Equal(NamedLayoutKind.Screen, form.SessionService.Layouts.Current);
            Assert.Contains("Custom", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("the big preview is your screen", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("Layout: Custom", form.SessionService.Layouts.StatusLine);
        });
    }

    [Fact]
    public void UnhidingPhoneAfterScreen_UpdatesHonestyLabel_AndRestoresOnLayoutSwitch()
    {
        RunSta(() =>
        {
            using var form = ShowForm();
            var layoutBox = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
            var honesty = form.Controls.Find("layoutHonestyLabel", true).FirstOrDefault() as Label;
            var addBox = form.Controls.Find("addLayerComboBox", true).FirstOrDefault() as ComboBox;
            var addButton = form.Controls.Find("addLayerButton", true).FirstOrDefault() as Button;
            var visible = form.Controls.Find("layerVisibleCheckBox", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(layoutBox);
            Assert.NotNull(honesty);
            Assert.NotNull(addBox);
            Assert.NotNull(addButton);
            Assert.NotNull(visible);

            SelectSource(addBox!, "Your phone");
            addButton!.PerformClick();
            Application.DoEvents();
            var phone = Assert.Single(form.SessionService.Layers.Layers, l => l.Kind == PreviewLayerKind.PhoneStub);
            Assert.True(phone.Visible);

            layoutBox!.SelectedIndex = 1;
            Application.DoEvents();
            layoutBox.SelectedIndex = 0;
            Application.DoEvents();
            Assert.False(phone.Visible);
            Assert.Contains("your screen", honesty!.Text, StringComparison.OrdinalIgnoreCase);

            form.SessionService.Layers.Select(phone.Id);
            Application.DoEvents();
            visible!.Checked = true;
            Application.DoEvents();
            Assert.True(phone.Visible);
            Assert.Contains("Custom", honesty.Text, StringComparison.OrdinalIgnoreCase);

            layoutBox.SelectedIndex = 1;
            Application.DoEvents();
            Assert.True(phone.Visible);
            Assert.Equal(NamedLayoutKind.ScreenAndCamera, form.SessionService.Layouts.Current);
        });
    }

    [Fact]
    public void NewForm_RestoresSavedLayoutAndSources()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pc-layouts-{Guid.NewGuid():N}.json");
        try
        {
            RunSta(() =>
            {
                using (var first = ShowForm(path))
                {
                    var layoutBox = first.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
                    Assert.NotNull(layoutBox);
                    Assert.Equal(0, layoutBox!.SelectedIndex);
                    layoutBox.SelectedIndex = 2;
                    first.SessionService.Layers.AddFromSource(SourceKind.Text);
                    Application.DoEvents();
                    Assert.Equal(NamedLayoutKind.Camera, first.SessionService.Layouts.Current);
                }

                var saved = File.ReadAllText(path);
                using (var second = ShowForm(path))
                {
                    Assert.Equal(NamedLayoutKind.Camera, second.SessionService.Layouts.Current);
                    var layoutBox2 = second.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
                    Assert.NotNull(layoutBox2);
                    Assert.Equal(2, layoutBox2!.SelectedIndex);
                    var list = second.Controls.Find("layerListBox", true).FirstOrDefault() as ListBox;
                    Assert.Equal(2, list!.Items.Count);
                }

                Assert.Equal(saved, File.ReadAllText(path));
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static MainForm ShowForm(string? savedLayoutsPath = null)
    {
        Application.EnableVisualStyles();
        var form = savedLayoutsPath is null
            ? new MainForm()
            : new MainForm(new PulseCast.App.Services.StreamService(), savedLayoutsPath);
        form.SuppressFirstRunGuide = true;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-4000, -4000);
        form.Show();
        form.PerformLayout();
        Application.DoEvents();
        return form;
    }

    private static void SelectSource(ComboBox addBox, string displayName)
    {
        for (var i = 0; i < addBox.Items.Count; i++)
        {
            if (string.Equals(addBox.Items[i]?.ToString(), displayName, StringComparison.Ordinal))
            {
                addBox.SelectedIndex = i;
                return;
            }
        }

        throw new InvalidOperationException("Source was not in the add list: " + displayName);
    }

    private static void RunSta(Action body)
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                body();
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

        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "STA layouts/sources test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
