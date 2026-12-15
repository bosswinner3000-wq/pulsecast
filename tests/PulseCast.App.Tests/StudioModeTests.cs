using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.3: Optional studio mode — not the default window; cut/fade only.</summary>
public class StudioModeTests
{
    [Fact]
    public void Defaults_Off_NotTheDefaultWindow()
    {
        var studio = new StudioMode();
        Assert.False(studio.IsEnabled);
        Assert.False(StudioMode.IsEnabledByDefault);
        Assert.False(StudioMode.IsDefaultWindow);
        Assert.Equal(StudioTransition.Cut, studio.Transition);
        Assert.False(studio.HasPendingPreview);
    }

    [Fact]
    public void Enable_AllowsPreviewThenCutOrFadeToProgram()
    {
        var studio = new StudioMode();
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
    public void Disable_ClearsPending_AndBlocksTake()
    {
        var studio = new StudioMode();
        studio.Enable();
        studio.StagePreview("layout:Screen");
        studio.Disable();

        Assert.False(studio.IsEnabled);
        Assert.False(studio.HasPendingPreview);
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
    }
}
