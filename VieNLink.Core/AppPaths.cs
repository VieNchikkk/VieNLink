using System.IO;
using System.Text;

namespace VieNLink;

/// <summary>
/// Пути приложения. По умолчанию всё пользовательское живёт в %LOCALAPPDATA%\VieNLink,
/// ядро sing-box — в подпапке core, чтобы его не потерять при обновлении exe.
/// Для работы за разными компьютерами можно указать общую папку (облако/флешка/сетевая):
/// её путь хранится в %LOCALAPPDATA%\VieNLink\data-dir.txt и читается при запуске.
/// Также поддерживаются переменная VIENLINK_DATA_DIR и файл portable.flag рядом с exe
/// (тогда данные лежат в подпапке VieNLink-data рядом с программой).
/// При первом запуске данные прежних названий (DomVPN, MyrrProxy) переносятся автоматически.
/// </summary>
internal static class AppPaths
{
    private const string AppFolderName = "VieNLink";
    private const string DataDirectoryPointerFile = "data-dir.txt";
    private const string PortableDataFolderName = "VieNLink-data";

    /// <summary>Прежние названия папки данных: DomVPN (1.0.x) и MyrrProxy (самое первое).</summary>
    private static readonly string[] LegacyFolderNames = { "DomVPN", "MyrrProxy" };

