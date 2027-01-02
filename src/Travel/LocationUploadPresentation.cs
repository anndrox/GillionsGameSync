using System;

namespace GillionsGameSync;

internal static class LocationUploadPresentation {
    internal const string Sent = "Location: sent";
    internal const string BuildRejected = "Location: not accepted by the site (game version)";
    internal const string TimeNotAccepted = "Location: not accepted this time, trying again";
    internal const string TooOld = "Location: reached the site too late, trying again";
    internal const string Rejected = "Location: not accepted by the site";
    internal const string Off = "Location: sharing off";

    internal static string Label(bool? sharing, string outcome) =>
        sharing == true ? outcome : sharing == false ? Off : "";

    // #1806: why the site refused a location, never its own text. "" when it gave no such answer (no contact, or busy).
    internal static string Refusal(Exception error) => error switch {
        GillionsHttpException { TravelBuildRejected: true } => BuildRejected,
        GillionsHttpException { TravelTimeAhead: true } => TimeNotAccepted,
        GillionsHttpException { SiteAnswer: true, Status: 409, ServerCode: "TRAVEL_EXPIRED" } => TooOld,
        GillionsHttpException { SiteAnswer: true, Status: >= 400 and < 500 and not 408 and not 429 } => Rejected,
        _ => "",
    };

    // A refusal for its time passes by itself: the short, growing waits instead of five minutes.
    internal static bool Passing(Exception error) => Refusal(error) is TimeNotAccepted or TooOld;
}
