using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Serilog;

namespace TtsStreamSupporter.Services;

public sealed class UpdateReleaseInfo
{
    public string TagName { get; init; } = string.Empty;
    public string ReleaseName { get; init; } = string.Empty;
    public Version Version { get; init; } = new(0, 0, 0, 0);
    public string VersionDisplay { get; init; } = string.Empty;
    public string Changelog { get; init; } = string.Empty;
    public DateTimeOffset? PublishedAt { get; init; }
    public string HtmlUrl { get; init; } = UpdateService.ReleasesPageUrl;
    public string? AssetName { get; init; }
    public string? DownloadUrl { get; init; }
    public long AssetSizeBytes { get; init; }
    public bool IsUpdateAvailable { get; init; }
}

public sealed class UpdateDownloadProgress
{
    public long DownloadedBytes { get; init; }
    public long TotalBytes { get; init; }
    public double Percentage => TotalBytes > 0 ? Math.Clamp(DownloadedBytes * 100.0 / TotalBytes, 0, 100) : 0;
}

public sealed class UpdateService
{
    public const string ReleasesPageUrl = "https://github.com/mytyn45/TtsStreamSupporter/releases";
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/mytyn45/TtsStreamSupporter/releases/latest";
    private const string AllReleasesApiUrl = "https://api.github.com/repos/mytyn45/TtsStreamSupporter/releases?per_page=10";

    private static readonly Regex VersionRegex = new(@"(\d+(?:\.\d+){1,3})", RegexOptions.Compiled);

    private static readonly HttpClient ApiHttpClient = CreateApiClient();
    private static readonly HttpClient DownloadHttpClient = CreateDownloadClient();

