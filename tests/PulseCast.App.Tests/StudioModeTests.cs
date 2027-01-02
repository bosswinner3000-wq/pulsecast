using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.3: Optional studio mode — not the default window; cut/fade only.</summary>
public class StudioModeTests
{
    [Fact]
    public void Defaults_Off_NotTheDefaultWindow()
    {
        using var studio = new StudioMode();
        Assert.False(studio.IsEnabled);
        Assert.False(StudioMode.IsEnabledByDefault);
        Assert.False(StudioMode.IsDefaultWindow);
        Assert.Equal(StudioTransition.Cut, studio.Transition);
        Assert.False(studio.HasPendingPreview);
    }

    [Fact]
    public void Enable_AllowsPreviewThenCutOrFadeToProgram()
    {
        using var studio = new StudioMode();
        studio.Enable();
        Assert.True(studio.IsEnabled);

        studio.StagePreview("layout:Screen and camera");
        Assert.True(studio.HasPendingPreview);
        Assert.Equal("layout:Screen and camera", studio.PreviewLook);
        Assert.Null(studio.ProgramLook);

        studio.Transition = StudioTransition.Cut;
        Assert.True(studio.Take(out var applied));
        Assert.Equal("layout:Screen and camera", applied);
        Assert.Equal("layout:Screen and camera", studio.ProgramLook);
        Assert.False(studio.HasPendingPreview);

        studio.StagePreview("layout:Camera");
        studio.Transition = StudioTransition.Fade;
        Assert.Equal(StudioTransition.Fade, studio.Transition);
        Assert.True(studio.Take(out applied));
        Assert.Equal("layout:Camera", applied);
        Assert.Equal(StudioTransition.Fade, studio.LastAppliedTransition);
    }

    [Fact]
    public void Take_MovesPreviewFrameToProgram_AndClearsPreview()
    {
        using var studio = new StudioMode();
        studio.Enable();
        var preview = new byte[2 * 2 * 4];
        preview[0] = 11;
        studio.StagePreviewFrame(preview, 2, 2);
        Assert.True(studio.HasPreviewFrame);
        Assert.False(studio.HasProgramFrame);

        Assert.True(studio.Take(out _));
        Assert.False(studio.HasPreviewFrame);
        Assert.True(studio.HasProgramFrame);

        var program = new byte[preview.Length];
        Assert.True(studio.TryCopyProgramFrame(program, out var width, out var height));
        Assert.Equal(2, width);
        Assert.Equal(2, height);
        Assert.Equal(11, program[0]);
    }

    [Fact]
    public void PrivacyCover_HidesProgramFrame_AndBlocksNewPreview()
    {
        using var studio = new StudioMode();
        studio.Enable();
        studio.StagePreviewFrame(new byte[2 * 2 * 4], 2, 2);
        Assert.True(studio.Take(out _));
        Assert.True(studio.HasProgramFrame);

        studio.SetPrivacyCover(true);
        Assert.True(studio.IsPrivacyCoverVisible);
        Assert.False(studio.HasProgramFrame);
        Assert.False(studio.TryCopyProgramFrame(new byte[16], out _, out _));

        studio.StagePreviewFrame(new byte[2 * 2 * 4], 2, 2);
        Assert.False(studio.HasPreviewFrame);
    }

    [Fact]
    public void Disable_ClearsPending_AndBlocksTake()
    {
        using var studio = new StudioMode();
        studio.Enable();
        studio.StagePreview("layout:Screen");
        studio.Disable();

        Assert.False(studio.IsEnabled);
        Assert.False(studio.HasPendingPreview);
        Assert.False(studio.Take(out _));
    }

    [Fact]
    public void Dispose_ReleasesPreviewAndProgramFrames()
    {
        var studio = new StudioMode();
        studio.Enable();
        studio.StagePreviewFrame(new byte[2 * 2 * 4], 2, 2);
        Assert.True(studio.Take(out _));
        studio.Dispose();

        Assert.False(studio.HasPreviewFrame);
        Assert.False(studio.HasProgramFrame);
        Assert.False(studio.Take(out _));
    }

    [Fact]
    public void TransitionChoices_AreCutAndFadeOnly()
    {
        Assert.Equal(new[] { StudioTransition.Cut, StudioTransition.Fade }, StudioMode.Transitions);
        Assert.Equal("Cut", StudioMode.DisplayName(StudioTransition.Cut));
        Assert.Equal("Fade", StudioMode.DisplayName(StudioTransition.Fade));
    }

    [Fact]
    public void Honesty_SaysNotDefaultWindow()
    {
        Assert.Contains("not the default", StudioMode.DefaultWindowHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Advanced", StudioMode.DefaultWindowHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("half a second", StudioMode.FadeHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("deferred", StudioMode.FadeHonesty, StringComparison.OrdinalIgnoreCase);
    }
}
