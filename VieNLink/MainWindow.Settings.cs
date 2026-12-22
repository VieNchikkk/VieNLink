using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace VieNLink;

public partial class MainWindow
{
    // ---------- настройки ----------

    private async void OnSaveSettingsClick(object sender, RoutedEventArgs e)
    {
        var portsChanged = _settings.MixedPort.ToString() != PortBox.Text.Trim() || _settings.ApiPort.ToString() != ApiPortBox.Text.Trim();
        _settings.MixedPort = ParseInt(PortBox, _settings.MixedPort, 1024, 65500);
        _settings.ApiPort = ParseInt(ApiPortBox, _settings.ApiPort, 1024, 65500);
        _settings.MaxNodesInConfig = ParseInt(MaxNodesBox, _settings.MaxNodesInConfig, 20, 5000);
        _settings.MaxTotalNodes = ParseInt(MaxTotalNodesBox, _settings.MaxTotalNodes, 1000, 100000);
        _settings.MaxDelayMs = ParseInt(MaxDelayBox, _settings.MaxDelayMs, 100, 20000);
        _settings.TestUrl = string.IsNullOrWhiteSpace(TestUrlBox.Text) ? "https://www.youtube.com/" : TestUrlBox.Text.Trim();
        _settings.ProxyBypass = BypassBox.Text.Trim();
        _settings.DefaultSni = SniBox.Text.Trim();
        _settings.TlsFragment = TlsFragmentCheck.IsChecked == true;
        _settings.TlsRecordFragment = TlsRecordFragmentCheck.IsChecked == true;
        _settings.ApplySystemProxy = ApplyProxyCheck.IsChecked == true;
        _settings.LanSyncEnabled = LanSyncCheck.IsChecked == true;
        _settings.AutoFailover = AutoFailoverCheck.IsChecked == true;
        _settings.ConnectOnlyVerified = OnlyVerifiedConnectCheck.IsChecked == true;
        _settings.ConnectOnlyMine = OnlyMineConnectCheck.IsChecked == true;
        _settings.ZapretAutoStart = ZapretAutoStartCheck.IsChecked == true;
        _settings.DesyncAutoStart = DesyncAutoStartCheck.IsChecked == true;
        _settings.ZapretBlockQuic = ZapretBlockQuicCheck.IsChecked == true;
        _settings.DesyncBlockQuic = DesyncBlockQuicCheck.IsChecked == true;
        _settings.TunBypassBlockQuic = TunBypassBlockQuicCheck.IsChecked == true;
        _settings.TunBypassAutoStart = TunBypassAutoStartCheck.IsChecked == true;
        _settings.TestAfterRefresh = TestAfterRefreshCheck.IsChecked == true;
        _settings.IdleTestEnabled = IdleTestCheck.IsChecked == true;
        _settings.IdleTestMinutes = ParseInt(IdleMinutesBox, _settings.IdleTestMinutes, 1, 120);
        _settings.IdleTestBatch = ParseInt(IdleBatchBox, _settings.IdleTestBatch, 5, 500);
        _settings.IdleTestIntervalMinutes = ParseInt(IdleIntervalBox, _settings.IdleTestIntervalMinutes, 1, 1440);
        _settings.MinimizeToTray = MinimizeTrayCheck.IsChecked == true;
        _settings.WidgetTopmost = WidgetTopmostCheck.IsChecked == true;
        _settings.KillSwitch = KillSwitchCheck.IsChecked == true;
        _settings.ShowTraffic = ShowTrafficCheck.IsChecked == true;
        _settings.ShowExitInfo = ShowExitInfoCheck.IsChecked == true;
        _settings.RunAtStartup = AutostartCheck.IsChecked == true;
        _settings.AutoUpdateSubscriptions = AutoUpdateCheck.IsChecked == true;
        _settings.AutoUpdateHours = ParseInt(AutoUpdateHoursBox, _settings.AutoUpdateHours, 1, 168);
        _settings.KeepUnseenNodeDays = ParseInt(KeepUnseenDaysBox, _settings.KeepUnseenNodeDays, 1, 365);
        _settings.AutoRefreshMinutes = ParseInt(AutoRefreshBox, _settings.AutoRefreshMinutes, 0, 1440);
        _settings.SourceFreshnessHours = ParseInt(SourceFreshnessHoursBox, _settings.SourceFreshnessHours, 1, 24 * 30);
        _settings.AutoCollectServers = AutoCollectServersCheck.IsChecked == true &&
                                      _settings.AutoRefreshMinutes > 0;
        _settings.AutoDiscoverSources = AutoDiscoverCheck.IsChecked == true;
        _settings.AutoDiscoverHours = ParseInt(AutoDiscoverHoursBox, _settings.AutoDiscoverHours, 1, 168);
        _settings.AutoMtProto = AutoMtProtoCheck.IsChecked == true;
        _settings.AutoUpdateCore = AutoCoreUpdateCheck.IsChecked == true;
        _settings.AutoCheckAppUpdates = AutoCheckAppUpdatesCheck.IsChecked == true;
        ApplyRoutingSettingsFromUi();

        LoadSettingsToUi();
        SaveSettings();
        ApplyLanSyncState();
        _zapretWidget?.RefreshTopmostState();
        UpdateHeaderState();
        FooterText.Text = "Настройки сохранены";

        // Уменьшили лимит — сразу подрезаем список и кэш, не дожидаясь обновления.
        if (NodeCount > _settings.MaxTotalNodes)
        {
            ReplaceNodes(AllRows.Select(r => r.Node).ToList());
            var kept = AllRows.Select(r => r.Node).ToList();
            await Task.Run(() => NodeCacheWriter.Save(kept, force: true));
            SetStatus("Лимит серверов уменьшен", $"В списке {kept.Count} из {_settings.MaxTotalNodes}");
        }

        if (portsChanged && _manager.IsConnected)
        {
            MessageBox.Show(
                this,
                "Порты изменены. Отключитесь и подключитесь заново, чтобы ядро заработало на новых портах.",
                "VieNLink",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        await Task.CompletedTask;
    }

    private static int ParseInt(TextBox box, int fallback, int minimum, int maximum) =>
        int.TryParse(box.Text.Trim(), out var value) ? Math.Clamp(value, minimum, maximum) : fallback;

    private void SaveSettings() => JsonFileStore.Write(AppPaths.SettingsPath, _settings);

    private void OnAutomationToggleClick(object sender, RoutedEventArgs e)
    {
        _settings.AutomationPaused = !_settings.AutomationPaused;
        SaveSettings();
        ApplyAutomationState();
        UpdateAutomationUi();
    }

    /// <summary>Останавливает или запускает всю фоновую автоматику, не трогая туннель.</summary>
    private void ApplyAutomationState()
    {
        ApplyLanSyncState();
        if (_settings.AutomationPaused)
        {
            _idleTimer?.Stop();
            _autoTimer?.Stop();
            _idleCts?.Cancel();
            _mtprotoCollectCts?.Cancel();
            _mtprotoCheckCts?.Cancel();
            _probe.StopNow();
            AppendLog("Все процессы остановлены: проверка серверов, MTProto, обслуживание и автообновления выключены");
            SetStatus("Все процессы остановлены", "Туннель и ручные действия продолжают работать");
            return;
        }

        _lastIdleTestUtc = null;
        _lastRecheckUtc = null;
        _lastMtProtoCollectUtc = null;
        _idleTimer?.Start();
        _autoTimer?.Start();
        AppendLog("Все процессы запущены: проверка серверов, MTProto и автообновления снова работают");
        SetStatus("Все процессы запущены", "Фоновая проверка серверов и MTProto включены");
    }

    private void UpdateAutomationUi()
    {
        if (AutomationToggleButton is null)
        {
            return;
        }

        if (_settings.AutomationPaused)
        {
            AutomationToggleButton.Content = "Запустить все процессы";
            AutomationToggleButton.Style = (Style)FindResource("PrimaryButton");
            AutomationToggleButton.ToolTip = "Снова включить все фоновые процессы приложения";
            if (AutomationHintText is not null)
            {
                AutomationHintText.Text = "Все фоновые процессы остановлены. Туннель и ручные действия продолжают работать.";
            }
        }
        else
        {
            AutomationToggleButton.Content = "Остановить все процессы";
            AutomationToggleButton.Style = (Style)FindResource("WarningButton");
            AutomationToggleButton.ToolTip = "Полностью выключить фоновые процессы приложения";
            if (AutomationHintText is not null)
            {
                AutomationHintText.Text = "Останавливает все фоновые процессы приложения: проверку серверов, MTProto, " +
                                          "обслуживание и автообновления. Подключённый туннель и ручные действия продолжают работать.";
            }
        }
    }

    /// <summary>Галочка «Виджет поверх всех окон» применяется сразу, без «Сохранить».</summary>
    private void OnWidgetTopmostChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings)
        {
            return;
        }

        _settings.WidgetTopmost = WidgetTopmostCheck.IsChecked == true;
        SaveSettings();
        _zapretWidget?.RefreshTopmostState();
    }

