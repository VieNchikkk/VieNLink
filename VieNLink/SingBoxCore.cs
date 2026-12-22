using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VieNLink;

/// <summary>
/// Ядро sing-box: поиск установленного exe или загрузка официального релиза.
/// Прямые ссылки GitHub в РФ часто недоступны, поэтому пробуем зеркала по очереди.
/// </summary>
internal static class SingBoxCore
{
    public const string Version = "1.14.4";

    /// <summary>
    /// Контрольные суммы проверенных zip-архивов ядра (SHA-256). Зеркала — сторонние
    /// прокси: без этой проверки подменённый sing-box.exe запустился бы с первого
    /// же `VerifyAsync`. Для новых версий хэш берётся из digest ассета GitHub API.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> KnownZipSha256 =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["1.14.4"] = "99185D75D314A07DBBA4A130C8AD986CBEB629A07927975636B341CA61F991DF",
            ["1.14.10"] = "D7511909646E200C4E37CA518755D9C111D890EB41DB7314E88C92C5F8005A77",
        };

    /// <summary>Зеркала для скачивания конкретной версии: GitHub и два прокси-зеркала.</summary>
    public static IEnumerable<string> DownloadUrls(string version) => new[]
    {
        $"https://github.com/SagerNet/sing-box/releases/download/v{version}/sing-box-{version}-windows-amd64.zip",
        $"https://ghfast.top/https://github.com/SagerNet/sing-box/releases/download/v{version}/sing-box-{version}-windows-amd64.zip",
        $"https://gh-proxy.com/https://github.com/SagerNet/sing-box/releases/download/v{version}/sing-box-{version}-windows-amd64.zip",
    };

    /// <summary>Адреса проверки последней версии; GitHub API и зеркало, если первое закрыто.</summary>
    private static readonly string[] LatestVersionUrls =
    {
        "https://api.github.com/repos/SagerNet/sing-box/releases/latest",
        "https://ghfast.top/https://api.github.com/repos/SagerNet/sing-box/releases/latest",
    };

    /// <summary>
    /// Ядро ищется сначала рядом с приложением (папка core в релизе), затем в данных пользователя.
    /// </summary>
    public static string ExecutablePath
    {
        get
        {
            if (File.Exists(AppPaths.SingBoxPath))
            {
                return AppPaths.SingBoxPath;
            }

            var bundled = Path.Combine(AppContext.BaseDirectory, "core", "sing-box.exe");
            return File.Exists(bundled) ? bundled : AppPaths.SingBoxPath;
        }
    }

    public static bool IsInstalled => File.Exists(ExecutablePath);

    /// <summary>TUN-режиму нужен wintun.dll рядом с sing-box.exe.</summary>
    public static string WintunPath => Path.Combine(Path.GetDirectoryName(ExecutablePath) ?? AppPaths.CoreDirectory, "wintun.dll");

    public static bool IsWintunInstalled => File.Exists(WintunPath);

    /// <summary>Скачивает wintun.dll (около 750 КБ) для TUN-режима.</summary>
    public static async Task EnsureWintunAsync(IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (IsWintunInstalled)
        {
            return;
        }

        const string version = "0.14.1";
        var zipPath = Path.Combine(Path.GetTempPath(), $"vienlink-wintun-{version}.zip");
        progress?.Report("Скачивание wintun.dll для TUN…");

        using (var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(20) })
        using (var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) })
        {
            var bytes = await client.GetByteArrayAsync($"https://www.wintun.net/builds/wintun-{version}.zip", cancellationToken);
            await File.WriteAllBytesAsync(zipPath, bytes, cancellationToken);
        }

        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var entry = archive.Entries.FirstOrDefault(e =>
                e.FullName.Replace('\\', '/').EndsWith("bin/amd64/wintun.dll", StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                throw new InvalidOperationException("В архиве wintun не найден bin/amd64/wintun.dll");
            }

            var target = WintunPath;
            var temporary = target + ".tmp";
            entry.ExtractToFile(temporary, overwrite: true);
            File.Move(temporary, target, overwrite: true);
            AppLog.Write("core", "wintun.dll установлен: " + target);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new InvalidOperationException(
                "Не удалось положить wintun.dll рядом с sing-box.exe (нет прав на папку). " +
                "Скачайте https://www.wintun.net/builds/wintun-0.14.1.zip и распакуйте bin\\amd64\\wintun.dll в " +
                Path.GetDirectoryName(ExecutablePath),
                exception);
        }
        finally
        {
            TryDelete(zipPath);
        }
    }

    public static async Task<string> EnsureAsync(IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (IsInstalled)
        {
            return ExecutablePath;
        }

        AppPaths.EnsureDirectories();
        var zipPath = Path.Combine(Path.GetTempPath(), $"vienlink-sing-box-{Version}.zip");
        if (!KnownZipSha256.TryGetValue(Version, out var expectedSha256))
        {
            throw new InvalidOperationException("Нет контрольной суммы для встроенной версии ядра " + Version);
        }

        Exception? lastError = null;

        foreach (var url in DownloadUrls(Version))
        {
            try
            {
                progress?.Report($"Скачивание ядра sing-box {Version}…");
                await DownloadAsync(url, zipPath, progress, cancellationToken, expectedSha256);
                ExtractExecutable(zipPath);
                await VerifyAsync(cancellationToken);
                WriteInstalledVersion(Version);
                progress?.Report("Ядро sing-box готово.");
                TryDelete(zipPath);
                return AppPaths.SingBoxPath;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                lastError = exception;
                AppLog.Write("core", $"Не удалось скачать ядро с {new Uri(url).Host}", exception);
            }
        }

        TryDelete(zipPath);
        throw new InvalidOperationException(
            "Не удалось скачать sing-box ни с GitHub, ни с зеркал. Включите VPN или положите sing-box.exe в " + AppPaths.CoreDirectory,
            lastError);
    }

    public static async Task VerifyAsync(CancellationToken cancellationToken) => await VerifyAsync(ExecutablePath, cancellationToken);

    private static async Task VerifyAsync(string path, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(path, "version")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Не удалось запустить sing-box.exe");
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("sing-box.exe не запускается: " + output.Trim());
        }

        AppLog.Write("core", output.Split('\n').FirstOrDefault()?.Trim() ?? "sing-box");
    }

    /// <summary>Последняя версия sing-box по данным GitHub; null — проверить не удалось.</summary>
    public static async Task<string?> CheckLatestVersionAsync(CancellationToken cancellationToken)
    {
        using var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            AllowAutoRedirect = true,
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VieNLink/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        foreach (var url in LatestVersionUrls)
        {
            try
            {
                var text = await client.GetStringAsync(url, cancellationToken);
                using var document = JsonDocument.Parse(text);
                if (document.RootElement.TryGetProperty("tag_name", out var tag) &&
                    tag.GetString()?.TrimStart('v', 'V') is { Length: > 0 } version)
                {
                    return version;
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException
                                                 or JsonException)
            {
                AppLog.Write("core", $"Не удалось проверить обновление через {new Uri(url).Host}", exception);
            }
        }

        return null;
    }

    /// <summary>
    /// Скачивает и подменяет ядро указанной версией. Ядро не должно быть запущено:
    /// на Windows занятый exe не перезаписать.
    /// </summary>
    public static async Task UpdateAsync(string version, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (!Regex.IsMatch(version, @"^\d+\.\d+\.\d+$"))
        {
            throw new InvalidOperationException("Некорректная версия ядра: " + version);
        }

        // Хэш известной версии — из закреплённой таблицы, иначе — из digest ассета
        // GitHub API (поле digest появилось у ассетов релизов).
        var expectedSha256 = KnownZipSha256.TryGetValue(version, out var known)
            ? known
            : await FetchAssetSha256Async(version, cancellationToken);
        if (string.IsNullOrWhiteSpace(expectedSha256))
        {
            throw new InvalidOperationException(
                "Не удалось получить контрольную сумму ядра " + version + " — обновление отменено.");
        }

        var zipPath = Path.Combine(Path.GetTempPath(), $"vienlink-sing-box-{version}.zip");
        Exception? lastError = null;
        foreach (var url in DownloadUrls(version))
        {
            try
            {
                progress?.Report($"Скачивание ядра sing-box {version}…");
                await DownloadAsync(url, zipPath, progress, cancellationToken, expectedSha256);
                ExtractExecutable(zipPath);
                await VerifyAsync(AppPaths.SingBoxPath, cancellationToken);
                WriteInstalledVersion(version);
                AppLog.Write("core", "Ядро обновлено до " + version);
                TryDelete(zipPath);
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                lastError = exception;
                AppLog.Write("core", $"Не удалось обновить ядро с {new Uri(url).Host}", exception);
            }
        }

        TryDelete(zipPath);
        throw new InvalidOperationException(
            "Не удалось скачать ядро " + version + " ни с GitHub, ни с зеркал.", lastError);
    }


    /// <summary>Версия установленного ядра: после обновления она отличается от встроенной константы.</summary>
    public static string InstalledVersion
    {
        get
        {
            try
            {
                var path = Path.Combine(AppPaths.CoreDirectory, "version.txt");
                if (File.Exists(path))
                {
                    var text = File.ReadAllText(path).Trim();
                    if (text.Length > 0)
                    {
                        return text;
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Нет файла версии — считаем встроенную.
            }

            return Version;
        }
    }

    private static void WriteInstalledVersion(string version)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.CoreDirectory);
            File.WriteAllText(Path.Combine(AppPaths.CoreDirectory, "version.txt"), version);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("core", "Не удалось записать версию ядра", exception);
        }
    }

    /// <summary>SHA-256 zip-ассета из GitHub API (прямой API и зеркала); null — не удалось.</summary>
    private static async Task<string?> FetchAssetSha256Async(string version, CancellationToken cancellationToken)
    {
        var zipName = $"sing-box-{version}-windows-amd64.zip";
        var apiUrls = new[]
        {
            $"https://api.github.com/repos/SagerNet/sing-box/releases/tags/v{version}",
            $"https://ghfast.top/https://api.github.com/repos/SagerNet/sing-box/releases/tags/v{version}",
        };
        using var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10), AllowAutoRedirect = true };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VieNLink/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        foreach (var url in apiUrls)
        {
            try
            {
                var text = await client.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
                using var document = JsonDocument.Parse(text);
                if (!document.RootElement.TryGetProperty("assets", out var assets) ||
                    assets.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
                    if (!string.Equals(name, zipName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var digest = asset.TryGetProperty("digest", out var digestElement)
                        ? digestElement.GetString()
                        : null;
                    if (digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    {
                        var value = digest["sha256:".Length..].Trim();
                        if (Regex.IsMatch(value, "^[0-9a-fA-F]{64}$"))
                        {
                            return value.ToUpperInvariant();
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException
                                                 or JsonException)
            {
                AppLog.Write("core", $"Не удалось получить SHA-256 ядра через {new Uri(url).Host}", exception);
            }
        }

        return null;
    }

    private static async Task DownloadAsync(string url, string destination, IProgress<string>? progress,
        CancellationToken cancellationToken, string? expectedSha256 = null)
    {
        using var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(20),
            AllowAutoRedirect = true,
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("VieNLink", "1.0"));

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? 0;
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var target = File.Create(destination);

        var buffer = new byte[81920];
        long copied = 0;
        var lastReport = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            copied += read;
            var percent = total > 0 ? (int)(copied * 100 / total) : 0;
            if (percent >= lastReport + 10)
            {
                lastReport = percent;
                progress?.Report($"Скачивание ядра: {percent}% ({copied / 1024 / 1024} МБ)");
            }
        }

        await target.DisposeAsync();
        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            var actual = await ComputeFileSha256Async(destination, cancellationToken).ConfigureAwait(false);
            if (!actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(destination);
                throw new InvalidDataException("Контрольная сумма скачанного ядра не совпала — файл отклонён.");
            }
        }
    }

    private static async Task<string> ComputeFileSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private static void ExtractExecutable(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var entry = archive.Entries.FirstOrDefault(e =>
            e.Name.Equals("sing-box.exe", StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            throw new InvalidOperationException("В архиве не найден sing-box.exe");
        }

        Directory.CreateDirectory(AppPaths.CoreDirectory);
        var temporary = AppPaths.SingBoxPath + ".tmp";
        entry.ExtractToFile(temporary, overwrite: true);
        File.Move(temporary, AppPaths.SingBoxPath, overwrite: true);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Временный архив удалится позже.
        }
    }
}
