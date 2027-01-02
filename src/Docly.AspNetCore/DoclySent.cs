using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Docly.AspNetCore;

/// <summary>Reads what the docs' own pages send to the docs' server.</summary>
internal static class DoclySent
{
    public static IResult Refused(int status, string error, string? code = null) =>
        code is null ? Results.Json(new { error }, statusCode: status) : Results.Json(new { error, code }, statusCode: status);

    /// <summary>The JSON that was sent, or why it isn't taken.</summary>
    /// <param name="ctx">The request.</param>
    /// <param name="most">The most bytes to read.</param>
    /// <param name="what">Its name for people: "question" or "feedback".</param>
    /// <param name="allowed">Whether a page of another site may send it.</param>
    public static async Task<(string? Json, IResult? Refusal)> Read(HttpContext ctx, int most, string what, bool allowed = false)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        // A page of another site can't send this type without asking first, and gets no answer to that.
        var type = (ctx.Request.ContentType ?? "").Split(';')[0].Trim();
        if (!type.Equals("application/json", StringComparison.OrdinalIgnoreCase)) return (null, Refused(415, $"The {what} has the wrong type"));
        if (!allowed && ctx.Request.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site != "same-origin") return (null, Refused(403, "Only pages of these docs can do that"));
        if (await ReadText(ctx, most) is not { } json) return (null, Refused(413, $"The {what} is too long"));
        try { using (JsonDocument.Parse(json)) { } }
        catch (JsonException) { return (null, Refused(400, $"The {what} isn't complete")); }
        return (json, null);
    }

    /// <summary>All of what was sent, or null when it is more than <paramref name="most"/> bytes.</summary>
    public static async Task<string?> ReadText(HttpContext ctx, int most)
    {
        using var all = new MemoryStream();
        var part = new byte[16 * 1024];
        for (int read; (read = await ctx.Request.Body.ReadAsync(part, ctx.RequestAborted)) > 0;)
        {
            if (all.Length + read > most) return null;
            all.Write(part, 0, read);
        }
        return Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length);
    }
}
