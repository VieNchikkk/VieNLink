using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace VieNLink;

/// <summary>
/// Проверка Authenticode-подписи Windows PE-файла (exe/msi/установщика) по закреплённому
/// отпечатку сертификата подписанта. Общая для автообновления ПК-приложения и
/// установки VPN из браузера: оба приложения собираются и подписываются одним
/// сертификатом CN=VieN (build/signing.thumbprint).
/// </summary>
internal static class SignedFileVerifier
{
    /// <summary>Отпечаток сертификата подписи Windows-сборок VieNLink (SHA-1).</summary>
    public const string VieNLinkWindowsThumbprintSha1 = "BCA07B1E83B0B6D18F9EB59F19FE41453045425A";

    /// <summary>
    /// Возвращает true, только если файл подписан сертификатом с ожидаемым отпечатком
    /// и WinVerifyTrust подтвердил целостность подписи. Сертификат самоподписанный,
    /// поэтому CERT_E_UNTRUSTEDROOT (0x800B0109) — ожидаемый код для недоверенного корня.
    /// Код 0x800B0108 (CERT_E_MALFORMED) означает повреждённую подпись и не принимается.
    /// </summary>
    public static bool IsTrustedSignedFile(string path, string signerThumbprintSha1, string logCategory = "update")
    {
        if (string.IsNullOrWhiteSpace(path) ||
            string.IsNullOrWhiteSpace(signerThumbprintSha1) ||
            !OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            // CreateFromSignedFile — единственный доступный без NuGet способ достать
            // сертификат из Authenticode-подписи PE-файла (X509CertificateLoader работает
            // только с отдельными сертификатами). Целостность всё равно проверяет WinVerifyTrust.
#pragma warning disable SYSLIB0057
            var certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            var thumbprint = certificate.GetCertHashString();
            if (!string.Equals(thumbprint, signerThumbprintSha1, StringComparison.OrdinalIgnoreCase))
            {
                AppLog.Write(logCategory, "Подпись файла сделана чужим сертификатом: " + thumbprint);
                return false;
            }

            var status = VerifyAuthenticode(path);
            // 0 — доверенный; 0x800B0109 (CERT_E_UNTRUSTEDROOT) — подпись верна,
            // но самоподписанный корень не установлен в доверенные. Любой другой код,
            // включая 0x800B0108 (CERT_E_MALFORMED), — подпись недействительна.
            var trusted = status == 0 || status == unchecked((int)0x800B0109);
            if (!trusted)
            {
                AppLog.Write(logCategory, $"Проверка подписи файла не прошла: 0x{status:X8}");
            }

            return trusted;
        }
        catch (Exception exception)
        {
            // Файл без Authenticode-подписи (или нечитаемый PE) — не доверяем;
            // проверка не должна падать из-за формата файла.
            AppLog.Write(logCategory, "Не удалось проверить подпись файла: " + Path.GetFileName(path), exception);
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
}
