using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

public class CoalescedUiMarshalTests
{
    [Fact]
    public void TrySchedule_WhenMarshalUnavailable_DoesNotPostOrRefresh()
    {
        var marshal = new CoalescedUiMarshal();
        var posts = 0;
        var refreshes = 0;

        var scheduled = marshal.TrySchedule(
            canMarshal: false,
            invokeRequired: true,
            beginInvoke: _ => posts++,
            refresh: () => refreshes++);

        Assert.False(scheduled);
        Assert.Equal(0, posts);
        Assert.Equal(0, refreshes);
        Assert.False(marshal.IsPending);
    }

    [Fact]
    public void TrySchedule_OnCallerThread_RefreshesInline()
    {
        var marshal = new CoalescedUiMarshal();
        var posts = 0;
        var refreshes = 0;

        var scheduled = marshal.TrySchedule(
            canMarshal: true,
            invokeRequired: false,
            beginInvoke: _ => posts++,
            refresh: () => refreshes++);

        Assert.True(scheduled);
        Assert.Equal(0, posts);
        Assert.Equal(1, refreshes);
    }

    [Fact]
    public void TrySchedule_WhilePostIsPending_CoalescesToOneCallback()
    {
        var marshal = new CoalescedUiMarshal();
        Action? posted = null;
        var refreshes = 0;

        Assert.True(marshal.TrySchedule(true, true, action => posted = action, () => refreshes++));
        Assert.True(marshal.TrySchedule(true, true, action => posted = action, () => refreshes++));

        Assert.Equal(1, marshal.PostCount);
        Assert.True(marshal.IsPending);
        Assert.NotNull(posted);

        posted!();
        Assert.Equal(1, refreshes);
        Assert.False(marshal.IsPending);
    }

    [Fact]
    public void TrySchedule_RefreshCanPostTheNextUpdate()
    {
        var marshal = new CoalescedUiMarshal();
        Action? posted = null;
        var refreshes = 0;

        Assert.True(marshal.TrySchedule(
            true,
            true,
            action => posted = action,
            () =>
            {
                refreshes++;
                if (refreshes == 1)
                {
                    Assert.True(marshal.TrySchedule(true, true, action => posted = action, () => refreshes++));
                }
            }));

        Assert.NotNull(posted);
        posted!();
        Assert.Equal(1, refreshes);
        Assert.Equal(2, marshal.PostCount);

        posted!();
        Assert.Equal(2, refreshes);
        Assert.False(marshal.IsPending);
    }

    [Fact]
    public void TrySchedule_WhenBeginInvokeThrows_ClearsPendingSoALaterPostWorks()
    {
        var marshal = new CoalescedUiMarshal();
        var scheduled = marshal.TrySchedule(
            true,
            true,
            _ => throw new InvalidOperationException("handle is not created"),
            () => { });

        Assert.False(scheduled);
        Assert.False(marshal.IsPending);

        var ran = false;
        Assert.True(marshal.TrySchedule(true, true, action => action(), () => ran = true));
        Assert.True(ran);
        Assert.False(marshal.IsPending);
    }
}