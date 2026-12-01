using System.Globalization;
using System.Text.Json;
using Breeze.Models;
using Breeze.Native;

namespace Breeze.Services;

public sealed class BreezeController : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly TokenStorage _storage;
    private readonly PanasonicCloudClient _cloud;
    private readonly AutoUpdateService _updater;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly System.Threading.Timer _pollTimer;
    private readonly System.Threading.Timer _countdownTimer;
    private readonly System.Threading.Timer _updateTimer;
    private DateTimeOffset? _timerTargetUtc;

    private AppSettingsModel _settings;
    private AcStatusModel _status;
    private List<DeviceInfoModel> _devices;
    private Dictionary<string, HourlyStatusSnapshot> _snapshots;

    public event Action<AppStateEnvelope>? StateBroadcast;
    public event Action<HistoryResponseModel>? HistoryBroadcast;
    public event Action? RequestOpenDashboard;
    public event Action? RequestOpenAuthLogin;
    public event Action? RequestQuitApp;
    public event Action<string, string>? RequestToast;

    public AcStatusModel CurrentStatus => _status;
    public AppSettingsModel CurrentSettings => _settings;

    public BreezeController()
    {
        _storage = new TokenStorage();
        _cloud = new PanasonicCloudClient(_storage);
        _settings = _storage.LoadSettings();
        _settings.LaunchAtStartup = Win32Helper.IsLaunchAtStartupEnabled();
        _updater = new AutoUpdateService(_settings.UpdateRepo);
        _snapshots = _storage.LoadSnapshots();

        if (_cloud.IsAuthenticated && _settings.DemoMode)
        {
            _settings.DemoMode = false;
        }

        _devices = new List<DeviceInfoModel>
        {
            new()
            {
                Id = "demo-hu10ckj",
                Guid = "demo-cs-hu10ckj",
                Name = "Panasonic",
                Model = "CS-HU10CKJ",
                Group = "Kamar Utama"
            }
        };

        _status = CreateInitialDemoStatus();
        _pollTimer = new System.Threading.Timer(_ => _ = RefreshStatusAsync(), null, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(Math.Clamp(_settings.PollIntervalMinutes, 1, 60)));
        _countdownTimer = new System.Threading.Timer(_ => _ = OnCountdownTimerElapsedAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _updateTimer = new System.Threading.Timer(_ => _ = CheckForUpdatesSilentlyAsync(), null, TimeSpan.FromSeconds(10), TimeSpan.FromHours(6));
    }

    public AppStateEnvelope GetEnvelope() => new()
    {
        Status = _status,
        Devices = _devices,
        Settings = _settings,
        Update = _updater.CurrentState
    };

    public (string AuthorizationUrl, string CodeVerifier) StartBrowserLogin() =>
        _cloud.BuildBrowserAuthorizationUrl();

    public async Task CompleteBrowserLoginAsync(string redirectUrl, string codeVerifier)
    {
        await _cloud.CompleteBrowserAuthAsync(redirectUrl, codeVerifier);
        _settings.DemoMode = false;
        _storage.SaveSettings(_settings);
        await RefreshStatusAsync(forceDiscover: true);
        if (_status.Connected && !_status.DemoMode)
        {
            RequestToast?.Invoke($"Terhubung ke {_status.DeviceName} ({_status.DeviceModel})", "success");
        }
    }

    public async Task RefreshStatusAsync(bool forceDiscover = false)
    {
        if (!await _syncLock.WaitAsync(forceDiscover ? 15000 : 0)) return;
        try
        {
            _status.IsSyncing = true;
            if (!_settings.DemoMode && _cloud.IsAuthenticated)
            {
                _status.DemoMode = false;
                _status.Authenticated = true;
            }
            BroadcastState();

            if (_settings.DemoMode || !_cloud.IsAuthenticated)
            {
                _status.DemoMode = true;
                _status.Authenticated = _cloud.IsAuthenticated;
                _status.Connected = true;
                _status.ConnectionLabel = "Mode Demo";
                _status.TimezoneLabel = GetTimezoneShortName();
                _status.LastUpdatedIso = DateTimeOffset.Now.ToString("O");
                _status.LastUpdatedLabel = $"Dibaca {DateTime.Now:HH.mm} {_status.TimezoneLabel}";
                _status.LastError = null;
                ApplyTodayEnergySummary(_status, GenerateDemoHistory("day", DateTime.Today, _settings.TarifPerKwh, _status.TimezoneLabel));
                RecordHourlySnapshot(_status);
                return;
            }

            if (forceDiscover || _devices.Count == 0 || _devices[0].Guid == "demo-cs-hu10ckj")
            {
                var found = await _cloud.GetDevicesAsync();
                _devices = found;
                if (_devices.Count > 0)
                {
                    if (string.IsNullOrWhiteSpace(_settings.SelectedDeviceGuid) ||
                        !_devices.Any(d => d.Guid == _settings.SelectedDeviceGuid))
                    {
                        _settings.SelectedDeviceGuid = _devices[0].Guid;
                        _storage.SaveSettings(_settings);
                    }
                }
            }

            var active = _devices.FirstOrDefault(d => d.Guid == _settings.SelectedDeviceGuid && d.Guid != "demo-cs-hu10ckj")
                         ?? _devices.FirstOrDefault(d => d.Guid != "demo-cs-hu10ckj");
            if (active is null)
            {
                _status.DemoMode = false;
                _status.Authenticated = true;
                _status.Connected = false;
                _status.ConnectionLabel = "Unit AC tidak ditemukan";
                _status.LastError = "Akun Panasonic terhubung, tetapi belum ada unit AC yang terdeteksi.";
                if (forceDiscover) RequestToast?.Invoke(_status.LastError, "error");
                return;
            }

            var live = await _cloud.GetDeviceStatusAsync(active);
            live.DemoMode = false;
            live.Authenticated = true;
            live.Connected = true;
            live.ConnectionLabel = "Terhubung";
            live.TimezoneLabel = GetTimezoneShortName();
            live.LastUpdatedLabel = $"Dibaca {DateTime.Now:HH.mm} {live.TimezoneLabel}";
            live.ActivePresetId = MatchPreset(live);
            live.TimerActive = _status.TimerActive;
            live.TimerAction = _status.TimerAction;
            live.TimerDurationMinutes = _status.TimerDurationMinutes;
            live.TimerEndIso = _status.TimerEndIso;
            live.TodayEnergyKwh = _status.TodayEnergyKwh;
            live.TodayEstimatedCostRp = _status.TodayEstimatedCostRp;
            live.TodaySparkline = _status.TodaySparkline;

            try
            {
                var todayHist = await _cloud.GetHistoryAsync(active.Guid, "day", DateTime.Today, _settings.TarifPerKwh, _snapshots, live.TimezoneLabel);
                ApplyTodayEnergySummary(live, todayHist);
            }
            catch
            {
                // Keep previously cached today energy summary if history API temporarily fails
            }

            _status = live;
            RecordHourlySnapshot(_status);
        }
        catch (Exception ex)
        {
            _status.DemoMode = _settings.DemoMode || !_cloud.IsAuthenticated;
            _status.Authenticated = _cloud.IsAuthenticated;
            _status.Connected = false;
            _status.ConnectionLabel = "Terputus";
            _status.LastError = ex.Message;
            if (forceDiscover)
            {
                RequestToast?.Invoke(ex.Message, "error");
            }
        }
        finally
        {
            _status.IsSyncing = false;
            BroadcastState();
            _syncLock.Release();
        }
    }

    public async Task TogglePowerQuickAsync()
    {
        await ApplyControlAsync(new Dictionary<string, JsonElement>
        {
            ["power"] = JsonSerializer.SerializeToElement(!_status.Power)
        });
    }

    public async Task<string> HandleBridgeMessageAsync(string rawJson)
    {
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;
        var action = root.TryGetProperty("action", out var actEl) ? actEl.GetString() ?? "" : "";
        var requestId = root.TryGetProperty("requestId", out var idEl) ? idEl.GetString() : null;
        var hasPayload = root.TryGetProperty("payload", out var payload);

        try
        {
            object? data = action switch
            {
                "getState" => GetEnvelope(),
                "refresh" => await HandleRefreshActionAsync(),
                "control" when hasPayload => await HandleControlPayloadAsync(payload),
                "setTimer" when hasPayload => HandleSetTimer(payload),
                "cancelTimer" => HandleCancelTimer(),
                "applyPreset" when hasPayload => await HandlePresetActionAsync(payload),
                "getHistory" when hasPayload => await HandleHistoryActionAsync(payload),
                "updateSettings" when hasPayload => await HandleUpdateSettingsAsync(payload),
                "selectDevice" when hasPayload => await HandleSelectDeviceAsync(payload),
                "checkUpdate" => await HandleCheckUpdateAsync(),
                "installUpdate" => await HandleInstallUpdateAsync(),
                "openDashboard" => InvokeAction(RequestOpenDashboard),
                "startLogin" => InvokeAction(RequestOpenAuthLogin),
                "logout" => await HandleLogoutAsync(),
                "quit" => InvokeAction(RequestQuitApp),
                _ => new { ok = true }
            };

            return JsonSerializer.Serialize(new { type = "response", requestId, ok = true, data }, JsonOpts);
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { type = "response", requestId, ok = false, error = ex.Message }, JsonOpts);
        }
    }

    private async Task CheckForUpdatesSilentlyAsync()
    {
        try
        {
            var repo = AutoUpdateService.ResolveRepo(_settings.UpdateRepo);
            if (string.IsNullOrWhiteSpace(repo)) return;
            var info = await _updater.CheckForUpdateAsync(repo);
            BroadcastState();
            if (info.UpdateAvailable && !string.IsNullOrWhiteSpace(info.LatestVersion))
            {
                RequestToast?.Invoke($"Update Breeze v{info.LatestVersion} tersedia di Pengaturan", "info");
            }
        }
        catch
        {
            // Ignore silent background check failures cleanly
        }
    }

    private async Task<AppStateEnvelope> HandleCheckUpdateAsync()
    {
        var info = await _updater.CheckForUpdateAsync(_settings.UpdateRepo);
        BroadcastState();
        if (!string.IsNullOrWhiteSpace(info.Message))
        {
            RequestToast?.Invoke(info.Message, info.Status == "error" ? "error" : "info");
        }
        return GetEnvelope();
    }

    private async Task<AppStateEnvelope> HandleInstallUpdateAsync()
    {
        if (!_updater.CurrentState.UpdateAvailable)
        {
            await _updater.CheckForUpdateAsync(_settings.UpdateRepo);
        }

        if (!_updater.CurrentState.UpdateAvailable)
        {
            BroadcastState();
            RequestToast?.Invoke(_updater.CurrentState.Message ?? "Tidak ada pembaruan tersedia", "info");
            return GetEnvelope();
        }

        var launched = await _updater.DownloadAndLaunchInstallerAsync(_ => BroadcastState());
        BroadcastState();
        if (launched)
        {
            RequestToast?.Invoke($"Menginstal v{_updater.CurrentState.LatestVersion}, Breeze akan restart...", "info");
            _ = Task.Run(async () =>
            {
                await Task.Delay(500);
                RequestQuitApp?.Invoke();
            });
        }
        return GetEnvelope();
    }

    private AppStateEnvelope HandleSetTimer(JsonElement payload)
    {
        var act = payload.TryGetProperty("action", out var aEl) ? aEl.GetString() ?? "off" : "off";
        var mins = payload.TryGetProperty("minutes", out var mEl) && mEl.TryGetInt32(out var parsed) ? parsed : 60;
        mins = Math.Clamp(mins, 1, 720);
        act = string.Equals(act, "on", StringComparison.OrdinalIgnoreCase) ? "on" : "off";

        var target = DateTimeOffset.UtcNow.AddMinutes(mins);
        _timerTargetUtc = target;
        _status.TimerActive = true;
        _status.TimerAction = act;
        _status.TimerDurationMinutes = mins;
        _status.TimerEndIso = target.ToString("O");

        _countdownTimer.Change(TimeSpan.FromMinutes(mins), Timeout.InfiniteTimeSpan);
        BroadcastState();

        var durText = mins >= 60 ? $"{mins / 60} jam{(mins % 60 > 0 ? $" {mins % 60} mnt" : "")}" : $"{mins} menit";
        RequestToast?.Invoke($"Timer aktif: {(act == "on" ? "Nyalakan" : "Matikan")} AC dalam {durText}", "info");
        return GetEnvelope();
    }

    private AppStateEnvelope HandleCancelTimer()
    {
        _timerTargetUtc = null;
        _countdownTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _status.TimerActive = false;
        _status.TimerDurationMinutes = 0;
        _status.TimerEndIso = null;
        BroadcastState();
        RequestToast?.Invoke("Timer dibatalkan", "info");
        return GetEnvelope();
    }

    private async Task OnCountdownTimerElapsedAsync()
    {
        if (!_status.TimerActive || _timerTargetUtc is null) return;
        var shouldTurnOn = string.Equals(_status.TimerAction, "on", StringComparison.OrdinalIgnoreCase);

        _timerTargetUtc = null;
        _status.TimerActive = false;
        _status.TimerDurationMinutes = 0;
        _status.TimerEndIso = null;

        try
        {
            await ApplyControlAsync(new Dictionary<string, JsonElement>
            {
                ["power"] = JsonSerializer.SerializeToElement(shouldTurnOn)
            });
            RequestToast?.Invoke(shouldTurnOn ? "Timer selesai — AC dinyalakan" : "Timer selesai — AC dimatikan", "info");
        }
        catch (Exception ex)
        {
            BroadcastState();
            RequestToast?.Invoke($"Timer gagal dijalankan: {ex.Message}", "error");
        }
    }

    private static object InvokeAction(Action? act)
    {
        act?.Invoke();
        return new { ok = true };
    }

    private async Task<AppStateEnvelope> HandleRefreshActionAsync()
    {
        await RefreshStatusAsync();
        return GetEnvelope();
    }

    private async Task<AppStateEnvelope> HandleLogoutAsync()
    {
        _cloud.Logout();
        _settings.DemoMode = true;
        _storage.SaveSettings(_settings);
        _devices = new List<DeviceInfoModel>
        {
            new() { Id = "demo-hu10ckj", Guid = "demo-cs-hu10ckj", Name = "Panasonic", Model = "CS-HU10CKJ", Group = "Kamar Utama" }
        };
        _status = CreateInitialDemoStatus();
        BroadcastState();
        RequestToast?.Invoke("Logout berhasil — beralih ke Mode Demo", "info");
        return GetEnvelope();
    }

    private async Task<AppStateEnvelope> HandleSelectDeviceAsync(JsonElement payload)
    {
        var guid = payload.TryGetProperty("deviceGuid", out var gEl) ? gEl.GetString() : null;
        if (!string.IsNullOrWhiteSpace(guid))
        {
            _settings.SelectedDeviceGuid = guid;
            _storage.SaveSettings(_settings);
            await RefreshStatusAsync();
        }
        return GetEnvelope();
    }

    private async Task<AppStateEnvelope> HandleUpdateSettingsAsync(JsonElement payload)
    {
        if (payload.TryGetProperty("tarifPerKwh", out var tarifEl) && tarifEl.TryGetDouble(out var tarif) && tarif > 0)
        {
            _settings.TarifPerKwh = Math.Round(tarif, 2);
        }
        if (payload.TryGetProperty("demoMode", out var demoEl) && demoEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            _settings.DemoMode = demoEl.GetBoolean();
        }
        if (payload.TryGetProperty("pollIntervalMinutes", out var pollEl) && pollEl.TryGetInt32(out var mins))
        {
            _settings.PollIntervalMinutes = Math.Clamp(mins, 1, 60);
            _pollTimer.Change(TimeSpan.FromMinutes(_settings.PollIntervalMinutes), TimeSpan.FromMinutes(_settings.PollIntervalMinutes));
        }
        if (payload.TryGetProperty("launchAtStartup", out var startEl) && startEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            _settings.LaunchAtStartup = startEl.GetBoolean();
            Win32Helper.SetLaunchAtStartup(_settings.LaunchAtStartup);
        }
        if (payload.TryGetProperty("updateRepo", out var repoEl) && repoEl.ValueKind == JsonValueKind.String)
        {
            _settings.UpdateRepo = (repoEl.GetString() ?? string.Empty).Trim();
        }

        _storage.SaveSettings(_settings);
        await RefreshStatusAsync(forceDiscover: !_settings.DemoMode);
        return GetEnvelope();
    }

    private async Task<AppStateEnvelope> HandlePresetActionAsync(JsonElement payload)
    {
        var presetId = payload.TryGetProperty("presetId", out var pEl) ? pEl.GetString() : null;
        var preset = _settings.Presets.FirstOrDefault(p => p.Id == presetId);
        if (preset is null) return GetEnvelope();

        var changes = new Dictionary<string, JsonElement>
        {
            ["power"] = JsonSerializer.SerializeToElement(true),
            ["mode"] = JsonSerializer.SerializeToElement(preset.Mode),
            ["targetTemp"] = JsonSerializer.SerializeToElement(preset.TargetTemp),
            ["fanSpeed"] = JsonSerializer.SerializeToElement(preset.FanSpeed),
            ["ecoMode"] = JsonSerializer.SerializeToElement(preset.EcoMode),
            ["aiEco"] = JsonSerializer.SerializeToElement(preset.AiEco),
            ["nanoe"] = JsonSerializer.SerializeToElement(preset.Nanoe),
            ["swingActive"] = JsonSerializer.SerializeToElement(preset.SwingActive)
        };

        await ApplyControlAsync(changes, preset.Id);
        return GetEnvelope();
    }

    private async Task<AppStateEnvelope> HandleControlPayloadAsync(JsonElement payload)
    {
        var map = new Dictionary<string, JsonElement>();
        foreach (var prop in payload.EnumerateObject())
        {
            map[prop.Name] = prop.Value.Clone();
        }

        await ApplyControlAsync(map);
        return GetEnvelope();
    }

    private async Task ApplyControlAsync(Dictionary<string, JsonElement> changes, string? explicitPresetId = null)
    {
        var apiParams = new Dictionary<string, object>();

        if (changes.TryGetValue("power", out var powerEl))
        {
            bool on = powerEl.GetBoolean();
            _status.Power = on;
            apiParams["operate"] = on ? 1 : 0;
        }

        if (changes.TryGetValue("targetTemp", out var tempEl) && tempEl.TryGetDouble(out var temp))
        {
            temp = Math.Clamp(Math.Round(temp * 2) / 2.0, 16.0, 30.0);
            _status.TargetTemp = temp;
            apiParams["temperatureSet"] = temp;
            if (!_status.Power)
            {
                _status.Power = true;
                apiParams["operate"] = 1;
            }
        }

        if (changes.TryGetValue("mode", out var modeEl))
        {
            var mode = modeEl.GetString() ?? "Cool";
            _status.Mode = mode;
            _status.Power = true;
            apiParams["operate"] = 1;

            if (string.Equals(mode, "iAutoX", StringComparison.OrdinalIgnoreCase))
            {
                _status.IAutoX = true;
                apiParams["iAuto"] = 2;
            }
            else
            {
                if (_status.IAutoX) apiParams["iAuto"] = 1;
                _status.IAutoX = false;
                apiParams["operationMode"] = mode switch
                {
                    "Auto" => 0,
                    "Dry" => 1,
                    "Cool" => 2,
                    "Heat" => 3,
                    "Fan" => 4,
                    _ => 2
                };
            }
        }

        if (changes.TryGetValue("fanSpeed", out var fanEl) && fanEl.TryGetInt32(out var fan))
        {
            fan = Math.Clamp(fan, 1, 5);
            _status.FanSpeed = fan;
            apiParams["fanSpeed"] = fan;

            if (!changes.ContainsKey("ecoMode") && !string.Equals(_status.EcoMode, "Auto", StringComparison.OrdinalIgnoreCase))
            {
                _status.EcoMode = "Auto";
                apiParams["ecoMode"] = 0;
            }
        }

        if (changes.TryGetValue("ecoMode", out var ecoEl))
        {
            var ecoMode = ecoEl.GetString() ?? "Auto";
            _status.EcoMode = ecoMode;
            apiParams["ecoMode"] = ecoMode switch
            {
                "Powerful" => 1,
                "Quiet" => 2,
                _ => 0
            };
        }

        if (changes.TryGetValue("aiEco", out var aiEcoEl))
        {
            bool aiEco = aiEcoEl.GetBoolean();
            _status.AiEco = aiEco;
            apiParams["ecoFunctionData"] = aiEco ? 2 : 1;
        }

        if (changes.TryGetValue("nanoe", out var nanoeEl))
        {
            bool nanoe = nanoeEl.GetBoolean();
            _status.Nanoe = nanoe;
            apiParams["nanoe"] = nanoe ? 2 : 1;
        }

        if (changes.TryGetValue("swingActive", out var swingEl))
        {
            bool swing = swingEl.GetBoolean();
            _status.SwingActive = swing;
            _status.SwingUD = swing ? "Swing" : "Mid";
            _status.SwingLR = swing ? "Auto" : "Mid";
            apiParams["fanAutoMode"] = swing ? 0 : 1; // 0=Both Auto, 1=Disabled
            if (!swing)
            {
                apiParams["airSwingUD"] = 2;
                apiParams["airSwingLR"] = 2;
            }
        }

        if (changes.TryGetValue("swingUD", out var udEl) || changes.TryGetValue("swingLR", out var lrEl))
        {
            if (changes.TryGetValue("swingUD", out var udVal))
            {
                _status.SwingUD = udVal.GetString() ?? "Auto";
            }
            if (changes.TryGetValue("swingLR", out var lrVal))
            {
                _status.SwingLR = lrVal.GetString() ?? "Auto";
            }

            bool udAuto = string.Equals(_status.SwingUD, "Auto", StringComparison.OrdinalIgnoreCase);
            bool lrAuto = string.Equals(_status.SwingLR, "Auto", StringComparison.OrdinalIgnoreCase);
            _status.SwingActive = udAuto || lrAuto || string.Equals(_status.SwingUD, "Swing", StringComparison.OrdinalIgnoreCase);

            apiParams["fanAutoMode"] = (udAuto, lrAuto) switch
            {
                (true, true) => 0,   // Both Auto
                (true, false) => 2,  // UD Auto
                (false, true) => 3,  // LR Auto
                _ => 1               // Disabled (manual positions)
            };

            if (!udAuto)
            {
                apiParams["airSwingUD"] = _status.SwingUD switch
                {
                    "Up" => 0,
                    "UpMid" => 3,
                    "Mid" => 2,
                    "DownMid" => 4,
                    "Down" => 1,
                    "Swing" => 5,
                    _ => 2
                };
            }

            if (!lrAuto)
            {
                apiParams["airSwingLR"] = _status.SwingLR switch
                {
                    "Left" => 1,
                    "LeftMid" => 5,
                    "Mid" => 2,
                    "RightMid" => 4,
                    "Right" => 0,
                    _ => 2
                };
            }
        }

        if (changes.TryGetValue("insideCleaning", out var cleanEl))
        {
            bool clean = cleanEl.GetBoolean();
            _status.InsideCleaning = clean;
            apiParams["insideCleaning"] = clean ? 1 : 0;
        }

        _status.ActivePresetId = explicitPresetId ?? MatchPreset(_status);
        _status.LastUpdatedIso = DateTimeOffset.Now.ToString("O");
        _status.LastUpdatedLabel = $"Dibaca {DateTime.Now:HH.mm} {_status.TimezoneLabel}";
        RecordHourlySnapshot(_status);
        BroadcastState();

        if (!_settings.DemoMode && _cloud.IsAuthenticated && apiParams.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(_status.DeviceGuid) || _status.DeviceGuid == "demo-cs-hu10ckj")
            {
                await RefreshStatusAsync(forceDiscover: true);
            }

            if (string.IsNullOrWhiteSpace(_status.DeviceGuid) || _status.DeviceGuid == "demo-cs-hu10ckj")
            {
                throw new InvalidOperationException(_status.LastError ?? "Unit AC belum terhubung. Coba Refresh atau Login ulang di Pengaturan.");
            }

            await _cloud.ControlDeviceAsync(_status.DeviceGuid, apiParams);
        }
    }

    private async Task<HistoryResponseModel> HandleHistoryActionAsync(JsonElement payload)
    {
        var period = payload.TryGetProperty("period", out var pEl) ? pEl.GetString() ?? "day" : "day";
        var dateStr = payload.TryGetProperty("date", out var dEl) ? dEl.GetString() : null;
        var date = DateTime.TryParseExact(dateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : DateTime.Today;

        if (payload.TryGetProperty("tarifPerKwh", out var tEl) && tEl.TryGetDouble(out var customTarif) && customTarif > 0)
        {
            _settings.TarifPerKwh = Math.Round(customTarif, 2);
            _storage.SaveSettings(_settings);
        }

        var tz = GetTimezoneShortName();
        HistoryResponseModel history;

        if (_settings.DemoMode || !_cloud.IsAuthenticated)
        {
            history = GenerateDemoHistory(period, date, _settings.TarifPerKwh, tz);
        }
        else
        {
            history = await _cloud.GetHistoryAsync(_status.DeviceGuid, period, date, _settings.TarifPerKwh, _snapshots, tz);
        }

        if (string.Equals(period, "day", StringComparison.OrdinalIgnoreCase) && date.Date == DateTime.Today)
        {
            ApplyTodayEnergySummary(_status, history);
            BroadcastState();
        }

        HistoryBroadcast?.Invoke(history);
        return history;
    }

    private static void ApplyTodayEnergySummary(AcStatusModel target, HistoryResponseModel hist)
    {
        target.TodayEnergyKwh = hist.TotalEnergyKwh;
        target.TodayEstimatedCostRp = hist.EstimatedCostRp;

        // Bucket 24 hourly slots into 12 crisp 2-hour bars normalized 0..1
        var buckets = new List<double>(12);
        double maxBucket = 0.001;
        for (int i = 0; i < 12; i++)
        {
            double sum = 0;
            int idxA = i * 2;
            int idxB = idxA + 1;
            if (idxA < hist.Points.Count && hist.Points[idxA].EnergyKwh.HasValue) sum += hist.Points[idxA].EnergyKwh!.Value;
            if (idxB < hist.Points.Count && hist.Points[idxB].EnergyKwh.HasValue) sum += hist.Points[idxB].EnergyKwh!.Value;
            buckets.Add(sum);
            if (sum > maxBucket) maxBucket = sum;
        }
        target.TodaySparkline = buckets.Select(v => v <= 0 ? 0.0 : Math.Round(v / maxBucket, 3)).ToList();
    }

    private void RecordHourlySnapshot(AcStatusModel st)
    {
        var key = $"{DateTime.Now:yyyy-MM-dd}:{DateTime.Now:HH}";
        _snapshots[key] = new HourlyStatusSnapshot
        {
            Quiet = string.Equals(st.EcoMode, "Quiet", StringComparison.OrdinalIgnoreCase),
            Eco = st.AiEco,
            TargetTemp = st.TargetTemp,
            RecordedAt = DateTimeOffset.Now
        };
        _storage.SaveSnapshots(_snapshots);
    }

    private string? MatchPreset(AcStatusModel s)
    {
        foreach (var p in _settings.Presets)
        {
            if (s.Power &&
                string.Equals(s.Mode, p.Mode, StringComparison.OrdinalIgnoreCase) &&
                Math.Abs(s.TargetTemp - p.TargetTemp) < 0.01 &&
                s.FanSpeed == p.FanSpeed &&
                string.Equals(s.EcoMode, p.EcoMode, StringComparison.OrdinalIgnoreCase) &&
                s.AiEco == p.AiEco &&
                s.Nanoe == p.Nanoe)
            {
                return p.Id;
            }
        }
        return null;
    }

    private void BroadcastState() => StateBroadcast?.Invoke(GetEnvelope());

    private AcStatusModel CreateInitialDemoStatus()
    {
        var tz = GetTimezoneShortName();
        var model = new AcStatusModel
        {
            Connected = true,
            DemoMode = true,
            Authenticated = false,
            ConnectionLabel = "Mode Demo",
            DeviceGuid = "demo-cs-hu10ckj",
            DeviceName = "Panasonic",
            DeviceModel = "CS-HU10CKJ",
            Power = true,
            Mode = "Cool",
            TargetTemp = 26.0,
            InsideTemp = 26.0,
            OutsideTemp = 30.0,
            FanSpeed = 3,
            EcoMode = "Auto",
            AiEco = true,
            Nanoe = true,
            SwingActive = true,
            SwingUD = "Swing",
            SwingLR = "Auto",
            TimezoneLabel = tz,
            LastUpdatedIso = DateTimeOffset.Now.ToString("O"),
            LastUpdatedLabel = $"Dibaca {DateTime.Now:HH.mm} {tz}"
        };
        ApplyTodayEnergySummary(model, GenerateDemoHistory("day", DateTime.Today, _settings.TarifPerKwh, tz));
        return model;
    }

    private static HistoryResponseModel GenerateDemoHistory(string period, DateTime date, double tarif, string tzLabel)
    {
        var idCulture = new CultureInfo("id-ID");
        bool isMonth = string.Equals(period, "month", StringComparison.OrdinalIgnoreCase);

        if (!isMonth)
        {
            // Realistic hourly profile inspired by a tropical Indonesian day on CS-HU10CKJ
            var seedOffset = (date.Day % 5) * 0.02;
            (double? inside, double? outside, double? target, double? kwh, bool? quiet, bool? eco)[] profile =
            {
                (23.25, 26.33, 26, 0.128, true, true),
                (25.00, null,  26, 0.012, true, true),
                (25.00, null,  26, 0.010, true, true),
                (25.00, null,  26, 0.005, true, true),
                (25.00, null,  26, 0.001, true, true),
                (25.00, null,  26, 0.001, true, true),
                (25.00, null,  26, 0.001, null, null),
                (26.50, null,  26, 0.001, null, null),
                (28.75, null,  26, 0.001, null, null),
                (30.75, null,  26, 0.001, null, null),
                (30.75, 34.50, 26, 0.215, false, true),
                (28.00, 34.80, 26, 0.665, false, false),
                (27.25, 34.80, 26, 0.662, false, true),
                (26.00, 34.00, 26, 0.168, true, true),
                (27.00, 29.40, 26, 0.312, true, true),
                (27.00, 30.00, 26, 0.241, true, true),
                (null,  null,  null, null, null, null),
                (null,  null,  null, null, null, null),
                (null,  null,  null, null, null, null),
                (null,  null,  null, null, null, null),
                (null,  null,  null, null, null, null),
                (null,  null,  null, null, null, null),
                (null,  null,  null, null, null, null),
                (null,  null,  null, null, null, null)
            };

            var points = new List<HistoryPointModel>();
            double total = 0;
            int count = 0;

            for (int h = 0; h < 24; h++)
            {
                var p = profile[h];
                double? energy = p.kwh.HasValue ? Math.Round(Math.Max(0.001, p.kwh.Value + (p.kwh.Value > 0.1 ? seedOffset : 0)), 3) : null;
                if (energy.HasValue)
                {
                    total += energy.Value;
                    count++;
                }

                points.Add(new HistoryPointModel
                {
                    Index = h,
                    Label = $"{h:00}.00",
                    ShortLabel = $"{h:00}",
                    FullLabel = $"Jam {h:00}.00 {tzLabel}",
                    InsideTemp = p.inside,
                    OutsideTemp = p.outside,
                    TargetTemp = p.target,
                    Quiet = p.quiet,
                    Eco = p.eco,
                    EnergyKwh = energy,
                    CostRp = energy.HasValue ? Math.Round(energy.Value * tarif, 2) : null
                });
            }

            return new HistoryResponseModel
            {
                Period = "day",
                Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                DateFormatted = date.ToString("d MMMM yyyy", idCulture),
                TimezoneLabel = tzLabel,
                TarifPerKwh = tarif,
                TotalEnergyKwh = Math.Round(total, 3),
                EstimatedCostRp = Math.Round(total * tarif, 2),
                EnergyAvailableCount = count,
                TotalSlotCount = 24,
                IsDemo = true,
                Points = points
            };
        }
        else
        {
            int daysInMonth = DateTime.DaysInMonth(date.Year, date.Month);
            int maxDay = (date.Year == DateTime.Today.Year && date.Month == DateTime.Today.Month)
                ? DateTime.Today.Day
                : daysInMonth;

            var points = new List<HistoryPointModel>();
            double total = 0;
            int count = 0;
            var rng = new Random(date.Year * 100 + date.Month);

            for (int d = 1; d <= daysInMonth; d++)
            {
                bool hasData = d <= maxDay;
                double? energy = hasData ? Math.Round(1.8 + rng.NextDouble() * 3.1, 3) : null;
                double? inside = hasData ? Math.Round(25.2 + rng.NextDouble() * 2.1, 2) : null;
                double? outside = hasData ? Math.Round(29.8 + rng.NextDouble() * 4.5, 2) : null;
                double? target = hasData ? 26.0 : null;

                if (energy.HasValue)
                {
                    total += energy.Value;
                    count++;
                }

                points.Add(new HistoryPointModel
                {
                    Index = d - 1,
                    Label = $"{d:00} {date.ToString("MMM", idCulture)}",
                    ShortLabel = $"{d:00}",
                    FullLabel = $"{d:00} {date.ToString("MMMM yyyy", idCulture)}",
                    InsideTemp = inside,
                    OutsideTemp = outside,
                    TargetTemp = target,
                    Quiet = hasData ? (d % 2 == 0) : null,
                    Eco = hasData ? true : null,
                    EnergyKwh = energy,
                    CostRp = energy.HasValue ? Math.Round(energy.Value * tarif, 2) : null
                });
            }

            return new HistoryResponseModel
            {
                Period = "month",
                Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                DateFormatted = date.ToString("MMMM yyyy", idCulture),
                TimezoneLabel = tzLabel,
                TarifPerKwh = tarif,
                TotalEnergyKwh = Math.Round(total, 3),
                EstimatedCostRp = Math.Round(total * tarif, 2),
                EnergyAvailableCount = count,
                TotalSlotCount = daysInMonth,
                IsDemo = true,
                Points = points
            };
        }
    }

    private static string GetTimezoneShortName()
    {
        var offset = TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalHours;
        return offset switch
        {
            7 => "WIB",
            8 => "WITA",
            9 => "WIT",
            _ => $"UTC{(offset >= 0 ? "+" : "")}{offset:0.#}"
        };
    }

    public void Dispose()
    {
        _pollTimer.Dispose();
        _countdownTimer.Dispose();
        _updateTimer.Dispose();
        _updater.Dispose();
        _cloud.Dispose();
        _syncLock.Dispose();
    }
}
