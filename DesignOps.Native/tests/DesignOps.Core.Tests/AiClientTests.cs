using System.Net;
using System.Text;
using System.Text.Json;
using DesignOps.Core.AI;
using DesignOps.Infrastructure.AI;

namespace DesignOps.Core.Tests;

public sealed class AiClientTests
{
    private static AiRequest Request(AiProtocol protocol = AiProtocol.OpenAiCompatible) =>
        new(new("test", "Test", protocol, "https://example.com/api", "test-model"), [new("user", "Проверь кнопку")], "Ты UX-редактор.");

    [Fact]
    public async Task OpenAiStreamPreservesUnicodeAndReportsRealDeltas()
    {
        var handler = new Handler(async request =>
        {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.True(payload.RootElement.GetProperty("stream").GetBoolean());
            Assert.Equal("system", payload.RootElement.GetProperty("messages")[0].GetProperty("role").GetString());
            return Response("data: {\"choices\":[{\"delta\":{\"content\":\"Сохра\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"нить ✦\"}}]}\n\ndata: [DONE]\n", "text/event-stream");
        });
        var deltas = new List<string>();
        var result = await new AiClient(new HttpClient(handler)).CompleteAsync(Request(), "test-only-key", new ImmediateProgress(deltas.Add));
        Assert.True(result.Success);
        Assert.Equal("Сохранить ✦", result.Text);
        Assert.Equal(new[] { "Сохра", "нить ✦" }, deltas);
    }

    [Fact]
    public async Task InterruptedStreamIsNotPresentedAsSuccessfulAnswer()
    {
        var handler = new Handler(_ => Task.FromResult(Response("data: {\"choices\":[{\"delta\":{\"content\":\"partial\"}}]}\n", "text/event-stream")));
        var result = await new AiClient(new HttpClient(handler)).CompleteAsync(Request(), null);
        Assert.False(result.Success);
        Assert.Empty(result.Text);
    }

    [Fact]
    public async Task YandexUsesTextMessagesAndApiKeyWithoutStreaming()
    {
        var handler = new Handler(async request =>
        {
            Assert.Equal("Api-Key", request.Headers.Authorization?.Scheme);
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("test-model", payload.RootElement.GetProperty("modelUri").GetString());
            Assert.False(payload.RootElement.GetProperty("completionOptions").GetProperty("stream").GetBoolean());
            Assert.Equal("Проверь кнопку", payload.RootElement.GetProperty("messages")[1].GetProperty("text").GetString());
            return Response("{\"result\":{\"alternatives\":[{\"message\":{\"text\":\"Готово\"}}]}}", "application/json");
        });
        var result = await new AiClient(new HttpClient(handler)).CompleteAsync(Request(AiProtocol.Yandex), "test-only-key");
        Assert.True(result.Success);
        Assert.Equal("Готово", result.Text);
    }

    [Fact]
    public async Task AnthropicParsesTextDeltaAndRequiresMessageStop()
    {
        var handler = new Handler(request =>
        {
            Assert.Equal("2023-06-01", request.Headers.GetValues("anthropic-version").Single());
            Assert.True(request.Headers.Contains("x-api-key"));
            return Task.FromResult(Response("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"Ответ\"}}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n", "text/event-stream"));
        });
        var result = await new AiClient(new HttpClient(handler)).CompleteAsync(Request(AiProtocol.Anthropic), "test-only-key");
        Assert.True(result.Success);
        Assert.Equal("Ответ", result.Text);
    }

    [Theory]
    [InlineData("http://example.com/chat")]
    [InlineData("https://user:password@example.com/chat")]
    public async Task UnsafeEndpointNeverReachesTransport(string endpoint)
    {
        var handler = new Handler(_ => throw new Exception("Transport must not run."));
        var request = Request();
        var result = await new AiClient(new HttpClient(handler)).CompleteAsync(request with { Profile = request.Profile with { Endpoint = endpoint } }, "secret");
        Assert.False(result.Success);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task ErrorBodyDoesNotExposeEchoedCredentials()
    {
        var handler = new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("key=secret-text") }));
        var result = await new AiClient(new HttpClient(handler)).CompleteAsync(Request(), "secret-text");
        Assert.False(result.Success);
        Assert.DoesNotContain("secret-text", result.Message);
        Assert.Equal(1, handler.Calls); // no automatic fallback or billing retries
    }

    [Fact]
    public async Task CancellationIsDistinctFromFailure()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new Handler(_ => throw new OperationCanceledException(cts.Token));
        var result = await new AiClient(new HttpClient(handler)).CompleteAsync(Request(), null, cancellationToken: cts.Token);
        Assert.True(result.Cancelled);
        Assert.False(result.Success);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"choices\":[]}")]
    [InlineData("not json")]
    public async Task MalformedSuccessPayloadBecomesActionableFailure(string payload)
    {
        var handler = new Handler(_ => Task.FromResult(Response(payload, "application/json")));
        var result = await new AiClient(new HttpClient(handler)).CompleteAsync(Request(), null);
        Assert.False(result.Success);
    }

    [Fact]
    public void LegacyIniMigrationDecodesOnlyLegacyEncoding()
    {
        var parsed = LegacyIni.Parse("; ignored\n[AI_Local]\nBaseURL=http://localhost:1234/v1/chat/completions\nModel = test\nAPI_Key=C4C7C6\n");
        Assert.Equal("test", parsed["AI_Local"]["Model"]);
        Assert.Equal("abc", LegacyIni.DecodeLegacyKey(parsed["AI_Local"]["API_Key"]));
        Assert.Equal("plain-key", LegacyIni.DecodeLegacyKey("plain-key"));
    }

    private static HttpResponseMessage Response(string text, string contentType) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, contentType) };
    private sealed class ImmediateProgress(Action<string> callback) : IProgress<string> { public void Report(string value) => callback(value); }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> run) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { Calls++; return run(request); }
    }
}
