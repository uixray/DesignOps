using DesignOps.Core.AI;
using DesignOps.Infrastructure.AI;

namespace DesignOps.Core.Tests;

public sealed class AiValidationTests
{
    [Theory]
    [InlineData("https://example.invalid/chat?api_key=synthetic-test-value")]
    [InlineData("https://example.invalid/chat?version=1")]
    [InlineData("http://localhost:1234/v1/chat/completions?token=synthetic-test-value")]
    public async Task Endpoint_query_is_rejected_before_transport_and_is_not_echoed(string endpoint)
    {
        var profile = new AiProfile("test", "Test", AiProtocol.OpenAiCompatible, endpoint, "model");
        Assert.NotNull(AiValidation.Validate(profile, false));
        var handler = new NoRequestsHandler();
        using var client = new HttpClient(handler);
        var result = await new AiClient(client).CompleteAsync(new(profile, [new("user", "Test")]), null);
        Assert.False(result.Success);
        Assert.Equal(0, handler.Requests);
        Assert.DoesNotContain("synthetic-test-value", result.Message);
        Assert.DoesNotContain(endpoint, result.Message);
    }

    [Fact]
    public void Missing_profile_or_model_is_invalid_but_deliberately_unconfigured_default_models_remain_allowed()
    {
        Assert.NotNull(AiValidation.Validate(null, false));
        Assert.NotNull(AiValidation.Validate(AiValidation.Defaults[0] with { Model = null! }, false));
        Assert.All(AiValidation.Defaults, profile => Assert.Null(AiValidation.Validate(profile, false)));
        Assert.All(AiValidation.Defaults, profile => Assert.NotNull(AiValidation.Validate(profile)));
    }

    private sealed class NoRequestsHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            throw new InvalidOperationException("Unexpected HTTP request.");
        }
    }
}
