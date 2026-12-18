using Microsoft.AspNetCore.Http.Features;

namespace AEIH.MockErp.Api.Http;

internal static class RequestValidation
{
    public static bool TryUuid(string? text, out Guid id)
    {
        id = default;
        return text is { Length: 36 } && text.All(c => c == '-' || char.IsAsciiHexDigit(c)) &&
            Guid.TryParseExact(text, "D", out id);
    }

    public static void CheckGet(HttpContext context, bool allowQuery = false)
    {
        if ((!allowQuery && context.Request.Query.Count > 0) ||
            context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true)
            throw ApiError.BadRequest();
    }

    public static string Partner(string? value) =>
        value is { Length: >= 1 and <= 64 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? value.ToLowerInvariant() : throw ApiError.Invalid();

    public static string Text(string? value, int max, bool optional = false)
    {
        if (value == null || value.Contains('\0') || value.EnumerateRunes().Count() > max ||
            !optional && string.IsNullOrWhiteSpace(value))
            throw ApiError.Invalid();
        return value.Trim();
    }
}
