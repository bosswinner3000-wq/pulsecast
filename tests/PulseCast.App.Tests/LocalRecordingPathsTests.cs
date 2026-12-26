using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class LocalRecordingPathsTests
{
    [Fact]
    public void PathToPersist_KeepsCustomPathWhenBlankIsNotForced()
    {
        Assert.Null(LocalRecordingPaths.PathToPersist(null));
        Assert.Null(LocalRecordingPaths.PathToPersist("  "));
        Assert.Equal(@"C:\Videos\PulseCast\a.mp4", LocalRecordingPaths.PathToPersist(@" C:\Videos\PulseCast\a.mp4 "));
    }

    [Fact]
    public void EnsureParentDirectory_CreatesMissingFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "pulsecast-m51-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(root, "nested", "session.mp4");
        try
        {
            Assert.False(Directory.Exists(Path.GetDirectoryName(file)!));
            LocalRecordingPaths.EnsureParentDirectory(file);
            Assert.True(Directory.Exists(Path.GetDirectoryName(file)!));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
