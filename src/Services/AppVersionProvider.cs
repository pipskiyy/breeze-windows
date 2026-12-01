using System.Text.RegularExpressions;
using Breeze.Models;

namespace Breeze.Services;

/// <summary>
/// Resolves the latest Panasonic Comfort Cloud Android app version required in <c>x-app-version</c>.
/// </summary>
public sealed partial class AppVersionProvider
{
    public const string DefaultAppVersion = "5.1.2";
    private static readonly TimeSpan VersionTtl = TimeSpan.FromHours(48);

    [GeneratedRegex(@"\[\""(\d+\.\d+\.\d+)\""\]", RegexOptions.Compiled)]
    private static partial Regex PlayStoreVersionRegex();

    [GeneratedRegex(@"itemprop=""softwareVersion""\s+content=""(\d+\.\d+\.\d+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex AppBrainVersionRegex();

    public async Task<string> GetVersionAsync(HttpClient httpClient, SessionTokens tokens, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(tokens.AppVersion) &&
            tokens.AppVersionUpdatedAt.HasValue &&
            DateTimeOffset.UtcNow - tokens.AppVersionUpdatedAt.Value < VersionTtl)
        {
            return tokens.AppVersion;
        }

        return await RefreshAsync(httpClient, tokens, ct);
    }

    public async Task<string> RefreshAsync(HttpClient httpClient, SessionTokens tokens, CancellationToken ct = default)
    {
        var found = await TryFetchFromPlayStoreAsync(httpClient, ct)
                 ?? await TryFetchFromAppBrainAsync(httpClient, ct);

        if (!string.IsNullOrWhiteSpace(found))
        {
            tokens.AppVersion = found;
            tokens.AppVersionUpdatedAt = DateTimeOffset.UtcNow;
            return found;
        }

        tokens.AppVersion ??= DefaultAppVersion;
        tokens.AppVersionUpdatedAt = DateTimeOffset.UtcNow;
        return tokens.AppVersion;
    }

    private static async Task<string?> TryFetchFromPlayStoreAsync(HttpClient httpClient, CancellationToken ct)
    {
        try
        {
            using var resp = await httpClient.GetAsync("https://play.google.com/store/apps/details?id=com.panasonic.ACCsmart", ct);
            if (!resp.IsSuccessStatusCode) return null;
            var html = await resp.Content.ReadAsStringAsync(ct);
            var match = PlayStoreVersionRegex().Match(html);
            return match.Success ? match.Groups[1].Value : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> TryFetchFromAppBrainAsync(HttpClient httpClient, CancellationToken ct)
    {
        try
        {
            using var resp = await httpClient.GetAsync("https://www.appbrain.com/app/panasonic-comfort-cloud/com.panasonic.ACCsmart", ct);
            if (!resp.IsSuccessStatusCode) return null;
            var html = await resp.Content.ReadAsStringAsync(ct);
            var match = AppBrainVersionRegex().Match(html);
            return match.Success ? match.Groups[1].Value : null;
        }
        catch
        {
            return null;
        }
    }
}
