using System.Text.Json.Serialization;

namespace Breeze.Models;

public sealed class DeviceInfoModel
{
    public string Id { get; set; } = string.Empty;
    public string Guid { get; set; } = string.Empty;
    public string Name { get; set; } = "Panasonic";
    public string Model { get; set; } = "CS-HU10CKJ";
    public string Group { get; set; } = "Rumah";
}

public sealed class AcStatusModel
{
    public bool Connected { get; set; } = true;
    public bool DemoMode { get; set; } = true;
    public bool Authenticated { get; set; }
    public string ConnectionLabel { get; set; } = "Terhubung";
    public string DeviceGuid { get; set; } = "demo-cs-hu10ckj";
    public string DeviceName { get; set; } = "Panasonic";
    public string DeviceModel { get; set; } = "CS-HU10CKJ";

    public bool Power { get; set; } = true;
    /// <summary>Auto, Dry, Cool, Heat, Fan, iAutoX</summary>
    public string Mode { get; set; } = "Cool";
    public double TargetTemp { get; set; } = 26.0;
    public double? InsideTemp { get; set; } = 26.0;
    public double? OutsideTemp { get; set; } = 30.0;

    /// <summary>1..5=Level 1..5</summary>
    public int FanSpeed { get; set; } = 3;
    /// <summary>Auto (Normal) or Quiet</summary>
    public string EcoMode { get; set; } = "Auto";
    /// <summary>AI ECO (ecoFunctionData)</summary>
    public bool AiEco { get; set; } = true;
    /// <summary>nanoe X toggle</summary>
    public bool Nanoe { get; set; } = true;
    /// <summary>Vertical swing active (Auto/Swing) or fixed position</summary>
    public bool SwingActive { get; set; } = true;
    /// <summary>Auto, Up, UpMid, Mid, DownMid, Down, Swing</summary>
    public string SwingUD { get; set; } = "Swing";
    /// <summary>Auto, Left, LeftMid, Mid, RightMid, Right</summary>
    public string SwingLR { get; set; } = "Auto";
    public bool IAutoX { get; set; }
    public bool InsideCleaning { get; set; }

    /// <summary>Countdown timer state</summary>
    public bool TimerActive { get; set; }
    /// <summary>"off" (Matikan) or "on" (Nyalakan)</summary>
    public string TimerAction { get; set; } = "off";
    public int TimerDurationMinutes { get; set; }
    public string? TimerEndIso { get; set; }

    /// <summary>Today energy mini-card telemetry</summary>
    public double? TodayEnergyKwh { get; set; }
    public double? TodayEstimatedCostRp { get; set; }
    public List<double> TodaySparkline { get; set; } = new();

    public string? ActivePresetId { get; set; }
    public string LastUpdatedIso { get; set; } = DateTimeOffset.Now.ToString("O");
    public string LastUpdatedLabel { get; set; } = string.Empty;
    public string TimezoneLabel { get; set; } = "WIB";
    public bool IsSyncing { get; set; }
    public string? LastError { get; set; }
}

public sealed class HistoryPointModel
{
    public int Index { get; set; }
    public string Label { get; set; } = string.Empty;
    public string ShortLabel { get; set; } = string.Empty;
    public string FullLabel { get; set; } = string.Empty;
    public double? InsideTemp { get; set; }
    public double? OutsideTemp { get; set; }
    public double? TargetTemp { get; set; }
    public bool? Quiet { get; set; }
    public bool? Eco { get; set; }
    public double? EnergyKwh { get; set; }
    public double? CostRp { get; set; }
}

public sealed class HistoryResponseModel
{
    /// <summary>"day" (Per jam) or "month" (Per hari)</summary>
    public string Period { get; set; } = "day";
    /// <summary>yyyy-MM-dd</summary>
    public string Date { get; set; } = DateTime.Now.ToString("yyyy-MM-dd");
    public string DateFormatted { get; set; } = string.Empty;
    public string TimezoneLabel { get; set; } = "WIB";
    public double TarifPerKwh { get; set; } = 1699.53;
    public double TotalEnergyKwh { get; set; }
    public double EstimatedCostRp { get; set; }
    public int EnergyAvailableCount { get; set; }
    public int TotalSlotCount { get; set; } = 24;
    public bool IsDemo { get; set; }
    public List<HistoryPointModel> Points { get; set; } = new();
}

