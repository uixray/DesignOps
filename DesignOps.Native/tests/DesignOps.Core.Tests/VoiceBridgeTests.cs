using System.Net;
using System.Text;
using DesignOps.App.Assistant;
using DesignOps.App.Services;

namespace DesignOps.Core.Tests;

public sealed class VoiceBridgeTests
{
    private const string Healthy = """{"ok":true,"service":"designops-voice","dictationMode":"speechkit"}""";

    [Theory]
    [InlineData("auto")]
    [InlineData("stub")]
    public async Task Stub_and_auto_modes_never_start_dictation_or_return_probe_text(string mode)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json($$"""{"ok":true,"service":"designops-voice","dictationMode":"{{mode}}"}""")));
        using var bridge = new VoiceBridge(() => new(), handler);
        var result = await bridge.ExecuteAsync(new(VoiceAction.StartDictation));
        Assert.False(result.Success);
        Assert.Empty(result.Text);
        Assert.Equal(new[] { "GET /health" }, handler.Calls);
    }

    [Fact]
    public async Task Health_checks_do_not_start_recording_and_reject_unrelated_services()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json("""{"ok":true,"service":"unrelated","dictationMode":"speechkit"}""")));
        using var bridge = new VoiceBridge(() => new() { VoicePythonPath = "configured-but-not-used", VoiceBackendPath = "configured-but-not-used" }, handler);
        Assert.False((await bridge.ExecuteAsync(new(VoiceAction.Health))).Success);
        Assert.Equal(new[] { "GET /health" }, handler.Calls);
    }

    [Theory]
    [InlineData("http://example.com:8765")]
    [InlineData("https://127.0.0.1:8765")]
    [InlineData("http://user:password@127.0.0.1:8765")]
    [InlineData("http://127.0.0.1:8765/private")]
    [InlineData("http://127.0.0.1:8765?token=sensitive-marker")]
    public async Task Nonlocal_or_ambiguous_endpoints_are_rejected_before_any_request(string endpoint)
    {
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException("No HTTP expected."));
        using var bridge = new VoiceBridge(() => new() { VoiceBackendUrl = endpoint }, handler);
        var result = await bridge.ExecuteAsync(new(VoiceAction.Health));
        Assert.False(result.Success);
        Assert.DoesNotContain("sensitive-marker", result.Message);
        Assert.Empty(handler.Calls);
    }

    [Fact]
    public async Task Explicit_dictation_flow_returns_only_recognition_text_and_stop_releases_ownership()
    {
        var recording = false;
        var handler = new FakeHandler((request, _) => Task.FromResult(Json(request.RequestUri!.AbsolutePath switch
        {
            "/health" => Healthy,
            "/dictation/partial" => recording ? """{"ok":true,"active":true,"partial":"Распознанный текст","error":""}""" : """{"ok":true,"active":false,"partial":""}""",
            "/dictation/start" => Start(),
            "/dictation/stop" => """{"ok":true,"text":"Итоговый текст","raw":"not-returned","mode":"speechkit"}""",
            _ => throw new InvalidOperationException()
        })));
        string Start() { recording = true; return """{"ok":true,"status":"recording","mode":"speechkit"}"""; }
        var bridge = new VoiceBridge(() => new(), handler);
        Assert.True((await bridge.ExecuteAsync(new(VoiceAction.StartDictation))).Success);
        Assert.Equal("Распознанный текст", (await bridge.ExecuteAsync(new(VoiceAction.GetPartial))).Text);
        var stopped = await bridge.ExecuteAsync(new(VoiceAction.StopDictation));
        Assert.True(stopped.Success);
        Assert.False(stopped.IsRecording);
        Assert.Equal("Итоговый текст", stopped.Text);
        bridge.Dispose();
        Assert.Equal(1, handler.Calls.Count(x => x == "POST /dictation/start"));
        Assert.Equal(1, handler.Calls.Count(x => x == "POST /dictation/stop"));
    }

    [Fact]
    public async Task Cancel_stops_recording_and_discards_even_a_successful_recognition_result()
    {
        var handler = new FakeHandler((request, _) => Task.FromResult(Json(request.RequestUri!.AbsolutePath == "/health" ? Healthy
            : """{"ok":true,"text":"sensitive-marker-recognition","raw":"sensitive-marker-raw"}""")));
        using var bridge = new VoiceBridge(() => new(), handler);
        var result = await bridge.ExecuteAsync(new(VoiceAction.CancelDictation));
        Assert.True(result.Success);
        Assert.True(result.Cancelled);
        Assert.False(result.IsRecording);
        Assert.Empty(result.Text);
        Assert.DoesNotContain("sensitive-marker", result.Message);
        Assert.Contains("POST /dictation/stop", handler.Calls);
    }

    [Fact]
    public async Task Server_errors_and_status_metadata_do_not_leak_through_the_ui_result()
    {
        var handler = new FakeHandler((request, _) => Task.FromResult(Json(request.RequestUri!.AbsolutePath == "/health" ? Healthy
            : """{"ok":true,"active":false,"error":"sensitive-marker-credential","lastEvent":"sensitive-marker-event","model":"sensitive-marker-model"}""")));
        using var bridge = new VoiceBridge(() => new(), handler);
        var result = await bridge.ExecuteAsync(new(VoiceAction.GetAssistantStatus));
        Assert.False(result.Success);
        Assert.Empty(result.Text);
        Assert.DoesNotContain("sensitive-marker", result.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stop_preserves_partial_text_and_warning_when_recognition_failed_even_if_backend_says_ok(bool backendOk)
    {
        var handler = new FakeHandler((request, _) => Task.FromResult(Json(request.RequestUri!.AbsolutePath == "/health" ? Healthy
            : $$"""{"ok":{{backendOk.ToString().ToLowerInvariant()}},"active":false,"text":"Частичный текст ✦","error":"sensitive-marker-provider-detail"}""")));
        using var bridge = new VoiceBridge(() => new(), handler);
        var result = await bridge.ExecuteAsync(new(VoiceAction.StopDictation));
        Assert.False(result.Success);
        Assert.False(result.IsRecording);
        Assert.Equal("Частичный текст ✦", result.Text);
        Assert.Contains("частичный", result.Message);
        Assert.DoesNotContain("sensitive-marker", result.Message);
    }

    [Fact]
    public async Task Cancel_discards_partial_recognition_after_confirmed_stop_even_when_recognition_failed()
    {
        var handler = new FakeHandler((request, _) => Task.FromResult(Json(request.RequestUri!.AbsolutePath == "/health" ? Healthy
            : """{"ok":false,"active":false,"text":"sensitive-marker-partial","error":"sensitive-marker-provider-detail"}""")));
        using var bridge = new VoiceBridge(() => new(), handler);
        var result = await bridge.ExecuteAsync(new(VoiceAction.CancelDictation));
        Assert.True(result.Success);
        Assert.True(result.Cancelled);
        Assert.False(result.IsRecording);
        Assert.Empty(result.Text);
        Assert.DoesNotContain("sensitive-marker", result.Message);
    }

    [Fact]
    public async Task Cancel_never_acknowledges_a_backend_that_still_reports_recording()
    {
        var handler = new FakeHandler((request, _) => Task.FromResult(Json(request.RequestUri!.AbsolutePath == "/health" ? Healthy
            : """{"ok":false,"active":true,"text":"sensitive-marker-partial","error":"stopping"}""")));
        using var bridge = new VoiceBridge(() => new(), handler);
        var result = await bridge.ExecuteAsync(new(VoiceAction.CancelDictation));
        Assert.False(result.Success);
        Assert.Null(result.IsRecording);
        Assert.Empty(result.Text);
        Assert.DoesNotContain("sensitive-marker", result.Message);
    }

    [Fact]
    public async Task Cancelled_uncertain_start_attempt_is_followed_by_a_fresh_stop_request()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new FakeHandler((request, ct) =>
        {
            if (request.RequestUri!.AbsolutePath == "/dictation/start")
            {
                cancellation.Cancel();
                return Task.FromCanceled<HttpResponseMessage>(ct);
            }
            return Task.FromResult(Json(request.RequestUri.AbsolutePath == "/health" ? Healthy : """{"ok":true,"active":false}"""));
        });
        using var bridge = new VoiceBridge(() => new(), handler);
        var result = await bridge.ExecuteAsync(new(VoiceAction.StartDictation), cancellation.Token);
        Assert.True(result.Cancelled);
        Assert.False(result.Success);
        Assert.False(result.IsRecording);
        Assert.Equal("POST /dictation/stop", handler.Calls.Last());
    }

    [Fact]
    public async Task Dispose_does_not_stop_a_session_that_was_already_active_in_an_external_backend()
    {
        var handler = new FakeHandler((request, _) => Task.FromResult(Json(request.RequestUri!.AbsolutePath == "/health" ? Healthy : """{"ok":true,"active":true}""")));
        var bridge = new VoiceBridge(() => new(), handler);
        Assert.True((await bridge.ExecuteAsync(new(VoiceAction.StartDictation))).Success);
        bridge.Dispose();
        Assert.DoesNotContain(handler.Calls, x => x.StartsWith("POST", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Oversized_responses_are_rejected_without_returning_the_server_body()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(new string('x', VoiceBridge.MaximumResponseBytes + 1))));
        using var bridge = new VoiceBridge(() => new(), handler);
        var result = await bridge.ExecuteAsync(new(VoiceAction.Health));
        Assert.False(result.Success);
        Assert.Empty(result.Text);
        Assert.True(result.Message.Length < 500);
    }

    [Fact]
    public async Task Hotkey_toggle_uses_backend_state_after_a_UI_start_and_recovers_from_stop_without_text()
    {
        var recording = false;
        var handler = new FakeHandler((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/dictation/start") { recording = true; return Task.FromResult(Json("""{"ok":true,"status":"recording"}""")); }
            if (path == "/dictation/stop") { recording = false; return Task.FromResult(Json("""{"ok":false,"error":"No final text","text":""}""")); }
            return Task.FromResult(Json(path == "/health" ? Healthy : $$"""{"ok":true,"active":{{recording.ToString().ToLowerInvariant()}}}"""));
        });
        using var bridge = new VoiceBridge(() => new(), handler);
        Assert.True((await bridge.ExecuteAsync(new(VoiceAction.StartDictation))).IsRecording);
        var stoppedByHotkey = await bridge.ExecuteAsync(new(VoiceAction.ToggleDictation));
        Assert.False(stoppedByHotkey.Success);
        Assert.False(stoppedByHotkey.IsRecording);
        var startedAgain = await bridge.ExecuteAsync(new(VoiceAction.ToggleDictation));
        Assert.True(startedAgain.Success);
        Assert.True(startedAgain.IsRecording);
        Assert.Equal(2, handler.Calls.Count(x => x == "POST /dictation/start"));
    }

    [Fact]
    public async Task Failed_stop_with_no_backend_acknowledgement_leaves_recording_state_unknown()
    {
        var handler = new FakeHandler((request, _) => request.RequestUri!.AbsolutePath == "/health"
            ? Task.FromResult(Json(Healthy)) : throw new HttpRequestException("connection lost"));
        using var bridge = new VoiceBridge(() => new(), handler);
        var result = await bridge.ExecuteAsync(new(VoiceAction.StopDictation));
        Assert.False(result.Success);
        Assert.Null(result.IsRecording);
    }

    [Fact]
    public async Task Module_cleanup_stops_only_owned_sessions_and_waits_for_assistant_to_become_inactive()
    {
        var active = false;
        var stopping = false;
        var handler = new FakeHandler((request, _) =>
        {
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/health": return Task.FromResult(Json(Healthy));
                case "/assistant/toggle": active = true; return Task.FromResult(Json("""{"ok":true,"active":true,"status":"starting"}"""));
                case "/assistant/stop": stopping = true; return Task.FromResult(Json("""{"ok":true,"active":true,"status":"stopping"}"""));
                default:
                    if (stopping) active = false;
                    return Task.FromResult(Json($$"""{"ok":true,"active":{{active.ToString().ToLowerInvariant()}}}"""));
            }
        });
        var bridge = new VoiceBridge(() => new(), handler);
        Assert.True((await bridge.ExecuteAsync(new(VoiceAction.ToggleAssistant))).IsRecording);
        Assert.True((await bridge.CancelOwnedSessionsAsync()).Success);
        bridge.Dispose();
        Assert.Equal(1, handler.Calls.Count(x => x == "POST /assistant/stop"));
        Assert.Equal("GET /assistant/status", handler.Calls.Last());
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add(request.Method + " " + request.RequestUri!.AbsolutePath);
            return respond(request, cancellationToken);
        }
    }
}