    private void OnThemeChanged(object sender, RoutedEventArgs e)
    {
        _settings.Theme = LightThemeCheck.IsChecked == true ? "Light" : "Dark";
        App.ApplyTheme(_settings.Theme);
        WindowChromeTheme.Apply(this);
        SaveSettings();
    }

    private void OnOpenDataClick(object sender, RoutedEventArgs e) => OpenFolder(AppPaths.DataDirectory);

    /// <summary>Файлы пользовательских данных, которые переносятся в общую папку.</summary>
    private static readonly string[] SharedDataFiles =
    {
        "settings.json",
        "nodes.json",
        "nodes-working.json",
        "nodes-rejected.json",
        "servers-blacklist.json",
        "sources-blacklist.json",
        "mtproto.json",
        "bypass-profiles.json",
        "provider-presets.json",
        "provider-presets-remote.json",
        "provider-presets-sync.json",
        "provider-presets-outbox.json",
        "zapret-history.json",
        "freshness.json",
        "raw-etags.json",
        "browser.json",
        "browser-history.json",
        "seed.txt",
    };

    private void OnChooseSharedDataFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Выберите общую папку для данных VieNLink (облако, флешка или сетевая папка)",
            Multiselect = false,
            InitialDirectory = AppPaths.DataDirectory,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        SwitchDataDirectory(dialog.FolderName, forceCopy: false);
    }

    private void OnUseLocalDataFolderClick(object sender, RoutedEventArgs e)
    {
        if (!AppPaths.IsSharedDataDirectory)
        {
            MessageBox.Show(this, "Уже используется локальная папка данных этого компьютера.",
                "VieNLink", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SwitchDataDirectory(AppPaths.LocalDataDirectory, forceCopy: true);
    }

    private void SwitchDataDirectory(string target, bool forceCopy)
    {
        if (_busy)
        {
            SetStatus("Дождитесь окончания", "Сейчас выполняется: " + _operationLabel);
            return;
        }

        try
        {
            var targetFull = Path.GetFullPath(Environment.ExpandEnvironmentVariables(target.Trim().Trim('"')));
            var currentFull = Path.GetFullPath(AppPaths.DataDirectory);
            var targetIsLocal = SamePath(targetFull, AppPaths.LocalDataDirectory);
            if (targetIsLocal && AppPaths.IsSharedDataDirectory)
            {
                // Возврат в локальную папку тоже переносит актуальные данные.
                forceCopy = true;
            }

            if (SamePath(targetFull, currentFull))
            {
                MessageBox.Show(this, "Эта папка уже используется.", "VieNLink",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var targetHasData = File.Exists(Path.Combine(targetFull, "settings.json")) ||
                                File.Exists(Path.Combine(targetFull, "nodes-working.json")) ||
                                File.Exists(Path.Combine(targetFull, "nodes.json")) ||
                                File.Exists(Path.Combine(targetFull, "sources.dat"));
            var copied = false;
            if (!forceCopy && targetHasData)
            {
                var useExisting = MessageBox.Show(this,
                    "В выбранной папке уже есть данные VieNLink.\n\n" +
                    "Использовать данные из этой папки на этом ПК? Текущие данные останутся в старой папке как резервная копия.",
                    "VieNLink", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (useExisting != MessageBoxResult.Yes)
                {
                    return;
                }
            }
            else
            {
                var message = targetIsLocal
                    ? "Вернуть данные в локальную папку этого ПК?\n\n" +
                      "Текущие настройки, источники, серверы и профили обхода будут скопированы в локальную папку, приложение перезапустится."
                    : "Скопировать текущие настройки, источники, серверы и профили обхода в выбранную общую папку?\n\n" +
                      "На других ПК выберите эту же папку (например, в Яндекс Диске или OneDrive) — данные будут общими. " +
                      (_manager.IsConnected ? "Текущее подключение будет остановлено. " : string.Empty) +
                      "Приложение перезапустится.";
                var answer = MessageBox.Show(this, message, "VieNLink",
                    MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }

                var sources = _sources.Count > 0 ? _sources.ToList() : NodeSourceService.LoadSources();
                CopyDataFolder(currentFull, targetFull, sources);
                copied = true;
            }

            AppPaths.SetSharedDataDirectory(targetIsLocal ? null : targetFull);
            AppendLog((copied ? "Данные скопированы в " : "Данные перенесены в ") + targetFull);
            var restart = MessageBox.Show(this,
                "Папка данных изменена. Перезапустить VieNLink сейчас?",
                "VieNLink", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (restart == MessageBoxResult.Yes)
            {
                RestartAfterDataFolderChange();
            }
            else
            {
                FooterText.Text = "Новая папка данных будет использована после перезапуска";
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                             or ArgumentException or NotSupportedException)
        {
            ReportError("Не удалось изменить папку данных", exception);
        }
    }

    /// <summary>
    /// Переносит пользовательские файлы в другую папку. Источники пишутся открытым sources.json:
    /// при первом запуске в новой папке приложение само зашифрует их подходящим для неё способом
    /// (DPAPI для локальной папки, переносимый AES — для общей).
    /// </summary>
    private static void CopyDataFolder(string sourceDir, string targetDir, IReadOnlyList<SourceDefinition> sources)
    {
        if (SamePath(sourceDir, targetDir))
        {
            return;
        }

        Directory.CreateDirectory(targetDir);
        foreach (var name in SharedDataFiles)
        {
            var source = Path.Combine(sourceDir, name);
            if (!File.Exists(source))
            {
                continue;
            }

            var target = Path.Combine(targetDir, name);
            File.Copy(source, target, overwrite: true);
            var backup = target + ".bak";
            if (File.Exists(backup))
            {
                File.Delete(backup);
            }
        }

        // Старые зашифрованные источники из целевой папки убираем: иначе приложение
        // прочитает их вместо свежего sources.json (и не сможет расшифровать DPAPI на другом ПК).
        foreach (var name in new[]
                 {
                     "sources.dat", "sources.dat.bak", "sources.json", "sources.json.bak",
                     "portable-secrets.key",
                 })
        {
            var stale = Path.Combine(targetDir, name);
            if (File.Exists(stale))
            {
                File.Delete(stale);
            }
        }

        JsonFileStore.Write(Path.Combine(targetDir, "sources.json"), sources);

        // Ядро и обходы кладём рядом, чтобы на другом ПК не скачивать их заново
        // (GitHub в РФ часто недоступен).
        foreach (var folder in new[] { "core", "zapret", "desync" })
        {
            var from = Path.Combine(sourceDir, folder);
            if (!Directory.Exists(from))
            {
                continue;
            }

            CopyFolder(from, Path.Combine(targetDir, folder));
        }
    }

    private static void CopyFolder(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var directory in Directory.GetDirectories(sourceDir))
        {
            CopyFolder(directory, Path.Combine(targetDir, Path.GetFileName(directory)));
        }
    }

    private static bool SamePath(string left, string right)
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

    private void RestartAfterDataFolderChange()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (string.IsNullOrEmpty(path))
            {
                FooterText.Text = "Закройте и запустите VieNLink вручную — новая папка данных применится при запуске";
                return;
            }

            var arguments = "--restart";
            if (Path.GetFileName(path).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                var assemblyName = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name;
                var assembly = assemblyName is null
                    ? null
                    : Path.Combine(AppContext.BaseDirectory, assemblyName + ".dll");
                if (assembly is null || !File.Exists(assembly))
                {
                    FooterText.Text = "Закройте и запустите VieNLink вручную — новая папка данных применится при запуске";
                    return;
                }

                arguments = "\"" + assembly + "\" --restart";
            }

            Process.Start(new ProcessStartInfo(path, arguments) { UseShellExecute = true });
            _exitRequested = true;
            Close();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            FooterText.Text = "Не удалось перезапустить автоматически — закройте и запустите VieNLink вручную";
            AppLog.Write("settings", "Не удалось перезапустить приложение после смены папки данных", exception);
        }
    }

    private const string BoostyUrl = "https://boosty.to/vienchik";

    /// <summary>Кнопка «Поддержать на Boosty» в «Общих»: открывает страницу поддержки в браузере.</summary>
    private void OnBoostyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(BoostyUrl) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, "Не удалось открыть ссылку: " + exception.Message, "VieNLink",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

}
