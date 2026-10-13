using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace ThingsBooksy.Shared.IntegrationTests.Clients;

/// <summary>
/// Reads the error of a response in either shape the application uses: the envelope
/// <c>{ "errors": [ { "code", "message" } ] }</c> or a bare <c>{ "code", "message" }</c>.
/// Property names are matched case-insensitively.
/// </summary>
public static class ErrorResponse
{
    public sealed record Error(HttpStatusCode Status, string? Code, string? Message, string Raw);

    public static async Task<Error> ReadAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        string? code = null;
        string? message = null;

        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var source = root;
            if (Find(root, "errors") is { ValueKind: JsonValueKind.Array } errors && errors.GetArrayLength() > 0)
                source = errors[0];

            code = Find(source, "code")?.GetString();
            message = Find(source, "message")?.GetString();
        }
        catch (JsonException)
        {
        }

        return new Error(response.StatusCode, code, message, raw);
    }

    /// <summary>Asserts status, code and message exactly.</summary>
    public static async Task AssertAsync(HttpResponseMessage response, HttpStatusCode status, string code, string message)
    {
        var error = await ReadAsync(response);
        Assert.True(error.Status == status && error.Code == code && error.Message == message,
            $"Expected {(int)status} {code} \"{message}\" but got {(int)error.Status} {error.Code} \"{error.Message}\". Body: {error.Raw}");
    }

    /// <summary>True when the response is exactly status / code / message.</summary>
    public static bool Is(Error error, HttpStatusCode status, string code, string message)
        => error.Status == status && error.Code == code && error.Message == message;

    private static JsonElement? Find(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }

        return null;
    }
}
