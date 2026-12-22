using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace VieNLink;

/// <summary>Релиз VieNLink на GitHub и разбор версии для автообновления.</summary>
internal sealed record AppRelease(
    string Tag,
    string PageUrl,
    string? SetupUrl,
    string? ZipUrl,
    DateTime PublishedAt);

/// <summary>
/// Проверка обновлений самого приложения через GitHub Releases.
/// Репозиторий может быть приватным — тогда проверка просто не находит релизов.
/// </summary>
internal static class AppUpdateService
{
    public const string Repository = "VieNchikkk/VieNLink";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases";

    /// <summary>Отпечаток сертификата подписи Windows-сборок (build/signing.thumbprint).</summary>
    public const string SignerThumbprintSha1 = "BCA07B1E83B0B6D18F9EB59F19FE41453045425A";

    /// <summary>
    /// Проверяет, что файл подписан нашим ключом: WinVerifyTrust подтверждает
    /// целостность Authenticode-подписи (подмена файла или копирование чужого
    /// блока подписи не пройдут), отпечаток сертификата — авторство.
    /// Сертификат самоподписанный, поэтому «корень не доверен» — ожидаемый код.
    /// </summary>
    public static bool IsTrustedSignedFile(string path)
    {
        try
        {
            // CreateFromSignedFile — единственный доступный без NuGet способ достать
            // сертификат из Authenticode-подписи PE-файла (X509CertificateLoader работает
            // только с отдельными сертификатами). Целостность всё равно проверяет WinVerifyTrust.
#pragma warning disable SYSLIB0057
            var certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            var thumbprint = certificate.GetCertHashString();
            if (!string.Equals(thumbprint, SignerThumbprintSha1, StringComparison.OrdinalIgnoreCase))
            {
                AppLog.Write("update", "Подпись файла сделана чужим сертификатом: " + thumbprint);
                return false;
            }

            var status = VerifyAuthenticode(path);
            // 0 — доверенный; 0x800B0109 (CERT_E_UNTRUSTEDROOT) и 0x800B0108
            // (TRUST_E_UNTRUSTEDROOT) — подпись верна, но самоподписанный корень
            // не установлен в доверенные. Любой другой код — подпись недействительна.
            var trusted = status == 0 ||
                          status == unchecked((int)0x800B0109) ||
                          status == unchecked((int)0x800B0108);
            if (!trusted)
            {
                AppLog.Write("update", $"Проверка подписи файла не прошла: 0x{status:X8}");
            }

            return trusted;
        }
        catch (Exception exception)
        {
            // Файл без Authenticode-подписи (или нечитаемый PE) — не доверяем;
            // проверка обновления не должна падать из-за формата файла.
            AppLog.Write("update", "Не удалось проверить подпись файла: " + Path.GetFileName(path), exception);
            return false;
        }
    }

