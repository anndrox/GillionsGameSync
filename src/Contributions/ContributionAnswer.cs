using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GillionsGameSync;

// What an answer without success means for Party Finder and Market sharing.
internal static class ContributionAnswer {
    // Worth another try: a full or failing server, and an answer that did not come from Gillions.
    internal static bool Temporary(HttpStatusCode status, ReadOnlySpan<byte> body) =>
        (int)status is >= 500 or 408 or 429 || Elsewhere(status, body) || Passing(status, body);
    // Gillions itself refuses this pairing or its permission: sharing stops until a new choice on Gillions or a new pairing.
    internal static bool Refused(HttpStatusCode status, ReadOnlySpan<byte> body) => MayRefuse(status) && FromGillions(body, out _) && !Passing(status, body);
    // Three of its refusals end without either, so they are tried again, later each time (PassingRefusal): a wrong address in
    // front of Gillions, a plugin version that Gillions doesn't take yet, and an account that is not active at the moment.
    internal static bool Passing(HttpStatusCode status, ReadOnlySpan<byte> body) => MayRefuse(status) && FromGillions(body, out var code)
        && code is ("HTTPS_ORIGIN_REQUIRED" or "TESTING_PRODUCT_REQUIRED" or "ACCOUNT_UNAVAILABLE");
    internal static bool MayRefuse(HttpStatusCode status) => status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
    // The content of a 401 or 403, under a limit of its own: a logout or Off in that moment must not lose a real refusal.
    // Empty when it can't be read; then it says nothing about who refused, and the next upload asks again.
    internal static async Task<byte[]> ReadRefusalAsync(HttpContent content) {
        try {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var stream = await content.ReadAsStreamAsync(limit.Token);
            var buffer = new byte[8192]; // a longer answer is cut off, and then no longer reads as one from Gillions
            var count = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, limit.Token);
            return buffer[..count];
        } catch (Exception error) when (error is IOException or HttpRequestException or OperationCanceledException or ObjectDisposedException) { return []; }
    }
    // Gillions itself says that it has no such address: nothing changes until the plugin is loaded again.
    internal static bool UnknownAddress(HttpStatusCode status, ReadOnlySpan<byte> body) =>
        status is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed && FromGillions(body, out _);
    // How long an answer may hold sharing back: a day when Gillions asks for it, half an hour when something in between does.
    internal static double Wait(double askedSeconds, ReadOnlySpan<byte> body) => Math.Clamp(askedSeconds, 0, FromGillions(body, out _) ? 86400 : 1800);
    // Gillions never redirects these addresses, and its own refusals are JSON with "ok": false. A redirect, or a 401,
    // 403, 404 or 405 with any other content, comes from something in between, such as a login page of a hotel network.
    private static bool Elsewhere(HttpStatusCode status, ReadOnlySpan<byte> body) =>
        (int)status is >= 300 and < 400 || (MayRefuse(status) || status is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed) && !FromGillions(body, out _);
    private static bool FromGillions(ReadOnlySpan<byte> body, out string? code) {
        code = null;
        try {
            var reader = new Utf8JsonReader(body);
            using var document = JsonDocument.ParseValue(ref reader);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.False) return false;
            if (document.RootElement.TryGetProperty("code", out var word) && word.ValueKind == JsonValueKind.String) code = word.GetString();
            return true;
        } catch (JsonException) { return false; }
    }
}

// While a passing refusal lasts, nothing at all is sent: 1 minute, then 2, 4, 8, 16 and at most 30, or longer when Gillions
// asks for it. It belongs to one pairing and choice, so a new one starts at once; a logout or another world changes nothing.
internal sealed class PassingRefusal {
    private string? key;
    private int count;
    private DateTime until;
    internal bool Holds(string authorizationKey, DateTime now) => key == authorizationKey && now < until;
    internal void Refused(string authorizationKey, DateTime now, double retryAfterSeconds) {
        if (key != authorizationKey) { key = authorizationKey; count = 0; }
        until = now.AddSeconds(Math.Clamp(retryAfterSeconds, Math.Min(1800, 60 << Math.Min(count++, 5)), 86400));
    }
    internal void Ended() => key = null;
}
