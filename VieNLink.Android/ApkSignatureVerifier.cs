using Android.Content;
using Android.Content.PM;
using Android.OS;
using System.Security.Cryptography;

namespace VieNLink.Mobile;

/// <summary>
/// Проверка подписи скачанного APK до установки. SHA-256 из файла рядом с APK
/// приходит с того же GitHub/зеркала и может быть подменён вместе с APK; подпись
/// проверить без закрытого ключа нельзя. Сравниваем сертификаты скачанного APK
/// с сертификатами установленного приложения (тот же ключ для phone/test/tv).
/// </summary>
internal static class ApkSignatureVerifier
{
#pragma warning disable CA1416 // ветки ниже проверяют Build.VERSION.SdkInt вручную (API 26–27 и 28+)
    public static bool HasSameSigner(Context context, string apkPath)
    {
        try
        {
            var manager = context.PackageManager;
            if (manager is null)
            {
                return false;
            }

            var flags = Build.VERSION.SdkInt >= BuildVersionCodes.P
                ? PackageInfoFlags.SigningCertificates
                : PackageInfoFlags.Signatures;
            var archive = manager.GetPackageArchiveInfo(apkPath, flags);
            var current = manager.GetPackageInfo(context.PackageName!, flags);
            if (archive is null || current is null)
            {
                AppLog.Write("update", "Не удалось прочитать сведения о подписи APK");
                return false;
            }

            if (!string.Equals(archive.PackageName, context.PackageName, StringComparison.Ordinal))
            {
                AppLog.Write("update",
                    $"APK обновления относится к другому пакету: {archive.PackageName ?? "—"}");
                return false;
            }

            var expected = SignerDigests(current);
            var actual = SignerDigests(archive);
            if (expected.Count == 0 || actual.Count == 0)
            {
                AppLog.Write("update", "В APK или установленном приложении нет сертификата подписи");
                return false;
            }

            if (!expected.SetEquals(actual))
            {
                AppLog.Write("update", "Подпись APK обновления не совпадает с подписью установленного приложения");
                return false;
            }

            return true;
        }
        catch (Exception exception)
        {
            AppLog.Write("update", "Не удалось проверить подпись APK", exception);
            return false;
        }
    }

    private static HashSet<string> SignerDigests(PackageInfo info)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
        {
            var signingInfo = info.SigningInfo;
            var signers = signingInfo?.GetApkContentsSigners();
            if (signers is null || signers.Length == 0)
            {
                signers = signingInfo?.GetSigningCertificateHistory();
            }

            AddDigests(result, signers);
        }
        else
        {
#pragma warning disable CA1422 // Signatures нужен на Android 8–8.1 (API 26–27), до SigningInfo
            AddDigests(result, info.Signatures);
#pragma warning restore CA1422
        }

        return result;
    }
#pragma warning restore CA1416

    private static void AddDigests(HashSet<string> target, IEnumerable<Android.Content.PM.Signature>? signatures)
    {
        if (signatures is null)
        {
            return;
        }

        foreach (var signature in signatures)
        {
            var bytes = signature.ToByteArray();
            if (bytes is { Length: > 0 })
            {
                target.Add(Convert.ToHexString(SHA256.HashData(bytes)));
            }
        }
    }
}
