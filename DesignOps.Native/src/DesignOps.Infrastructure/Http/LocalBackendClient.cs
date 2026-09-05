using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using DesignOps.Core.Contracts;

namespace DesignOps.Infrastructure.Http;

public class LocalBackendClient : IBackendClient
{
    private readonly HttpClient _httpClient;

    public LocalBackendClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<string> TypographAsync(string text)
    {
        var requestPayload = new { text = text };
        var jsonContent = new StringContent(JsonSerializer.Serialize(requestPayload), Encoding.UTF8, "application/json");

        var response = await _httpClient.PostAsync("http://127.0.0.1:8765/typograph", jsonContent);
        response.EnsureSuccessStatusCode();

        var responseString = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(responseString);

        if (document.RootElement.TryGetProperty("text", out var textElement))
        {
            return textElement.GetString() ?? text;
        }

        return text;
    }

    public async Task<string> TranslateAsync(string text)
    {
        var requestPayload = new { text = text };
        var jsonContent = new StringContent(JsonSerializer.Serialize(requestPayload), Encoding.UTF8, "application/json");

        var response = await _httpClient.PostAsync("http://127.0.0.1:8765/translate", jsonContent);
        response.EnsureSuccessStatusCode();

        var responseString = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(responseString);

        if (document.RootElement.TryGetProperty("text", out var textElement))
        {
            return textElement.GetString() ?? text;
        }

        return text;
    }
}