    private static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    private static int VerifyAuthenticode(string path)
    {
        var filePath = Marshal.StringToHGlobalUni(Path.GetFullPath(path));
        var fileInfoPtr = IntPtr.Zero;
        var dataPtr = IntPtr.Zero;
        try
        {
            var fileInfo = new WinTrustFileInfo
            {
                cbStruct = Marshal.SizeOf<WinTrustFileInfo>(),
                pcwszFilePath = filePath,
            };
            fileInfoPtr = Marshal.AllocHGlobal(fileInfo.cbStruct);
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            var data = new WinTrustData
            {
                cbStruct = Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2,               // WTD_UI_NONE
                fdwRevocationChecks = 0,      // WTD_REVOKE_NONE
                dwUnionChoice = 1,            // WTD_CHOICE_FILE
                pFile = fileInfoPtr,
                dwStateAction = 1,            // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x00001000,     // WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            dataPtr = Marshal.AllocHGlobal(data.cbStruct);
            Marshal.StructureToPtr(data, dataPtr, false);

            var action = WinTrustActionGenericVerifyV2;
            var status = WinVerifyTrust(IntPtr.Zero, ref action, dataPtr);

            // Закрываем состояние проверки, иначе WinVerifyTrust держит ресурсы до выхода.
            data.dwStateAction = 2;           // WTD_STATEACTION_CLOSE
            Marshal.StructureToPtr(data, dataPtr, false);
            WinVerifyTrust(IntPtr.Zero, ref action, dataPtr);
            return status;
        }
        finally
        {
            if (dataPtr != IntPtr.Zero)
            {
                Marshal.DestroyStructure<WinTrustData>(dataPtr);
                Marshal.FreeHGlobal(dataPtr);
            }

            if (fileInfoPtr != IntPtr.Zero)
            {
                Marshal.DestroyStructure<WinTrustFileInfo>(fileInfoPtr);
                Marshal.FreeHGlobal(fileInfoPtr);
            }

            Marshal.FreeHGlobal(filePath);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid actionId, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public int cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public int cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public int dwUIChoice;
        public int fdwRevocationChecks;
        public int dwUnionChoice;
        public IntPtr pFile;
        public int dwStateAction;
        public IntPtr hWnd;
        public int dwProvFlags;
        public int dwUIContext;
        public IntPtr pSignatureSettings;
    }

    private static readonly string[] ApiUrls =
    {
        $"https://api.github.com/repos/{Repository}/releases?per_page=20",
        $"https://ghfast.top/https://api.github.com/repos/{Repository}/releases?per_page=20",
        $"https://gh-proxy.com/https://api.github.com/repos/{Repository}/releases?per_page=20",
    };

    public static async Task<AppRelease?> FindLatestAsync(CancellationToken cancellationToken)
    {
        using var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            AllowAutoRedirect = true,
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VieNLink-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        // Для приватного репозитория можно задать токен в переменной окружения.
        // В поставку он не встраивается.
        var token = Environment.GetEnvironmentVariable("VIENLINK_GITHUB_TOKEN")
                    ?? Environment.GetEnvironmentVariable("GITHUB_TOKEN");

        foreach (var url in ApiUrls)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (!string.IsNullOrWhiteSpace(token) &&
                    url.StartsWith("https://api.github.com/", StringComparison.OrdinalIgnoreCase))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
                }

                using var response = await client.SendAsync(request, cancellationToken);
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync(cancellationToken);
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                AppRelease? best = null;
                Version? bestVersion = null;
                foreach (var item in document.RootElement.EnumerateArray())
                {
                    if (item.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
                    {
                        continue;
                    }

                    var tag = item.TryGetProperty("tag_name", out var tagElement)
                        ? tagElement.GetString()?.Trim()
                        : null;
                    var version = ParseVersion(tag);
                    if (version is null)
                    {
                        continue;
                    }

                    if (bestVersion is not null && version < bestVersion)
                    {
                        continue;
                    }

                    var pageUrl = item.TryGetProperty("html_url", out var html)
                        ? html.GetString() ?? ReleasesPage
                        : ReleasesPage;
                    string? setupUrl = null;
                    string? zipUrl = null;
                    if (item.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var asset in assets.EnumerateArray())
                        {
                            var name = asset.TryGetProperty("name", out var nameElement)
                                ? nameElement.GetString() ?? string.Empty
                                : string.Empty;
                            var downloadUrl = asset.TryGetProperty("browser_download_url", out var downloadElement)
                                ? downloadElement.GetString()
                                : null;
                            if (string.IsNullOrWhiteSpace(downloadUrl))
                            {
                                continue;
                            }

                            if (name.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase))
                            {
                                setupUrl = downloadUrl;
                            }
                            else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                                     !name.Contains("Android", StringComparison.OrdinalIgnoreCase))
                            {
                                zipUrl = downloadUrl;
                            }
                        }
                    }

                    // Релиз только для Android (в нём один APK) не должен предлагаться
                    // Windows-версии: у такого релиза нет ни setup.exe, ни ZIP.
                    if (setupUrl is null && zipUrl is null)
                    {
                        continue;
                    }

                    var published = item.TryGetProperty("published_at", out var publishedElement) &&
                                    publishedElement.TryGetDateTimeOffset(out var publishedAt)
                        ? publishedAt.UtcDateTime
                        : DateTime.MinValue;

                    if (bestVersion is null || version > bestVersion ||
                        (version == bestVersion && published > (best?.PublishedAt ?? DateTime.MinValue)))
                    {
                        bestVersion = version;
                        best = new AppRelease(tag!, pageUrl, setupUrl, zipUrl, published);
                    }
                }

                if (best is not null)
                {
                    return best;
                }
            }
            catch (HttpRequestException exception) when (exception.StatusCode is
                         System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden)
            {
                AppLog.Write("update",
                    $"Релизы GitHub недоступны ({(int?)exception.StatusCode}): репозиторий приватный или нет доступа.");
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException
                                                 or JsonException)
            {
                AppLog.Write("update", $"Не удалось проверить релизы через {new Uri(url).Host}", exception);
            }
        }

        return null;
    }

    /// <summary>Версия из тега вида v1.0.6-beta или 1.0.6+hash.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var value = text.Trim().TrimStart('v', 'V');
        var dash = value.IndexOf('-');
        if (dash >= 0)
        {
            value = value[..dash];
        }

        var plus = value.IndexOf('+');
        if (plus >= 0)
        {
            value = value[..plus];
        }

        return Version.TryParse(value, out var version) ? version : null;
    }
}
