using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Layover.Core.Downloads;

namespace Layover.Infrastructure.Downloads;

/// <summary>
/// JSON calls to one Radarr or Sonarr (both share the same v3 API style). The API key only ever goes in the
/// X-Api-Key header, never in a URL, so it can't end up in a log line or an error message.
/// </summary>
public sealed class ArrClient(HttpClient http, ArrApp app, string baseUrl, string apiKey)
{
    private readonly string _name = ArrRules.Name(app);

    public async Task<JsonNode?> GetAsync(string path, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, ct);
        await ThrowIfFailedAsync(response, ct);
        return await ReadAsync(response, ct);
    }

    /// <summary>Like <see cref="GetAsync"/>, but null for a 404 (an endpoint an older version doesn't have).</summary>
    public async Task<JsonNode?> GetOptionalAsync(string path, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await ThrowIfFailedAsync(response, ct);
        return await ReadAsync(response, ct);
    }

    /// <summary>Deletes something. Already gone (404) counts as done.</summary>
    public async Task DeleteAsync(string path, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Delete, path, null, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return;
        await ThrowIfFailedAsync(response, ct);
    }

    /// <summary>Posts JSON. A 400 doesn't throw: the caller gets the status and the validation errors.</summary>
    public async Task<(HttpStatusCode Status, JsonNode? Body)> PostAsync(string path, JsonNode body, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, path, body, ct);
        if (response.StatusCode != HttpStatusCode.BadRequest) await ThrowIfFailedAsync(response, ct);
        return (response.StatusCode, await ReadAsync(response, ct));
    }

    /// <summary>Replaces a resource with an edited copy (Radarr and Sonarr want the whole resource back).</summary>
    public async Task PutAsync(string path, JsonNode body, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Put, path, body, ct);
        await ThrowIfFailedAsync(response, ct);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, $"{baseUrl}/api/v3/{path}");
        request.Headers.Add("X-Api-Key", apiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

        try
        {
            return await http.SendAsync(request, ct);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new ArrException($"{_name} didn't answer in time.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ArrException($"{_name} isn't running, or isn't at {baseUrl}.", ex);
        }
    }

    private async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new ArrException($"{_name} didn't accept the API key.");

        var detail = ErrorText(await ReadAsync(response, ct));
        throw new ArrException(detail is null
            ? $"{_name} answered with an error ({(int)response.StatusCode})."
            : $"{_name} said: {detail}");
    }

    private static async Task<JsonNode?> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return JsonNode.Parse(text); }
        catch (System.Text.Json.JsonException) { return null; }   // a proxy's HTML page, for example
    }

    /// <summary>The first error message in a Radarr or Sonarr error body: a list of validation failures or {message}.</summary>
    public static string? ErrorText(JsonNode? body) => body switch
    {
        JsonArray list => list.Select(e => e?["errorMessage"]?.GetValue<string>()).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)),
        JsonObject o => o["message"]?.GetValue<string>() ?? o["errorMessage"]?.GetValue<string>(),
        _ => null,
    };
}
