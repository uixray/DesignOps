using DesignOps.App.Services;

namespace DesignOps.Core.Tests;

public sealed class PreferencesNotificationTests
{
    [Fact]
    public async Task A_failed_observer_does_not_skip_other_observers_or_throw_into_the_committed_save()
    {
        var notifications = new List<string>();
        Action observers = () => notifications.Add("first");
        observers += () => throw new InvalidOperationException("Synthetic observer failure.");
        observers += () => notifications.Add("last");
        var result = await PreferencesNotification.DeliverAsync(observers, action => { action(); return Task.CompletedTask; });
        Assert.False(result);
        Assert.Equal(new[] { "first", "last" }, notifications);
    }

    [Fact]
    public async Task Dispatcher_shutdown_is_a_notification_warning_and_not_save_cancellation()
    {
        var calls = 0;
        var result = await PreferencesNotification.DeliverAsync(() => calls++, _ => Task.FromCanceled(new CancellationToken(true)));
        Assert.False(result);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Empty_notification_does_not_require_a_live_dispatcher()
    {
        Assert.True(await PreferencesNotification.DeliverAsync(null, _ => throw new InvalidOperationException("Dispatcher is unavailable.")));
    }
}