    private static HttpClient CreateApiClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TtsStreamSupporter", GetCurrentVersionText()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static HttpClient CreateDownloadClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(20)
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TtsStreamSupporter", GetCurrentVersionText()));
        return client;
    }

    public static Version GetCurrentVersion()
    {
        var asmVersion = typeof(UpdateService).Assembly.GetName().Version;
        if (asmVersion != null)
        {
            return NormalizeVersion(asmVersion);
        }

        return new Version(1, 0, 0, 0);
    }

    public static string GetCurrentVersionText()
    {
        return FormatVersion(GetCurrentVersion());
    }

    public static Version NormalizeVersion(Version v)
    {
        return new Version(
            Math.Max(0, v.Major),
            Math.Max(0, v.Minor),
            Math.Max(0, v.Build),
            Math.Max(0, v.Revision));
    }

    public static string FormatVersion(Version v)
    {
        var norm = NormalizeVersion(v);
        if (norm.Revision > 0)
            return $"{norm.Major}.{norm.Minor}.{norm.Build}.{norm.Revision}";
        if (norm.Build > 0)
            return $"{norm.Major}.{norm.Minor}.{norm.Build}";
        return $"{norm.Major}.{norm.Minor}";
    }

    public static bool TryExtractVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var match = VersionRegex.Match(text);
        if (!match.Success)
            return false;

        if (Version.TryParse(match.Groups[1].Value, out var parsed))
        {
            version = NormalizeVersion(parsed);
            return true;
        }

        return false;
    }

    public async Task<UpdateReleaseInfo?> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        using var response = await ApiHttpClient.GetAsync(LatestReleaseApiUrl, ct);

        if (response.IsSuccessStatusCode)
        {
            string json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            return ParseReleaseElement(doc.RootElement);
        }

        // Fallback: если нет релизов без флага prerelease, проверяем список релизов
        using var listResponse = await ApiHttpClient.GetAsync(AllReleasesApiUrl, ct);
        listResponse.EnsureSuccessStatusCode();

        string listJson = await listResponse.Content.ReadAsStringAsync(ct);
        using var listDoc = JsonDocument.Parse(listJson);
        if (listDoc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var elem in listDoc.RootElement.EnumerateArray())
            {
                if (elem.TryGetProperty("draft", out var draftProp) && draftProp.GetBoolean())
                    continue;

                return ParseReleaseElement(elem);
            }
        }

        return null;
    }

    private static UpdateReleaseInfo ParseReleaseElement(JsonElement el)
    {
        string tagName = el.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? "" : "";
        string releaseName = el.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? "" : "";
        string body = el.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() ?? "" : "";
        string htmlUrl = el.TryGetProperty("html_url", out var urlProp) ? urlProp.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;

        DateTimeOffset? publishedAt = null;
        if (el.TryGetProperty("published_at", out var pubProp) &&
            pubProp.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(pubProp.GetString(), out var parsedDate))
        {
            publishedAt = parsedDate.ToLocalTime();
        }

        if (!TryExtractVersion(tagName, out var remoteVersion))
        {
            TryExtractVersion(releaseName, out remoteVersion);
        }

        string? assetName = null;
        string? downloadUrl = null;
        long assetSize = 0;

        if (el.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
        {
            var assets = assetsProp.EnumerateArray().ToList();

            // 1. Ищем .exe ассет (предпочтительно TtsStreamSupporter.exe)
            JsonElement? chosen = null;
            foreach (var a in assets)
            {
                string aName = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (aName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    aName.Contains("TtsStreamSupporter", StringComparison.OrdinalIgnoreCase))
                {
                    chosen = a;
                    break;
                }
            }

            chosen ??= assets.FirstOrDefault(a =>
                a.TryGetProperty("name", out var n) &&
                (n.GetString()?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ?? false));

            if (chosen.HasValue && chosen.Value.ValueKind == JsonValueKind.Undefined)
                chosen = null;

            // 2. Если .exe нет, ищем .zip архив
            chosen ??= assets.FirstOrDefault(a =>
                a.TryGetProperty("name", out var n) &&
                (n.GetString()?.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ?? false));

            if (chosen.HasValue && chosen.Value.ValueKind != JsonValueKind.Undefined)
            {
                var asset = chosen.Value;
                assetName = asset.TryGetProperty("name", out var an) ? an.GetString() : null;
                downloadUrl = asset.TryGetProperty("browser_download_url", out var dl) ? dl.GetString() : null;
                assetSize = asset.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var sVal) ? sVal : 0;
            }
        }

        var currentVersion = GetCurrentVersion();
        bool isNewer = remoteVersion > currentVersion;

        string cleanChangelog = string.IsNullOrWhiteSpace(body)
            ? "Описание изменений не указано."
            : body.Replace("\r\n", "\n").Trim();

        return new UpdateReleaseInfo
        {
            TagName = tagName,
            ReleaseName = string.IsNullOrWhiteSpace(releaseName) ? tagName : releaseName,
            Version = remoteVersion,
            VersionDisplay = FormatVersion(remoteVersion),
            Changelog = cleanChangelog,
            PublishedAt = publishedAt,
            HtmlUrl = htmlUrl,
            AssetName = assetName,
            DownloadUrl = downloadUrl,
            AssetSizeBytes = assetSize,
            IsUpdateAvailable = isNewer
        };
    }

    public async Task DownloadAndInstallAsync(
        UpdateReleaseInfo release,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(release.DownloadUrl))
        {
            throw new InvalidOperationException("У данного релиза отсутствует файл для автоматической загрузки.");
        }

        string stagingDir = Path.Combine(Path.GetTempPath(), "TtsStreamSupporter_Update");
        if (Directory.Exists(stagingDir))
        {
            try { Directory.Delete(stagingDir, true); } catch { }
        }
        Directory.CreateDirectory(stagingDir);

        string safeFileName = string.IsNullOrWhiteSpace(release.AssetName)
            ? "TtsStreamSupporter_New.exe"
            : Path.GetFileName(release.AssetName);

        string downloadedFilePath = Path.Combine(stagingDir, safeFilePathName(safeFileName));

        Log.Information("[Система] Скачивание обновления {Version} с {Url}...", release.VersionDisplay, release.DownloadUrl);

        using (var response = await DownloadHttpClient.GetAsync(
            release.DownloadUrl,
            HttpCompletionOption.ResponseHeadersRead,
            ct))
        {
            response.EnsureSuccessStatusCode();

            long totalBytes = response.Content.Headers.ContentLength ?? release.AssetSizeBytes;
            await using var networkStream = await response.Content.ReadAsStreamAsync(ct);
            await using var fileStream = new FileStream(downloadedFilePath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true);

            var buffer = new byte[65536];
            long totalRead = 0;
            var sw = Stopwatch.StartNew();

            while (true)
            {
                int read = await networkStream.ReadAsync(buffer, ct);
                if (read <= 0)
                    break;

                await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                totalRead += read;

                if (sw.ElapsedMilliseconds >= 50 || totalRead == totalBytes)
                {
                    sw.Restart();
                    progress?.Report(new UpdateDownloadProgress
                    {
                        DownloadedBytes = totalRead,
                        TotalBytes = totalBytes
                    });
                }
            }
        }

        var fileInfo = new FileInfo(downloadedFilePath);
        if (!fileInfo.Exists || fileInfo.Length == 0)
        {
            throw new IOException("Скачанный файл обновления пуст или повреждён.");
        }

        // Определяем целевую папку и путь к текущему исполняемому файлу
        string? processPath = Environment.ProcessPath;
        string targetDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string targetExePath;

        if (!string.IsNullOrWhiteSpace(processPath) &&
            !string.Equals(Path.GetFileName(processPath), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            targetExePath = processPath;
            targetDir = Path.GetDirectoryName(processPath) ?? targetDir;
        }
        else
        {
            targetExePath = Path.Combine(targetDir, "TtsStreamSupporter.exe");
        }

        bool isZip = downloadedFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        string sourceForCopy;

        if (isZip)
        {
            string extractDir = Path.Combine(stagingDir, "extracted");
            ZipFile.ExtractToDirectory(downloadedFilePath, extractDir, overwriteFiles: true);
            sourceForCopy = extractDir;
        }
        else
        {
            sourceForCopy = downloadedFilePath;
        }

        string scriptPath = Path.Combine(stagingDir, "apply_update.ps1");
        int currentPid = Environment.ProcessId;

        string psScript = BuildPowerShellUpdateScript(
            currentPid,
            sourceForCopy,
            targetDir,
            targetExePath,
            isZip,
            stagingDir);

        // Записываем в UTF-8 с BOM, чтобы Windows PowerShell 5.1 корректно читал кириллицу в путях
        await File.WriteAllTextAsync(scriptPath, psScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);

        Log.Information("[Система] Обновление скачано. Запуск скрипта установки и перезапуск программы...");

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });

        Dispatcher.UIThread.Post(() =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
            else
            {
                Environment.Exit(0);
            }
        });
    }

    private static string safeFilePathName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }
        return name;
    }

    private static string EscapePsSingleQuoted(string value) => value.Replace("'", "''");

    private static string BuildPowerShellUpdateScript(
        int pidToWait,
        string sourcePath,
        string targetDir,
        string targetExePath,
        bool isZip,
        string stagingDir)
    {
        string src = EscapePsSingleQuoted(sourcePath);
        string dstDir = EscapePsSingleQuoted(targetDir);
        string dstExe = EscapePsSingleQuoted(targetExePath);
        string stage = EscapePsSingleQuoted(stagingDir);
        string isZipBool = isZip ? "$true" : "$false";

        return $$"""
$ErrorActionPreference = 'SilentlyContinue'
$pidToWait = {{pidToWait}}
$sourcePath = '{{src}}'
$targetDir = '{{dstDir}}'
$targetExe = '{{dstExe}}'
$stagingDir = '{{stage}}'
$isZip = {{isZipBool}}

try {
    Wait-Process -Id $pidToWait -Timeout 20 -ErrorAction SilentlyContinue
} catch {}

Start-Sleep -Milliseconds 600

for ($i = 0; $i -lt 25; $i++) {
    $Error.Clear()
    if ($isZip) {
        Copy-Item -Path (Join-Path $sourcePath '*') -Destination $targetDir -Recurse -Force -ErrorAction Stop
    } else {
        Copy-Item -LiteralPath $sourcePath -Destination $targetExe -Force -ErrorAction Stop
    }
    if ($Error.Count -eq 0) {
        break
    }
    Start-Sleep -Milliseconds 500
}

if (Test-Path -LiteralPath $targetExe) {
    Start-Process -FilePath $targetExe -WorkingDirectory $targetDir
}

Start-Sleep -Seconds 2
Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
""";
    }
}
