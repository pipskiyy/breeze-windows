using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Breeze.Models;

namespace Breeze.Services;

public sealed class PanasonicApiException : Exception
{
    public int StatusCode { get; }
    public string ResponseBody { get; }

    public PanasonicApiException(string message, int statusCode, string responseBody)
        : base(message)
    {
        StatusCode = statusCode;
        ResponseBody = responseBody;
    }

    public bool IsVersionOutdated => ResponseBody.Contains("\"4106\"", StringComparison.Ordinal) || ResponseBody.Contains("4106", StringComparison.Ordinal);
    public bool IsAgreementRequired => ResponseBody.Contains("4103", StringComparison.Ordinal);
    public bool IsUnauthorized => StatusCode == 401 || ResponseBody.Contains("4100", StringComparison.Ordinal);
}

public sealed class PanasonicCloudClient : IDisposable
{
    public const string AppClientId = "Xmy6xIYIitMxngjB2rHvlm6HSDNnaMJx";
    public const string Auth0ClientHeader = "eyJuYW1lIjoiQXV0aDAuQW5kcm9pZCIsImVudiI6eyJhbmRyb2lkIjoiMzAifSwidmVyc2lvbiI6IjIuOS4zIn0=";
    public const string RedirectUri = "panasonic-iot-cfc://authglb.digital.panasonic.com/android/com.panasonic.ACCsmart/callback";
    public const string BasePathAuth = "https://authglb.digital.panasonic.com";
    public const string BasePathAcc = "https://accsmart.panasonic.com";
    private const string AuthApiUserAgent = "okhttp/4.10.0";

    private readonly HttpClient _http;
    private readonly SecurityKeyProvider _securityKeys = new();
    private readonly AppVersionProvider _appVersions = new();
    private readonly TokenStorage _storage;
    private SessionTokens _tokens;

    public bool IsAuthenticated => _tokens.HasTokens;

    public PanasonicCloudClient(TokenStorage storage)
    {
        _storage = storage;
        _tokens = storage.LoadSession();
        _http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
    }

