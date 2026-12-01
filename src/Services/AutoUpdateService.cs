using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Breeze.Models;

namespace Breeze.Services;

/// <summary>
/// Checks GitHub Releases for newer Breeze versions and performs a safe,
/// atomic 1-click self-update & restart on Windows without touching user
/// settings or encrypted Panasonic session tokens stored in %LOCALAPPDATA%\Breeze.
/// </summary>
public sealed class AutoUpdateService : IDisposable
{
    public const string DefaultGitHubRepo = "pipskiyy/breeze-windows";

    private readonly HttpClient _http;
    private UpdateInfoModel _state;

    public UpdateInfoModel CurrentState => _state;

    public AutoUpdateService(string? configuredRepo = null)
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Breeze-Windows-Updater", GetCurrentVersionString()));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        _state = new UpdateInfoModel
        {
            CurrentVersion = GetCurrentVersionString(),
            Repo = ResolveRepo(configuredRepo),
            Status = "idle"
        };
    }

    public static string GetCurrentVersionString()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        if (ver is null) return "1.0.0";
        return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
    }

    public static string ResolveRepo(string? configuredRepo)
    {
        if (!string.IsNullOrWhiteSpace(configuredRepo)) return configuredRepo.Trim();
        return DefaultGitHubRepo;
    }

    public async Task<UpdateInfoModel> CheckForUpdateAsync(string? configuredRepo = null, CancellationToken ct = default)
    {
        var repo = ResolveRepo(configuredRepo);
        var currentVerStr = GetCurrentVersionString();

        _state = new UpdateInfoModel
        {
            CurrentVersion = currentVerStr,
            Repo = repo,
            Status = "checking",
            Message = "Memeriksa pembaruan..."
        };

        if (string.IsNullOrWhiteSpace(repo) || !repo.Contains('/'))
        {
            _state.Status = "unconfigured";
            _state.Message = "Repo GitHub belum dikonfigurasi.";
            return _state;
        }

        try
        {
            var url = $"https://api.github.com/repos/{repo}/releases/latest";
            using var resp = await _http.GetAsync(url, ct);

            if ((int)resp.StatusCode == 404)
            {
                _state.Status = "up_to_date";
                _state.LatestVersion = currentVerStr;
                _state.UpdateAvailable = false;
                _state.Message = "Belum ada rilis terbaru di GitHub.";
                return _state;
            }

            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
            var normalizedLatest = tagName.TrimStart('v', 'V').Trim();
            var releaseUrl = root.TryGetProperty("html_url", out var htmlEl) ? htmlEl.GetString() : null;
            var releaseNotes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() : null;

            string? zipUrl = null;
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                    var dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() : null;
                    if (string.IsNullOrWhiteSpace(dl)) continue;

                    if (name.Equals("Breeze-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                    {
                        zipUrl = dl;
                        break;
                    }
                    if (zipUrl is null && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        zipUrl = dl;
                    }
                }
            }

            bool isNewer = CompareSemVer(normalizedLatest, currentVerStr) > 0;
            _state = new UpdateInfoModel
            {
                CurrentVersion = currentVerStr,
                LatestVersion = string.IsNullOrWhiteSpace(normalizedLatest) ? currentVerStr : normalizedLatest,
                UpdateAvailable = isNewer && !string.IsNullOrWhiteSpace(zipUrl),
                DownloadUrl = zipUrl,
                ReleaseUrl = releaseUrl,
                ReleaseNotes = releaseNotes,
                Repo = repo,
                Status = isNewer && !string.IsNullOrWhiteSpace(zipUrl) ? "available" : "up_to_date",
                Message = isNewer && !string.IsNullOrWhiteSpace(zipUrl)
                    ? $"Versi v{normalizedLatest} tersedia"
                    : $"Sudah versi terbaru (v{currentVerStr})"
            };
        }
        catch (Exception ex)
        {
            _state = new UpdateInfoModel
            {
                CurrentVersion = currentVerStr,
                Repo = repo,
                Status = "error",
                Message = $"Gagal cek update: {ex.Message}"
            };
        }

        return _state;
    }

    public async Task<bool> DownloadAndLaunchInstallerAsync(Action<UpdateInfoModel>? onProgress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_state.DownloadUrl))
        {
            throw new InvalidOperationException("URL download update belum tersedia. Coba cek pembaruan terlebih dahulu.");
        }

        _state.Status = "downloading";
        _state.Message = $"Mengunduh Breeze v{_state.LatestVersion}...";
        onProgress?.Invoke(_state);

        var tempRoot = Path.Combine(Path.GetTempPath(), "BreezeUpdate");
        if (Directory.Exists(tempRoot))
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
        Directory.CreateDirectory(tempRoot);

        var zipPath = Path.Combine(tempRoot, "Breeze-win-x64.zip");
        var extractDir = Path.Combine(tempRoot, "extracted");

        using (var resp = await _http.GetAsync(_state.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(zipPath);
            await src.CopyToAsync(dst, ct);
        }

        _state.Status = "installing";
        _state.Message = "Menerapkan pembaruan & restart...";
        onProgress?.Invoke(_state);

        ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

        // Locate directory containing Breeze.exe (handles both flat zip and single nested folder zip)
        var payloadDir = extractDir;
        if (!File.Exists(Path.Combine(payloadDir, "Breeze.exe")))
        {
            var nestedExe = Directory.GetFiles(extractDir, "Breeze.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (nestedExe is null)
            {
                throw new InvalidOperationException("File Breeze.exe tidak ditemukan di dalam paket update.");
            }
            payloadDir = Path.GetDirectoryName(nestedExe)!;
        }

        var targetDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var currentPid = Environment.ProcessId;
        var scriptPath = Path.Combine(tempRoot, "apply_update.cmd");

        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("setlocal");
        sb.AppendLine("set /a tries=0");
        sb.AppendLine(":waitloop");
        sb.AppendLine($"tasklist /FI \"PID eq {currentPid}\" 2>NUL | find /I \"{currentPid}\" >NUL");
        sb.AppendLine("if %ERRORLEVEL%==0 (");
        sb.AppendLine("  set /a tries+=1");
        sb.AppendLine("  if %tries% GEQ 30 goto copyfiles");
        sb.AppendLine("  timeout /t 1 /nobreak >NUL");
        sb.AppendLine("  goto waitloop");
        sb.AppendLine(")");
        sb.AppendLine(":copyfiles");
        sb.AppendLine("timeout /t 1 /nobreak >NUL");
        sb.AppendLine($"robocopy \"{payloadDir}\" \"{targetDir}\" /E /R:5 /W:1 /NFL /NDL /NJH /NJS /NC /NS >NUL");
        sb.AppendLine($"start \"\" \"{Path.Combine(targetDir, "Breeze.exe")}\"");
        sb.AppendLine($"rmdir /s /q \"{tempRoot}\" >NUL 2>&1");
        sb.AppendLine("endlocal");

        await File.WriteAllTextAsync(scriptPath, sb.ToString(), new UTF8Encoding(false), ct);

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"\"{scriptPath}\"\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });

        return true;
    }

    private static int CompareSemVer(string a, string b)
    {
        static int[] Parse(string s) => s
            .Split('-', '+')[0]
            .Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => int.TryParse(p, out var n) ? n : 0)
            .ToArray();

        var pa = Parse(a);
        var pb = Parse(b);
        int len = Math.Max(pa.Length, pb.Length);
        for (int i = 0; i < len; i++)
        {
            int va = i < pa.Length ? pa[i] : 0;
            int vb = i < pb.Length ? pb[i] : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;
    }

    public void Dispose()
    {
        _http.Dispose();
    }
}