public sealed class PresetModel
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Mode { get; set; } = "Cool";
    public double TargetTemp { get; set; } = 26.0;
    public int FanSpeed { get; set; } = 3;
    public string EcoMode { get; set; } = "Auto";
    public bool AiEco { get; set; }
    public bool Nanoe { get; set; } = true;
    public bool SwingActive { get; set; } = true;
}

public sealed class HourlyStatusSnapshot
{
    public bool Quiet { get; set; }
    public bool Eco { get; set; }
    public double? TargetTemp { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}

public sealed class AppSettingsModel
{
    public double TarifPerKwh { get; set; } = 1699.53;
    public string? SelectedDeviceGuid { get; set; }
    public bool DemoMode { get; set; } = true;
    public int PollIntervalMinutes { get; set; } = 5;
    public bool LaunchAtStartup { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public string UpdateRepo { get; set; } = string.Empty;
    public List<PresetModel> Presets { get; set; } = CreateDefaultPresets();

    public static List<PresetModel> CreateDefaultPresets() => new()
    {
        new PresetModel
        {
            Id = "sleep",
            Name = "Tidur Nyaman",
            Description = "26 °C · Quiet · AI ECO · nanoe X",
            Mode = "Cool",
            TargetTemp = 26.0,
            FanSpeed = 2,
            EcoMode = "Quiet",
            AiEco = true,
            Nanoe = true,
            SwingActive = false
        },
        new PresetModel
        {
            Id = "work",
            Name = "Kerja Fokus",
            Description = "25 °C · Level 3 · AI ECO · Swing",
            Mode = "Cool",
            TargetTemp = 25.0,
            FanSpeed = 3,
            EcoMode = "Auto",
            AiEco = true,
            Nanoe = true,
            SwingActive = true
        },
        new PresetModel
        {
            Id = "turbo",
            Name = "Cepat Dingin",
            Description = "22 °C · Level 5 · Swing",
            Mode = "Cool",
            TargetTemp = 22.0,
            FanSpeed = 5,
            EcoMode = "Auto",
            AiEco = false,
            Nanoe = true,
            SwingActive = true
        },
        new PresetModel
        {
            Id = "eco",
            Name = "Hemat Daya",
            Description = "27 °C · Level 1 · AI ECO",
            Mode = "Cool",
            TargetTemp = 27.0,
            FanSpeed = 1,
            EcoMode = "Auto",
            AiEco = true,
            Nanoe = true,
            SwingActive = true
        },
        new PresetModel
        {
            Id = "purify",
            Name = "Murni Udara",
            Description = "Fan Mode · nanoe X · Quiet",
            Mode = "Fan",
            TargetTemp = 26.0,
            FanSpeed = 2,
            EcoMode = "Quiet",
            AiEco = false,
            Nanoe = true,
            SwingActive = true
        }
    };
}

public sealed class SessionTokens
{
    public string? AccessToken { get; set; }
    public string? RefreshToken { get; set; }
    public long ExpiresAtUnix { get; set; }
    public string? Scope { get; set; }
    public string? ClientId { get; set; }
    public string? AppVersion { get; set; }
    public DateTimeOffset? AppVersionUpdatedAt { get; set; }

    [JsonIgnore]
    public bool HasTokens => !string.IsNullOrWhiteSpace(AccessToken) && !string.IsNullOrWhiteSpace(RefreshToken);

    [JsonIgnore]
    public bool IsAccessTokenExpired =>
        string.IsNullOrWhiteSpace(AccessToken) ||
        DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= ExpiresAtUnix - 120;
}

public sealed class UpdateInfoModel
{
    public string CurrentVersion { get; set; } = "1.0.0";
    public string? LatestVersion { get; set; }
    public bool UpdateAvailable { get; set; }
    public string? DownloadUrl { get; set; }
    public string? ReleaseUrl { get; set; }
    public string? ReleaseNotes { get; set; }
    public string Repo { get; set; } = string.Empty;
    /// <summary>idle | checking | available | up_to_date | downloading | installing | unconfigured | error</summary>
    public string Status { get; set; } = "idle";
    public string? Message { get; set; }
}

public sealed class AppStateEnvelope
{
    public AcStatusModel Status { get; set; } = new();
    public List<DeviceInfoModel> Devices { get; set; } = new();
    public AppSettingsModel Settings { get; set; } = new();
    public UpdateInfoModel Update { get; set; } = new();
}