    public (string AuthorizationUrl, string CodeVerifier) BuildBrowserAuthorizationUrl()
    {
        var codeVerifier = GenerateRandomAlphaNumeric(43);
        var challengeBytes = SHA256.HashData(Encoding.UTF8.GetBytes(codeVerifier));
        var codeChallenge = Base64UrlEncode(challengeBytes);
        var state = GenerateRandomAlphaNumeric(20);

        var query = new Dictionary<string, string>
        {
            ["scope"] = "openid offline_access comfortcloud.control a2w.control",
            ["audience"] = $"https://digital.panasonic.com/{AppClientId}/api/v1/",
            ["protocol"] = "oauth2",
            ["response_type"] = "code",
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["auth0Client"] = Auth0ClientHeader,
            ["client_id"] = AppClientId,
            ["redirect_uri"] = RedirectUri,
            ["state"] = state
        };

        var qs = string.Join("&", query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        return ($"{BasePathAuth}/authorize?{qs}", codeVerifier);
    }

    public async Task CompleteBrowserAuthAsync(string redirectUrlOrCode, string codeVerifier, CancellationToken ct = default)
    {
        var code = redirectUrlOrCode;
        if (redirectUrlOrCode.Contains("://", StringComparison.Ordinal) || redirectUrlOrCode.Contains('?'))
        {
            var uri = new Uri(redirectUrlOrCode);
            var parsed = HttpUtility.ParseQueryString(uri.Query);
            code = parsed["code"] ?? throw new InvalidOperationException("Kode otorisasi OAuth tidak ditemukan pada URL redirect.");
        }

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{BasePathAuth}/oauth/token");
        req.Headers.TryAddWithoutValidation("Auth0-Client", Auth0ClientHeader);
        req.Headers.TryAddWithoutValidation("user-agent", AuthApiUserAgent);
        req.Content = new StringContent(JsonSerializer.Serialize(new
        {
            scope = "openid",
            client_id = AppClientId,
            grant_type = "authorization_code",
            code,
            redirect_uri = RedirectUri,
            code_verifier = codeVerifier
        }), Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new PanasonicApiException("Gagal menukar kode OAuth dengan token Panasonic.", (int)resp.StatusCode, body);
        }

        ApplyTokenResponse(body, nowUnix);
        await RetrieveClientIdAsync(ct);
        _storage.SaveSession(_tokens);
    }

    public async Task RefreshAccessTokenAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_tokens.RefreshToken))
        {
            throw new InvalidOperationException("Sesi login Panasonic belum tersedia. Silakan login kembali.");
        }

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{BasePathAuth}/oauth/token");
        req.Headers.TryAddWithoutValidation("Auth0-Client", Auth0ClientHeader);
        req.Headers.TryAddWithoutValidation("user-agent", AuthApiUserAgent);
        req.Content = new StringContent(JsonSerializer.Serialize(new
        {
            scope = _tokens.Scope ?? "openid offline_access comfortcloud.control a2w.control",
            client_id = AppClientId,
            grant_type = "refresh_token",
            refresh_token = _tokens.RefreshToken
        }), Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new PanasonicApiException("Gagal memperbarui token sesi Panasonic.", (int)resp.StatusCode, body);
        }

        ApplyTokenResponse(body, nowUnix);
        if (string.IsNullOrWhiteSpace(_tokens.ClientId))
        {
            await RetrieveClientIdAsync(ct);
        }
        _storage.SaveSession(_tokens);
    }

    public void Logout()
    {
        _tokens = new SessionTokens();
        _storage.ClearSession();
    }

    public async Task<List<DeviceInfoModel>> GetDevicesAsync(CancellationToken ct = default)
    {
        JsonDocument doc;
        try
        {
            doc = await ExecuteApiAsync(HttpMethod.Get, $"{BasePathAcc}/device/group", null, ct);
        }
        catch (PanasonicApiException ex) when (ex.IsAgreementRequired)
        {
            await AcceptPendingAgreementsAsync(ct);
            doc = await ExecuteApiAsync(HttpMethod.Get, $"{BasePathAcc}/device/group", null, ct);
        }

        using (doc)
        {
            var result = new List<DeviceInfoModel>();
            if (!doc.RootElement.TryGetProperty("groupList", out var groups)) return result;

            foreach (var group in groups.EnumerateArray())
            {
                var groupName = group.TryGetProperty("groupName", out var gn) ? gn.GetString() ?? "Rumah" : "Rumah";
                JsonElement listEl = default;
                bool hasList = group.TryGetProperty("deviceList", out listEl) || group.TryGetProperty("deviceIdList", out listEl);
                if (!hasList || listEl.ValueKind != JsonValueKind.Array) continue;

                foreach (var dev in listEl.EnumerateArray())
                {
                    if (!dev.TryGetProperty("deviceGuid", out var guidEl)) continue;
                    var guid = guidEl.GetString();
                    if (string.IsNullOrWhiteSpace(guid)) continue;

                    // Skip Aquarea (deviceType "2") and HWS (deviceType "11")
                    var devType = dev.TryGetProperty("deviceType", out var dt) ? dt.ToString() : "";
                    if (devType is "2" or "11") continue;

                    var id = dev.TryGetProperty("deviceHashGuid", out var hashEl) && !string.IsNullOrWhiteSpace(hashEl.GetString())
                        ? hashEl.GetString()!
                        : Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(guid))).ToLowerInvariant();

                    result.Add(new DeviceInfoModel
                    {
                        Id = id,
                        Guid = guid,
                        Name = dev.TryGetProperty("deviceName", out var dn) ? dn.GetString() ?? "Panasonic" : "Panasonic",
                        Model = dev.TryGetProperty("deviceModuleNumber", out var dm) ? dm.GetString() ?? "CS-HU10CKJ" : "CS-HU10CKJ",
                        Group = groupName
                    });
                }
            }

            return result;
        }
    }

    public async Task<AcStatusModel> GetDeviceStatusAsync(DeviceInfoModel device, CancellationToken ct = default)
    {
        var encodedGuid = PrepareDeviceGuid(device.Guid);
        JsonDocument doc;
        try
        {
            doc = await ExecuteApiAsync(HttpMethod.Get, $"{BasePathAcc}/deviceStatus/{encodedGuid}", null, ct);
        }
        catch (PanasonicApiException ex) when (ex.IsAgreementRequired)
        {
            await AcceptPendingAgreementsAsync(ct);
            doc = await ExecuteApiAsync(HttpMethod.Get, $"{BasePathAcc}/deviceStatus/{encodedGuid}", null, ct);
        }
        catch
        {
            doc = await ExecuteApiAsync(HttpMethod.Get, $"{BasePathAcc}/deviceStatus/now/{encodedGuid}", null, ct);
        }

        using (doc)
        {
            var root = doc.RootElement;
            var p = root.TryGetProperty("parameters", out var nested) ? nested : root;

            var status = new AcStatusModel
            {
                Connected = true,
                DemoMode = false,
                Authenticated = true,
                ConnectionLabel = "Terhubung",
                DeviceGuid = device.Guid,
                DeviceName = string.IsNullOrWhiteSpace(device.Name) ? "Panasonic" : device.Name,
                DeviceModel = string.IsNullOrWhiteSpace(device.Model) ? "CS-HU10CKJ" : device.Model,
                Power = ReadInt(p, "operate", 0) == 1,
                Mode = MapOperationMode(ReadInt(p, "operationMode", 2), ReadInt(p, "iAuto", 1) == 2),
                TargetTemp = NormalizeTemp(ReadDouble(p, "temperatureSet", 26.0)) ?? 26.0,
                InsideTemp = NormalizeTemp(ReadDouble(p, "insideTemperature", double.NaN)),
                OutsideTemp = NormalizeTemp(ReadDouble(p, "outTemperature", double.NaN)),
                FanSpeed = Math.Clamp(ReadInt(p, "fanSpeed", 3), 1, 5),
                EcoMode = MapEcoMode(ReadInt(p, "ecoMode", 0)),
                AiEco = ReadInt(p, "ecoFunctionData", 1) == 2,
                Nanoe = ReadInt(p, "nanoe", 1) is 2 or 3 or 4,
                IAutoX = ReadInt(p, "iAuto", 1) == 2,
                InsideCleaning = ReadInt(p, "insideCleaning", 0) == 1,
                LastUpdatedIso = DateTimeOffset.Now.ToString("O")
            };

            var fanAutoMode = ReadInt(p, "fanAutoMode", 1);
            var udCode = ReadInt(p, "airSwingUD", 2);
            var lrCode = ReadInt(p, "airSwingLR", 2);
            bool udAuto = fanAutoMode is 0 or 2;
            bool lrAuto = fanAutoMode is 0 or 3;

            status.SwingUD = udAuto ? "Auto" : MapSwingUD(udCode);
            status.SwingLR = lrAuto ? "Auto" : MapSwingLR(lrCode);
            status.SwingActive = udAuto || lrAuto || udCode == 5;

            return status;
        }
    }

    public async Task ControlDeviceAsync(string deviceGuid, Dictionary<string, object> parameters, CancellationToken ct = default)
    {
        var payload = new
        {
            deviceGuid,
            parameters
        };

        using var _ = await ExecuteApiAsync(HttpMethod.Post, $"{BasePathAcc}/deviceStatus/control", payload, ct);
    }

    public async Task<HistoryResponseModel> GetHistoryAsync(
        string deviceGuid,
        string period,
        DateTime date,
        double tarifPerKwh,
        Dictionary<string, HourlyStatusSnapshot> localSnapshots,
        string tzLabel,
        CancellationToken ct = default)
    {
        bool isMonth = string.Equals(period, "month", StringComparison.OrdinalIgnoreCase);
        int dataMode = isMonth ? 2 : 0; // DataMode.Month = 2, DataMode.Day = 0
        var dateParam = date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var offset = TimeZoneInfo.Local.GetUtcOffset(date);
        var osTimezone = $"{(offset < TimeSpan.Zero ? "-" : "+")}{Math.Abs(offset.Hours):00}:{Math.Abs(offset.Minutes):00}";

        var payload = new
        {
            deviceGuid,
            dataMode,
            date = dateParam,
            osTimezone
        };

        using var doc = await ExecuteApiAsync(HttpMethod.Post, $"{BasePathAcc}/deviceHistoryData", payload, ct);
        var root = doc.RootElement;

        var points = new List<HistoryPointModel>();
        double totalKwh = 0;
        int availableCount = 0;

        if (root.TryGetProperty("historyDataList", out var listEl) && listEl.ValueKind == JsonValueKind.Array)
        {
            int idx = 0;
            foreach (var item in listEl.EnumerateArray())
            {
                var rawTime = item.TryGetProperty("dataTime", out var dtEl) ? dtEl.GetString() ?? "" : "";
                var dataNum = ReadInt(item, "dataNumber", idx);

                double? energy = ReadValidEnergy(item, "consumption");
                double? inside = NormalizeTemp(ReadDouble(item, "averageInsideTemp", double.NaN));
                double? outside = NormalizeTemp(ReadDouble(item, "averageOutsideTemp", double.NaN));
                double? target = NormalizeTemp(ReadDouble(item, "averageSettingTemp", double.NaN));

                double? costRp = energy.HasValue ? Math.Round(energy.Value * tarifPerKwh, 2) : null;
                if (energy.HasValue)
                {
                    totalKwh += energy.Value;
                    availableCount++;
                }

                string label;
                string shortLabel;
                string fullLabel;
                bool? quiet = null;
                bool? eco = null;

                if (!isMonth)
                {
                    int hour = ParseHour(rawTime, dataNum);
                    label = $"{hour:00}.00";
                    shortLabel = $"{hour:00}";
                    fullLabel = $"Jam {hour:00}.00 {tzLabel}";

                    var snapKey = $"{date:yyyy-MM-dd}:{hour:00}";
                    if (localSnapshots.TryGetValue(snapKey, out var snap))
                    {
                        quiet = snap.Quiet;
                        eco = snap.Eco;
                    }
                }
                else
                {
                    int day = ParseDay(rawTime, idx + 1);
                    label = $"{day:00} {date.ToString("MMM", new CultureInfo("id-ID"))}";
                    shortLabel = $"{day:00}";
                    fullLabel = $"{day:00} {date.ToString("MMMM yyyy", new CultureInfo("id-ID"))}";
                }

                points.Add(new HistoryPointModel
                {
                    Index = idx,
                    Label = label,
                    ShortLabel = shortLabel,
                    FullLabel = fullLabel,
                    InsideTemp = inside.HasValue ? Math.Round(inside.Value, 2) : null,
                    OutsideTemp = outside.HasValue ? Math.Round(outside.Value, 2) : null,
                    TargetTemp = target.HasValue ? Math.Round(target.Value, 2) : null,
                    Quiet = quiet,
                    Eco = eco,
                    EnergyKwh = energy.HasValue ? Math.Round(energy.Value, 3) : null,
                    CostRp = costRp
                });

                idx++;
            }
        }

        int totalSlots = isMonth ? DateTime.DaysInMonth(date.Year, date.Month) : 24;
        var idCulture = new CultureInfo("id-ID");

        return new HistoryResponseModel
        {
            Period = isMonth ? "month" : "day",
            Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateFormatted = isMonth
                ? date.ToString("MMMM yyyy", idCulture)
                : date.ToString("d MMMM yyyy", idCulture),
            TimezoneLabel = tzLabel,
            TarifPerKwh = tarifPerKwh,
            TotalEnergyKwh = Math.Round(totalKwh, 3),
            EstimatedCostRp = Math.Round(totalKwh * tarifPerKwh, 2),
            EnergyAvailableCount = availableCount,
            TotalSlotCount = Math.Max(totalSlots, points.Count),
            IsDemo = false,
            Points = points
        };
    }

    private async Task RetrieveClientIdAsync(CancellationToken ct)
    {
        string respBody;
        try
        {
            respBody = await SendSignedRawAsync(HttpMethod.Post, $"{BasePathAcc}/auth/v2/login", new { language = 0 }, includeClientId: false, ct);
        }
        catch (PanasonicApiException ex) when (ex.IsVersionOutdated)
        {
            await _appVersions.RefreshAsync(_http, _tokens, ct);
            respBody = await SendSignedRawAsync(HttpMethod.Post, $"{BasePathAcc}/auth/v2/login", new { language = 0 }, includeClientId: false, ct);
        }

        using var doc = JsonDocument.Parse(respBody);
        if (doc.RootElement.TryGetProperty("clientId", out var cidEl) && !string.IsNullOrWhiteSpace(cidEl.GetString()))
        {
            _tokens.ClientId = cidEl.GetString();
        }
        else
        {
            throw new InvalidOperationException("Respons login Comfort Cloud tidak menyertakan clientId.");
        }
    }

    private async Task AcceptPendingAgreementsAsync(CancellationToken ct)
    {
        // Comfort Cloud App 4.4+ / 5.x exclusively uses v2 agreement endpoints:
        // GET /auth/v2/agreement/documents + GET /auth/v2/agreement/status + PUT /auth/v2/agreement/status
        // Acceptable types: 1 = Terms, 2 = Privacy Policy, 4 = Cookie Policy (exclude 3 = Turkey-only Service Agreement)
        var acceptableTypes = new HashSet<int> { 1, 2, 4 };

        using var docsDoc = await ExecuteApiAsync(HttpMethod.Get, $"{BasePathAcc}/auth/v2/agreement/documents?language=0&includeContent=0", null, ct);
        var acceptedVersions = new Dictionary<int, string>();
        try
        {
            using var statusDoc = await ExecuteApiAsync(HttpMethod.Get, $"{BasePathAcc}/auth/v2/agreement/status", null, ct);
            if (statusDoc.RootElement.TryGetProperty("agreementList", out var accList) && accList.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in accList.EnumerateArray())
                {
                    if (TryReadIntFlexible(item, "type", out var t) &&
                        item.TryGetProperty("version", out var v) &&
                        v.ValueKind == JsonValueKind.String)
                    {
                        acceptedVersions[t] = v.GetString() ?? string.Empty;
                    }
                }
            }
        }
        catch
        {
            // Proceed even if reading current status fails
        }

        if (!docsDoc.RootElement.TryGetProperty("agreementList", out var listEl) || listEl.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var toAccept = new List<object>();
        foreach (var item in listEl.EnumerateArray())
        {
            if (!TryReadIntFlexible(item, "type", out var typeVal)) continue;
            if (!acceptableTypes.Contains(typeVal)) continue;
            if (!item.TryGetProperty("version", out var vEl) || vEl.ValueKind != JsonValueKind.String) continue;
            var verVal = vEl.GetString();
            if (string.IsNullOrWhiteSpace(verVal)) continue;
            if (acceptedVersions.TryGetValue(typeVal, out var already) && already == verVal) continue;

            toAccept.Add(new { type = typeVal, version = verVal });
        }

        if (toAccept.Count == 0) return;

        using var _ = await ExecuteApiAsync(HttpMethod.Put, $"{BasePathAcc}/auth/v2/agreement/status", new
        {
            agreementList = toAccept
        }, ct);
    }

    private async Task<JsonDocument> ExecuteApiAsync(HttpMethod method, string url, object? payload, CancellationToken ct)
    {
        if (_tokens.IsAccessTokenExpired)
        {
            await RefreshAccessTokenAsync(ct);
        }
        if (string.IsNullOrWhiteSpace(_tokens.ClientId))
        {
            await RetrieveClientIdAsync(ct);
            _storage.SaveSession(_tokens);
        }

        try
        {
            var body = await SendSignedRawAsync(method, url, payload, includeClientId: true, ct);
            return string.IsNullOrWhiteSpace(body) ? JsonDocument.Parse("{}") : JsonDocument.Parse(body);
        }
        catch (PanasonicApiException ex) when (ex.IsVersionOutdated)
        {
            await _appVersions.RefreshAsync(_http, _tokens, ct);
            _storage.SaveSession(_tokens);
            var body = await SendSignedRawAsync(method, url, payload, includeClientId: true, ct);
            return string.IsNullOrWhiteSpace(body) ? JsonDocument.Parse("{}") : JsonDocument.Parse(body);
        }
        catch (PanasonicApiException ex) when (ex.IsUnauthorized)
        {
            await RefreshAccessTokenAsync(ct);
            var body = await SendSignedRawAsync(method, url, payload, includeClientId: true, ct);
            return string.IsNullOrWhiteSpace(body) ? JsonDocument.Parse("{}") : JsonDocument.Parse(body);
        }
    }

    private async Task<string> SendSignedRawAsync(HttpMethod method, string url, object? payload, bool includeClientId, CancellationToken ct)
    {
        var (salt, insert) = await _securityKeys.GetAsync(_http, ct);
        var appVersion = await _appVersions.GetVersionAsync(_http, _tokens, ct);
        var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var accessToken = _tokens.AccessToken ?? throw new InvalidOperationException("Access token kosong.");
        var apiKey = SecurityKeyProvider.ComputeApiKey(timestamp, accessToken, salt, insert);

        using var req = new HttpRequestMessage(method, url);
        req.Headers.TryAddWithoutValidation("accept", "application/json; charset=utf-8");
        req.Headers.TryAddWithoutValidation("user-agent", "G-RAC");
        req.Headers.TryAddWithoutValidation("x-app-name", "Comfort Cloud");
        req.Headers.TryAddWithoutValidation("x-app-timestamp", timestamp);
        req.Headers.TryAddWithoutValidation("x-app-type", "1");
        req.Headers.TryAddWithoutValidation("x-app-version", appVersion);
        req.Headers.TryAddWithoutValidation("x-cfc-api-key", apiKey);
        req.Headers.TryAddWithoutValidation("x-user-authorization-v2", $"Bearer {accessToken}");

        if (includeClientId && !string.IsNullOrWhiteSpace(_tokens.ClientId))
        {
            req.Headers.TryAddWithoutValidation("x-client-id", _tokens.ClientId);
        }

        // Panasonic Comfort Cloud's API gateway requires Content-Type: application/json
        // on ALL requests including GET (otherwise it returns HTTP 400 code 4000).
        var jsonBytes = payload is not null
            ? Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload))
            : Array.Empty<byte>();
        var content = new ByteArrayContent(jsonBytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        req.Content = content;

        using var resp = await _http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            var detail = ExtractApiErrorDetail(body);
            var endpoint = Uri.TryCreate(url, UriKind.Absolute, out var u) ? $"{method.Method} {u.AbsolutePath}" : method.Method;
            var msg = string.IsNullOrWhiteSpace(detail)
                ? $"Comfort Cloud HTTP {(int)resp.StatusCode} [{endpoint}]"
                : $"Comfort Cloud HTTP {(int)resp.StatusCode} [{endpoint}]: {detail}";
            throw new PanasonicApiException(msg, (int)resp.StatusCode, body);
        }

        return body;
    }

    private static string ExtractApiErrorDetail(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var code = root.TryGetProperty("code", out var cEl) ? cEl.ToString() : null;
            var msg = root.TryGetProperty("message", out var mEl) ? mEl.GetString() : null;
            if (!string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(msg)) return $"{msg} ({code})";
            if (!string.IsNullOrWhiteSpace(msg)) return msg;
            if (!string.IsNullOrWhiteSpace(code)) return $"code {code}";
        }
        catch { }
        return body.Length > 90 ? body[..90] : body;
    }

    private static bool TryReadIntFlexible(JsonElement el, string prop, out int value)
    {
        value = 0;
        if (!el.TryGetProperty(prop, out var v)) return false;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out value)) return true;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out value)) return true;
        return false;
    }

    private void ApplyTokenResponse(string jsonBody, long receivedAtUnix)
    {
        using var doc = JsonDocument.Parse(jsonBody);
        var root = doc.RootElement;
        _tokens.AccessToken = root.GetProperty("access_token").GetString();
        if (root.TryGetProperty("refresh_token", out var rtEl) && !string.IsNullOrWhiteSpace(rtEl.GetString()))
        {
            _tokens.RefreshToken = rtEl.GetString();
        }
        var expiresIn = root.TryGetProperty("expires_in", out var expEl) ? expEl.GetInt64() : 86400;
        _tokens.ExpiresAtUnix = receivedAtUnix + expiresIn;
        if (root.TryGetProperty("scope", out var scEl))
        {
            _tokens.Scope = scEl.GetString();
        }
    }

    private static string PrepareDeviceGuid(string guid) => Uri.EscapeDataString(guid.Replace("/", "f", StringComparison.Ordinal));

    private static string GenerateRandomAlphaNumeric(int length)
    {
        const string chars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var bytes = RandomNumberGenerator.GetBytes(length);
        var sb = new StringBuilder(length);
        for (int i = 0; i < length; i++) sb.Append(chars[bytes[i] % chars.Length]);
        return sb.ToString();
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static int ReadInt(JsonElement el, string prop, int fallback)
    {
        if (!el.TryGetProperty(prop, out var v)) return fallback;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : fallback;
    }

    private static double ReadDouble(JsonElement el, string prop, double fallback)
    {
        if (!el.TryGetProperty(prop, out var v)) return fallback;
        return v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : fallback;
    }

    private static double? ReadValidEnergy(JsonElement el, string prop)
    {
        var val = ReadDouble(el, prop, double.NaN);
        if (double.IsNaN(val) || val < 0 || val > 500) return null;
        return val;
    }

    private static double? NormalizeTemp(double value)
    {
        if (double.IsNaN(value) || value >= 120 || value <= -50 || value == -255) return null;
        return value;
    }

    private static int ParseHour(string rawTime, int fallback)
    {
        if (rawTime.Length >= 10 && int.TryParse(rawTime.Substring(8, 2), out var h) && h is >= 0 and <= 23) return h;
        return Math.Clamp(fallback, 0, 23);
    }

    private static int ParseDay(string rawTime, int fallback)
    {
        if (rawTime.Length >= 8 && int.TryParse(rawTime.Substring(6, 2), out var d) && d is >= 1 and <= 31) return d;
        return Math.Clamp(fallback, 1, 31);
    }

    private static string MapOperationMode(int code, bool iautoX)
    {
        if (iautoX) return "iAutoX";
        return code switch
        {
            0 => "Auto",
            1 => "Dry",
            2 => "Cool",
            3 => "Heat",
            4 => "Fan",
            _ => "Cool"
        };
    }

    private static string MapEcoMode(int code) => code switch
    {
        1 => "Powerful",
        2 => "Quiet",
        _ => "Auto"
    };

    private static string MapSwingUD(int code) => code switch
    {
        0 => "Up",
        3 => "UpMid",
        2 => "Mid",
        4 => "DownMid",
        1 => "Down",
        5 => "Swing",
        _ => "Auto"
    };

    private static string MapSwingLR(int code) => code switch
    {
        1 => "Left",
        5 => "LeftMid",
        2 => "Mid",
        4 => "RightMid",
        0 => "Right",
        _ => "Auto"
    };

    public void Dispose() => _http.Dispose();
}
