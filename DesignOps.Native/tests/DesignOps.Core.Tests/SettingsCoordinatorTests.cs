using System.ComponentModel;
using DesignOps.App.Services;
using DesignOps.Core.Contracts;
using DesignOps.Core.Settings;
using DesignOps.Core.Typography;

namespace DesignOps.Core.Tests;

public sealed class SettingsCoordinatorTests
{
    private static readonly AppSettings Original = new();
    private static readonly AppSettings Candidate = new()
    {
        PrimaryHotkey = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x54),
        TypographyProfile = TypographyProfile.English
    };

    [Fact]
    public async Task Candidate_is_registered_before_save_and_previous_registration_survives_until_commit()
    {
        var fixture = new Fixture();
        var saveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Store.OnSave = (_, _) => saveGate.Task;
        fixture.Coordinator.Start();
        var oldId = Assert.Single(fixture.Hotkeys.Active).Key;

        var pending = fixture.Coordinator.ApplyAsync(Candidate);

        Assert.False(pending.IsCompleted);
        Assert.Equal(Original, fixture.Coordinator.Current);
        Assert.Equal(Original, fixture.Store.Persisted);
        Assert.Equal(2, fixture.Hotkeys.Active.Count);
        Assert.Contains(oldId, fixture.Hotkeys.Active.Keys);
        Assert.Equal(new[] { "register:100", "register:101", "save:start" }, fixture.Events);

        saveGate.SetResult();
        Assert.True((await pending).Success);

        Assert.Equal(Candidate, fixture.Coordinator.Current);
        Assert.Equal(Candidate, fixture.Store.Persisted);
        Assert.Equal(Candidate.PrimaryHotkey, Assert.Single(fixture.Hotkeys.Active).Value);
        Assert.Equal(new[] { "register:100", "register:101", "save:start", "save:complete", "unregister:100" }, fixture.Events);
    }

    [Fact]
    public async Task Conflict_keeps_previous_registration_and_does_not_touch_persistence()
    {
        var fixture = new Fixture();
        fixture.Coordinator.Start();
        fixture.Hotkeys.RejectedKey = Candidate.PrimaryHotkey.VirtualKey;

        var result = await fixture.Coordinator.ApplyAsync(Candidate);

        Assert.False(result.Success);
        Assert.Empty(fixture.Store.Attempts);
        Assert.Equal(Original, fixture.Coordinator.Current);
        Assert.Equal(Original.PrimaryHotkey, Assert.Single(fixture.Hotkeys.Active).Value);
        Assert.True(fixture.Coordinator.HotkeyAvailable);
    }

    [Theory]
    [InlineData("io")]
    [InlineData("cancel")]
    [InlineData("future-schema")]
    public async Task Failed_save_releases_only_candidate_and_respects_future_schema_read_only_state(string failure)
    {
        var fixture = new Fixture();
        fixture.Coordinator.Start();
        fixture.Store.OnSave = (_, _) => Task.FromException(failure switch
        {
            "io" => new IOException("Disk is unavailable."),
            "cancel" => new OperationCanceledException(),
            _ => new InvalidOperationException("Settings were replaced by a future schema.")
        });

        var result = await fixture.Coordinator.ApplyAsync(Candidate);

        Assert.False(result.Success);
        Assert.Equal(Original, fixture.Coordinator.Current);
        Assert.Equal(Original, fixture.Store.Persisted);
        Assert.Equal(Original.PrimaryHotkey, Assert.Single(fixture.Hotkeys.Active).Value);
        Assert.Equal(new[] { "register:100", "register:101", "save:start", "unregister:101" }, fixture.Events);

        fixture.Store.OnSave = (_, _) => Task.CompletedTask;
        if (failure == "future-schema")
        {
            Assert.True(fixture.Coordinator.IsReadOnly);
            Assert.False((await fixture.Coordinator.ApplyAsync(Candidate)).Success);
            Assert.Single(fixture.Store.Attempts);
            Assert.Equal(Original.PrimaryHotkey, Assert.Single(fixture.Hotkeys.Active).Value);
            return;
        }
        Assert.True((await fixture.Coordinator.ApplyAsync(Candidate)).Success);
        Assert.Equal(Candidate.PrimaryHotkey, Assert.Single(fixture.Hotkeys.Active).Value);
    }

    [Fact]
    public async Task Paused_save_persists_without_registering_and_resume_uses_the_saved_gesture()
    {
        var fixture = new Fixture();
        fixture.Coordinator.Start();
        Assert.True(fixture.Coordinator.TogglePause().Success);
        fixture.Events.Clear();

        Assert.True((await fixture.Coordinator.ApplyAsync(Candidate)).Success);

        Assert.True(fixture.Coordinator.IsPaused);
        Assert.False(fixture.Coordinator.HotkeyAvailable);
        Assert.Empty(fixture.Hotkeys.Active);
        Assert.Equal(Candidate, fixture.Store.Persisted);
        Assert.Equal(new[] { "save:start", "save:complete" }, fixture.Events);

        Assert.True(fixture.Coordinator.TogglePause().Success);
        Assert.False(fixture.Coordinator.IsPaused);
        Assert.Equal(Candidate.PrimaryHotkey, Assert.Single(fixture.Hotkeys.Active).Value);
    }

    [Fact]
    public async Task Future_schema_loaded_at_start_blocks_changes_before_registration_or_save()
    {
        var fixture = new Fixture(SettingsLoadStatus.UnsupportedSchema);
        fixture.Coordinator.Start();
        fixture.Events.Clear();

        var result = await fixture.Coordinator.ApplyAsync(Candidate);

        Assert.False(result.Success);
        Assert.True(fixture.Coordinator.IsReadOnly);
        Assert.Equal(Original, fixture.Coordinator.Current);
        Assert.Empty(fixture.Store.Attempts);
        Assert.Empty(fixture.Events);
        Assert.Equal(Original.PrimaryHotkey, Assert.Single(fixture.Hotkeys.Active).Value);
    }

    [Fact]
    public async Task Overlapping_apply_and_pause_are_rejected_while_first_save_is_pending()
    {
        var fixture = new Fixture();
        var saveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Store.OnSave = (_, _) => saveGate.Task;
        fixture.Coordinator.Start();
        var firstApply = fixture.Coordinator.ApplyAsync(Candidate);

        var secondApply = await fixture.Coordinator.ApplyAsync(Candidate with
        {
            PrimaryHotkey = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x55)
        });
        var pause = fixture.Coordinator.TogglePause();

        Assert.False(secondApply.Success);
        Assert.False(pause.Success);
        Assert.False(fixture.Coordinator.IsPaused);
        Assert.Single(fixture.Store.Attempts);
        Assert.Equal(2, fixture.Hotkeys.Active.Count);
        Assert.Equal(new[] { "register:100", "register:101", "save:start" }, fixture.Events);

        saveGate.SetResult();
        Assert.True((await firstApply).Success);
        Assert.Equal(Candidate, fixture.Coordinator.Current);
        Assert.Equal(Candidate.PrimaryHotkey, Assert.Single(fixture.Hotkeys.Active).Value);
    }

    [Fact]
    public async Task Failure_to_release_old_registration_rolls_back_persistence_and_candidate_registration()
    {
        var fixture = new Fixture();
        fixture.Coordinator.Start();
        fixture.Hotkeys.FailUnregisterOnceForId = Assert.Single(fixture.Hotkeys.Active).Key;

        var result = await fixture.Coordinator.ApplyAsync(Candidate);

        Assert.False(result.Success);
        Assert.Equal(new[] { Candidate, Original }, fixture.Store.Attempts);
        Assert.Equal(Original, fixture.Store.Persisted);
        Assert.Equal(Original, fixture.Coordinator.Current);
        Assert.Equal(Original.PrimaryHotkey, Assert.Single(fixture.Hotkeys.Active).Value);
        Assert.True(fixture.Coordinator.HotkeyAvailable);
    }

    private sealed class Fixture
    {
        public List<string> Events { get; } = [];
        public FakeStore Store { get; }
        public FakeHotkeys Hotkeys { get; }
        public SettingsCoordinator Coordinator { get; }

        public Fixture(SettingsLoadStatus status = SettingsLoadStatus.Loaded)
        {
            Store = new FakeStore(Events);
            Hotkeys = new FakeHotkeys(Events);
            Coordinator = new SettingsCoordinator(Store, Hotkeys, new(Original, status), () => { });
        }
    }

    private sealed class FakeStore(List<string> events) : ISettingsStore
    {
        public AppSettings Persisted { get; private set; } = Original;
        public List<AppSettings> Attempts { get; } = [];
        public Func<AppSettings, CancellationToken, Task> OnSave { get; set; } = (_, _) => Task.CompletedTask;

        public Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new SettingsLoadResult(Persisted, SettingsLoadStatus.Loaded));

        public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            Attempts.Add(settings);
            events.Add("save:start");
            await OnSave(settings, cancellationToken);
            Persisted = settings;
            events.Add("save:complete");
        }
    }

    private sealed class FakeHotkeys(List<string> events) : IHotkeyService
    {
        public Dictionary<int, HotkeyGesture> Active { get; } = [];
        public uint? RejectedKey { get; set; }
        public int? FailUnregisterOnceForId { get; set; }
        public IReadOnlyList<string> RegisteredHotkeysStatus => Array.Empty<string>();

        public bool RegisterHotkey(int id, HotkeyModifiers modifiers, uint key, Action callback)
        {
            events.Add("register:" + id);
            if (key == RejectedKey) return false;
            Active.Add(id, new(modifiers, key));
            return true;
        }

        public void UnregisterHotkey(int id)
        {
            events.Add("unregister:" + id);
            if (id == FailUnregisterOnceForId)
            {
                FailUnregisterOnceForId = null;
                throw new Win32Exception(5);
            }
            Assert.True(Active.Remove(id), "Only an active registration may be released.");
        }
    }
}
