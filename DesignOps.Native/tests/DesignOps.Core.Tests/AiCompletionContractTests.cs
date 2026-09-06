using System.Net;
using System.Text;
using System.Text.Json;
using DesignOps.Core.AI;
using DesignOps.Infrastructure.AI;

namespace DesignOps.Core.Tests;

public sealed class AiCompletionContractTests
{
    [Theory]
    [InlineData(AiProtocol.OpenAiCompatible, "data: {\"choices\":[{\"delta\":{\"content\":\"Часть ✦\"}}]}\n\ndata: {\"choices\":[{\"delta\":{},\"finish_reason\":\"length\"}]}\n\ndata: [DONE]\n")]
    [InlineData(AiProtocol.Anthropic, "data: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"Часть ✦\"}}\n\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"max_tokens\"}}\n\ndata: {\"type\":\"message_stop\"}\n")]
    [InlineData(AiProtocol.Anthropic, "data: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"Часть ✦\"}}\n\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"model_context_window_exceeded\"}}\n\ndata: {\"type\":\"message_stop\"}\n")]
    public async Task Truncated_stream_keeps_partial_unicode_text_and_reports_failure_without_retry(AiProtocol protocol, string payload)
    {
        var handler = new Handler(_ => Task.FromResult(Response(payload, "text/event-stream")));
        using var http = new HttpClient(handler);
        var progress = new List<string>();
        var result = await new AiClient(http).CompleteAsync(Request(protocol), null, new ImmediateProgress(progress.Add));
        Assert.False(result.Success);
        Assert.False(result.Cancelled);
        Assert.Equal("Часть ✦", result.Text);
        Assert.Equal(result.Text, string.Concat(progress));
        Assert.Contains("обрезан", result.Message);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(AiProtocol.OpenAiCompatible, "{\"choices\":[{\"message\":{\"content\":\"Часть\"},\"finish_reason\":\"length\"}]}")]
    [InlineData(AiProtocol.Anthropic, "{\"content\":[{\"type\":\"text\",\"text\":\"Часть\"}],\"stop_reason\":\"max_tokens\"}")]
    [InlineData(AiProtocol.Yandex, "{\"result\":{\"alternatives\":[{\"message\":{\"text\":\"Часть\"},\"status\":\"ALTERNATIVE_STATUS_TRUNCATED_FINAL\"}]}}")]
    public async Task Truncated_nonstream_completion_keeps_partial_text_and_reports_failure(AiProtocol protocol, string payload)
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(Response(payload, "application/json"))));
        var result = await new AiClient(http).CompleteAsync(Request(protocol), null);
        Assert.False(result.Success);
        Assert.Equal("Часть", result.Text);
        Assert.Contains("обрезан", result.Message);
    }

    [Theory]
    [InlineData("o1")]
    [InlineData("o1-mini")]
    [InlineData("o3")]
    [InlineData("o3-mini")]
    [InlineData("o4-mini")]
    [InlineData("gpt-5")]
    [InlineData("gpt-5-mini")]
    [InlineData("gpt-5.2")]
    public async Task Direct_openai_reasoning_request_uses_completion_budget_and_omits_temperature(string model)
    {
        var handler = new Handler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal(2048, body.RootElement.GetProperty("max_completion_tokens").GetInt32());
            Assert.False(body.RootElement.TryGetProperty("max_tokens", out _));
            Assert.False(body.RootElement.TryGetProperty("temperature", out _));
            return Response("{\"choices\":[{\"message\":{\"content\":\"OK\"},\"finish_reason\":\"stop\"}]}", "application/json");
        });
        using var http = new HttpClient(handler);
        var request = Request(AiProtocol.OpenAiCompatible, "https://api.openai.com/v1/chat/completions", model);
        Assert.True((await new AiClient(http).CompleteAsync(request, null)).Success);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("https://api.openai.com/v1/chat/completions", "gpt-4.1", "max_completion_tokens")]
    [InlineData("https://api.openai.com.example.invalid/v1/chat/completions", "gpt-5", "max_tokens")]
    [InlineData("http://localhost:1234/v1/chat/completions", "gpt-5", "max_tokens")]
    [InlineData("https://openrouter.ai/api/v1/chat/completions", "openai/gpt-5", "max_tokens")]
    public async Task Nonreasoning_and_compatible_endpoints_preserve_temperature_and_use_their_own_budget_contract(string endpoint, string model, string tokenField)
    {
        var handler = new Handler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal(2048, body.RootElement.GetProperty(tokenField).GetInt32());
            Assert.False(body.RootElement.TryGetProperty(tokenField == "max_tokens" ? "max_completion_tokens" : "max_tokens", out _));
            Assert.Equal(0.4, body.RootElement.GetProperty("temperature").GetDouble());
            return Response("{\"choices\":[{\"message\":{\"content\":\"OK\"}}]}", "application/json");
        });
        using var http = new HttpClient(handler);
        Assert.True((await new AiClient(http).CompleteAsync(Request(AiProtocol.OpenAiCompatible, endpoint, model), null)).Success);
    }

    private static AiRequest Request(AiProtocol protocol, string endpoint = "https://example.invalid/chat", string model = "test-model") =>
        new(new("test", "Test", protocol, endpoint, model), [new("user", "Test")]);
    private static HttpResponseMessage Response(string payload, string contentType) => new(HttpStatusCode.OK) { Content = new StringContent(payload, Encoding.UTF8, contentType) };
    private sealed class ImmediateProgress(Action<string> report) : IProgress<string> { public void Report(string value) => report(value); }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { Calls++; return send(request); }
    }
}
