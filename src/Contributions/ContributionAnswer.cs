using System;
using System.Net;
using System.Text.Json;

namespace GillionsGameSync;

// What an answer without success means for Party Finder and Market sharing.
internal static class ContributionAnswer {
    // Worth another try: a full or failing server, and an answer that did not come from Gillions.
    internal static bool Temporary(HttpStatusCode status, ReadOnlySpan<byte> body) =>
        (int)status is >= 500 or 408 or 429 || Elsewhere(status, body);
    // Gillions itself says that it has no such address: nothing changes until the plugin is loaded again.
    internal static bool UnknownAddress(HttpStatusCode status, ReadOnlySpan<byte> body) =>
        status is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed && FromGillions(body);
    // Gillions never redirects these addresses, and its own refusals are JSON with "ok": false. A redirect, or a 404 or
    // 405 with any other content, comes from something in between, such as a login page of a hotel network.
    private static bool Elsewhere(HttpStatusCode status, ReadOnlySpan<byte> body) =>
        (int)status is >= 300 and < 400 || status is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed && !FromGillions(body);
    private static bool FromGillions(ReadOnlySpan<byte> body) {
        try {
            var reader = new Utf8JsonReader(body);
            using var document = JsonDocument.ParseValue(ref reader);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False;
        } catch (JsonException) { return false; }
    }
}