    /// <summary>Локальная папка этого ПК (если общая не выбрана).</summary>
    public static string LocalDataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName);

    public static string DataDirectory { get; } = ResolveDataDirectory();

    /// <summary>Данные лежат не в локальном профиле, а в общей/портативной папке.</summary>
    public static bool IsSharedDataDirectory =>
        !IsSameDirectory(DataDirectory, LocalDataDirectory);

    public static string SourcesPath { get; } = Path.Combine(DataDirectory, "sources.json");

    /// <summary>Зашифрованный DPAPI список источников: ссылки подписок содержат токены.</summary>
    public static string SourcesProtectedPath { get; } = Path.Combine(DataDirectory, "sources.dat");

    /// <summary>
    /// Чёрный список источников: URL/репозитории, которые нельзя добавлять.
    /// Секретов не содержит, поэтому лежит открытым JSON.
    /// </summary>
    public static string SourceBlacklistPath { get; } = Path.Combine(DataDirectory, "sources-blacklist.json");

    /// <summary>
    /// Негативный кэш серверов: недавно подтверждённые мёртвые узлы/эндпоинты.
    /// Экономит проверки ядром и TCP-опросы при повторном сборе тех же списков.
    /// </summary>
    public static string ServerBlacklistPath { get; } = Path.Combine(DataDirectory, "servers-blacklist.json");

    public static string NodesPath { get; } = Path.Combine(DataDirectory, "nodes.json");

    /// <summary>
    /// Проверенные рабочие серверы отдельно от кучи непроверенных: файл маленький,
    /// его можно переписывать после каждой проверки, не трогая кэш на тысячи записей.
    /// </summary>
    public static string WorkingNodesPath { get; } = Path.Combine(DataDirectory, "nodes-working.json");

    public static string SettingsPath { get; } = Path.Combine(DataDirectory, "settings.json");

    /// <summary>Настройки встроенного браузера: поиск, домашняя страница, закладки, вкладки.</summary>
    public static string BrowserSettingsPath { get; } = Path.Combine(DataDirectory, "browser.json");

    /// <summary>История посещений встроенного браузера.</summary>
    public static string BrowserHistoryPath { get; } = Path.Combine(DataDirectory, "browser-history.json");

    /// <summary>Рабочие серверы, переставшие работать: храним отдельно для ручной перепроверки.</summary>
    public static string RejectedNodesPath { get; } = Path.Combine(DataDirectory, "nodes-rejected.json");

    /// <summary>
    /// Скрытый список: серверы, не прошедшие первую проверку. В рабочий список и конфиг
    /// они не попадают, но периодически перепроверяются скрыто (в :probe) и возвращаются,
    /// если оживут (25.12.2026).
    /// </summary>
    public static string HiddenNodesPath { get; } = Path.Combine(DataDirectory, "nodes-hidden.json");
    public static string LogsDirectory { get; } = Path.Combine(DataDirectory, "logs");
    public static string CoreDirectory { get; } = Path.Combine(DataDirectory, "core");
    public static string RuntimeDirectory { get; } = Path.Combine(DataDirectory, "runtime");
    public static string DesyncDirectory { get; } = Path.Combine(DataDirectory, "desync");

    public static string SingBoxPath { get; } = Path.Combine(CoreDirectory, "sing-box.exe");
    public static string ActiveConfigPath { get; } = Path.Combine(RuntimeDirectory, "sing-box-config.json");
    public static string TunBypassConfigPath { get; } = Path.Combine(RuntimeDirectory, "tun-bypass-config.json");

    /// <summary>Конфиг скрытого пробного ядра: проверка серверов не мешает основному подключению.</summary>
    public static string ProbeConfigPath { get; } = Path.Combine(RuntimeDirectory, "probe-config.json");
    public static string MtProtoPath { get; } = Path.Combine(DataDirectory, "mtproto.json");

    /// <summary>
    /// Негативный кэш MTProto: проверенные мёртвые прокси. Сами прокси не хранятся —
    /// только их Id и срок, чтобы не проверять одни и те же мёртвые каждый сбор.
    /// </summary>
    public static string MtProtoDeadPath { get; } = Path.Combine(DataDirectory, "mtproto-dead.json");
    public static string ProxyBackupPath { get; } = Path.Combine(DataDirectory, "proxy-backup.json");
    public static string ZapretHistoryPath { get; } = Path.Combine(DataDirectory, "zapret-history.json");

    /// <summary>Удачные конфиги обходов, отсортированные по качеству подключения.</summary>
    public static string BypassProfilesPath { get; } = Path.Combine(DataDirectory, "bypass-profiles.json");

    /// <summary>
    /// Подтверждённые параметры обхода по сетям/операторам: собираются на устройстве,
    /// экспортируются и зашиваются в сборку как стартовые для других пользователей.
    /// </summary>
    public static string ProviderPresetsPath { get; } = Path.Combine(DataDirectory, "provider-presets.json");

    /// <summary>
    /// Обновляемая база параметров обхода из репозитория: кэш на устройстве. Новые
    /// параметры доезжают до пользователей без выпуска новой версии.
    /// </summary>
    public static string ProviderPresetsRemotePath { get; } =
        Path.Combine(DataDirectory, "provider-presets-remote.json");

    /// <summary>Когда последний раз проверяли обновляемую базу: чтобы не ходить в сеть чаще раза в сутки.</summary>
    public static string ProviderPresetsSyncPath { get; } =
        Path.Combine(DataDirectory, "provider-presets-sync.json");

    /// <summary>
    /// Очередь подтверждённых параметров, которые ещё не отправлены разработчику.
    /// Пустая, пока пользователь не дал согласие; отправляется при следующем обслуживании.
    /// </summary>
    public static string ProviderPresetsOutboxPath { get; } =
        Path.Combine(DataDirectory, "provider-presets-outbox.json");

    /// <summary>Кэш дат публикации GitHub-источников: чтобы после перезапуска не жечь квоту API заново.</summary>
    public static string FreshnessPath { get; } = Path.Combine(DataDirectory, "freshness.json");

    /// <summary>Кэш сырых ответов источников для условных GET (ETag → 304 не меняет список).</summary>
    public static string RawCacheDirectory { get; } = Path.Combine(DataDirectory, "rawcache");

    /// <summary>ETag ответов источников: ключ — URL источника.</summary>
    public static string RawEtagsPath { get; } = Path.Combine(DataDirectory, "raw-etags.json");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(CoreDirectory);
        Directory.CreateDirectory(RuntimeDirectory);
        Directory.CreateDirectory(DesyncDirectory);
        Directory.CreateDirectory(RawCacheDirectory);
    }

    /// <summary>
    /// Задаёт общую папку данных для всех компьютеров. null или путь локальной папки —
    /// вернуть хранение в профиль этого ПК. Изменение применяется после перезапуска.
    /// </summary>
    public static void SetSharedDataDirectory(string? path)
    {
        Directory.CreateDirectory(LocalDataDirectory);
        var pointer = Path.Combine(LocalDataDirectory, DataDirectoryPointerFile);
        if (string.IsNullOrWhiteSpace(path) || IsSameDirectory(path!, LocalDataDirectory))
        {
            if (File.Exists(pointer))
            {
                File.Delete(pointer);
            }

            return;
        }

        var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
        Directory.CreateDirectory(full);
        File.WriteAllText(pointer, full, new UTF8Encoding(false));
    }

    private static string ResolveDataDirectory()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var preferred = Path.Combine(local, AppFolderName);

        // 1. Явная общая папка из переменной окружения.
        if (TryResolveShared(Environment.GetEnvironmentVariable("VIENLINK_DATA_DIR"), out var shared))
        {
            return shared;
        }

        // 2. Общая папка, выбранная в настройках этого ПК (указатель лежит локально).
        try
        {
            var pointer = Path.Combine(preferred, DataDirectoryPointerFile);
            if (File.Exists(pointer) && TryResolveShared(File.ReadAllText(pointer), out shared))
            {
                return shared;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Не смогли прочитать указатель — работаем в локальной папке.
        }

        // 3. Портативный режим: рядом с exe лежит portable.flag.
        try
        {
            var baseDir = AppContext.BaseDirectory;
            if (File.Exists(Path.Combine(baseDir, "portable.flag")) &&
                TryResolveShared(Path.Combine(baseDir, PortableDataFolderName), out shared))
            {
                return shared;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        if (Directory.Exists(preferred))
        {
            return preferred;
        }

        // Первый запуск VieNLink: переносим настройки, кэш, логи и скачанное ядро
        // из папки прежнего названия, чтобы пользователь не настраивал всё заново.
        foreach (var legacyName in LegacyFolderNames)
        {
            var legacy = Path.Combine(local, legacyName);
            if (!Directory.Exists(legacy))
            {
                continue;
            }

            try
            {
                Directory.Move(legacy, preferred);
                return preferred;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Старая папка занята запущенной прежней версией — работаем в ней до следующего запуска.
                return legacy;
            }
        }

        return preferred;
    }

    private static bool TryResolveShared(string? raw, out string directory)
    {
        directory = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        try
        {
            var value = raw.Trim().Trim('"');
            if (value.Length == 0)
            {
                return false;
            }

            var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(value));
            Directory.CreateDirectory(full);
            directory = full;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                             or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool IsSameDirectory(string left, string right)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                             or PathTooLongException)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}
