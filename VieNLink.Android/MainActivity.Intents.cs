using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace VieNLink.Mobile;

public sealed partial class MainActivity : BaseActivity
{
    /// <summary>
    /// Поделиться списком: упаковывает ВСЕ текущие рабочие серверы в текстовый файл
    /// (по ссылке на строку) и отдаёт его через «Поделиться» в мессенджеры.
    /// Принимается кнопкой «Добавить серверы» → «Из файла» или шарингом файла в VieNLink.
    /// </summary>
    private void ShareWorkingServers()
    {
        List<ProxyNode> nodes;
        try
        {
            var now = DateTime.UtcNow;
            nodes = NodeStore.Snapshot()
                .Where(node => NodeAvailability.IsCountable(node, onlyMine: false, now) &&
                               !string.IsNullOrWhiteSpace(node.RawLink))
                .OrderByDescending(node => node.OpenDomains)
                .ThenBy(node => node.DelayMs ?? int.MaxValue)
                .ThenByDescending(node => node.SpeedMbps ?? 0)
                .ToList();
        }
        catch (Exception exception)
        {
            AppLog.Write("android", "Не удалось собрать список рабочих серверов", exception);
            Ui.Toast(this, "Не удалось собрать список серверов");
            return;
        }

        if (nodes.Count == 0)
        {
            Ui.Toast(this, "Нет рабочих серверов для отправки");
            return;
        }

        var text = string.Join('\n', nodes.Select(node => node.RawLink.Trim()));
        const string fileName = "vienlink-working-servers.txt";
        Android.Net.Uri? uri = null;
        try
        {
            var dir = new Java.IO.File(CacheDir, "share");
            dir.Mkdirs();
            var file = new Java.IO.File(dir, fileName);
            File.WriteAllText(file.AbsolutePath, text + "\n", new System.Text.UTF8Encoding(false));
            uri = Android.Net.Uri.Parse($"content://{BuildInfo.UpdateAuthority}/{fileName}");
        }
        catch (Exception exception)
        {
            AppLog.Write("android", "Не удалось создать файл списка серверов", exception);
        }

        if (uri is not null)
        {
            try
            {
                var send = new Intent(Intent.ActionSend)
                    .SetType("text/plain")
                    .PutExtra(Intent.ExtraSubject, $"VieNLink — рабочие серверы ({nodes.Count})")
                    .PutExtra(Intent.ExtraStream, uri)
                    .PutExtra(Intent.ExtraText, $"Рабочие серверы VieNLink: {nodes.Count} (файл {fileName})")
                    .AddFlags(ActivityFlags.GrantReadUriPermission);
                send.ClipData = ClipData.NewUri(ContentResolver, "VieNLink servers", uri);
                var handlers = PackageManager?.QueryIntentActivities(send, 0)?.Count ?? 0;
                AppLog.Write("android",
                    $"Поделиться списком: рабочих {nodes.Count}, файл {fileName}, обработчиков {handlers}");
                // Проверка QueryIntentActivities на Android 11+ видит не все приложения:
                // открываем системный выбор напрямую и откатываемся в буфер только при ошибке.
                var chooser = Intent.CreateChooser(send, "Поделиться списком серверов");
                if (chooser is not null)
                {
                    chooser.AddFlags(ActivityFlags.GrantReadUriPermission);
                    StartActivity(chooser);
                    return;
                }
            }
            catch (Exception exception)
            {
                AppLog.Write("android", "Не удалось открыть «Поделиться списком»", exception);
            }
        }

        // Запасной путь: буфер обмена со списком ссылок (если нет обработчика файла).
        try
        {
            var clipboard = (ClipboardManager?)GetSystemService(ClipboardService);
            if (clipboard is not null)
            {
                clipboard.PrimaryClip = ClipData.NewPlainText("VieNLink", text);
                Ui.Toast(this, $"Список рабочих серверов ({nodes.Count}) скопирован");
            }
        }
        catch (Exception exception)
        {
            AppLog.Write("android", "Не удалось скопировать список серверов", exception);
            Ui.Toast(this, "Не удалось поделиться списком серверов");
        }
    }

    // ---------------------------------------------------------------- импорт

    private void HandleImport(Intent? intent)
    {
        // Файл, переданный через «Поделиться» из мессенджера или «Открыть с помощью»:
        // список рабочих серверов VieNLink — читаем и сразу проверяем.
        if (GetSharedFileUri(intent) is { } sharedFile)
        {
            _ = ImportServersFromUriAsync(sharedFile);
            return;
        }

        // Массовый импорт: extra «linksB64» (base64 от списка ссылок, по одной в строке)
        // или «link»/ActionSend с несколькими строками. Один вызов am start вместо
        // десятков — перенос рабочих серверов и источников с ПК за секунды.
        var bulk = ExtractBulkText(intent);
        if (bulk is not null)
        {
            HandleBulkImport(bulk);
            return;
        }

        var payload = ExtractImport(intent);
        if (payload is null)
        {
            return;
        }

        SetConnectionStatus("Импортирую ссылку…");
        _ = Task.Run(async () =>
        {
            try
            {
                NodeStore.EnsureLoaded();
                var before = NodeStore.SnapshotSources().Select(source => source.Id).ToHashSet();
                var message = NodeStore.AddSource(payload, null, mine: false);
                var created = NodeStore.SnapshotSources().FirstOrDefault(source => !before.Contains(source.Id));
                RunOnUiThread(() => SetConnectionStatus(message));
                if (created is null)
                {
                    RunOnUiThread(() => Ui.Toast(this, message));
                    return;
                }

                var progress = new Progress<string>(text => RunOnUiThread(() => SetConnectionStatus(text)));
                var loaded = await NodeStore.ImportSourceAsync(created, progress, CancellationToken.None);
                RunOnUiThread(() =>
                {
                    Ui.Toast(this, loaded);
                    Open(typeof(SourcesActivity));
                });
            }
            catch (Exception exception)
            {
                AppLog.Write("android", "Не удалось импортировать ссылку", exception);
                RunOnUiThread(() => SetConnectionStatus("Импорт не удался: " + exception.Message));
            }
        });
    }

    /// <summary>Текст для массового импорта (linksB64 или многострочный link/ActionSend) или null.</summary>
    private static string? ExtractBulkText(Intent? intent)
    {
        if (intent is null)
        {
            return null;
        }

        var encoded = intent.GetStringExtra("linksB64");
        if (!string.IsNullOrWhiteSpace(encoded))
        {
            try
            {
                return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            }
            catch (FormatException)
            {
                return null;
            }
        }

        // Текстовый шаринг (ActionSend) или «link» с несколькими строками.
        var shared = intent.GetStringExtra("link") ?? intent.GetStringExtra(Intent.ExtraText);
        if (!string.IsNullOrWhiteSpace(shared) &&
            (shared.Contains('\n', StringComparison.Ordinal) || shared.Contains('\r', StringComparison.Ordinal)))
        {
            return shared;
        }

        return null;
    }

    private void HandleBulkImport(string text)
    {
        var trimmed = text.TrimStart();
        // JSON-массив (формат seed: ссылка + результаты проверки с ПК) — серверы сразу
        // рабочие, с задержкой и сервисами, без ожидания перепроверки.
        if (trimmed.StartsWith('[') || trimmed.StartsWith('{'))
        {
            HandleWorkingImport(trimmed);
            return;
        }

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (lines.Count == 0)
        {
            return;
        }

        SetConnectionStatus($"Импортирую: {lines.Count}…");
        AppLog.Write("android", $"Массовый импорт: строк {lines.Count}");
        _ = Task.Run(async () =>
        {
            try
            {
                NodeStore.EnsureLoaded();
                var nodes = new List<ProxyNode>();
                var sources = 0;
                foreach (var line in lines)
                {
                    var scheme = line.Contains("://", StringComparison.Ordinal)
                        ? line[..line.IndexOf("://", StringComparison.Ordinal)].ToLowerInvariant()
                        : string.Empty;
                    if (scheme is "vless" or "vmess" or "trojan" or "ss" or "hysteria2" or "hy2")
                    {
                        var node = LinkParser.Parse(line, "вручную")
                                   ?? SubscriptionParser.Parse(line, "вручную").FirstOrDefault();
                        if (node is not null)
                        {
                            nodes.Add(node);
                        }

                        continue;
                    }

                    var message = NodeStore.AddSource(line, null, mine: false);
                    if (message.StartsWith("Источник добавлен", StringComparison.Ordinal))
                    {
                        sources++;
                    }
                }

                var addedNodes = nodes.Count > 0 ? NodeStore.AddManualBatch(nodes) : 0;
                var summary = $"Импорт: серверов {addedNodes}, источников {sources}";
                AppLog.Write("android", summary);
                RunOnUiThread(() =>
                {
                    SetConnectionStatus(summary);
                    Ui.Toast(this, summary);
                    RefreshHeader();
                });
            }
            catch (Exception exception)
            {
                AppLog.Write("android", "Массовый импорт не удался", exception);
                RunOnUiThread(() => SetConnectionStatus("Массовый импорт не удался: " + exception.Message));
            }
        });
    }

    /// <summary>
    /// Импорт рабочих серверов (JSON как в seed.txt: ссылка + результат проверки с ПК).
    /// Серверы сразу помечаются рабочими и «моими», с задержкой и сервисами.
    /// </summary>
    private void HandleWorkingImport(string json)
    {
        SetConnectionStatus("Импортирую рабочие серверы…");
        AppLog.Write("android", "Массовый импорт: рабочие серверы (JSON)");
        _ = Task.Run(() =>
        {
            try
            {
                NodeStore.EnsureLoaded();
                var nodes = NodeSourceService.ParseSeedLinks(json);
                var added = nodes.Count > 0 ? NodeStore.AddManualBatch(nodes) : 0;
                var summary = $"Импорт: рабочих серверов {added}";
                AppLog.Write("android", summary);
                RunOnUiThread(() =>
                {
                    SetConnectionStatus(summary);
                    Ui.Toast(this, summary);
                    RefreshHeader();
                });
            }
            catch (Exception exception)
            {
                AppLog.Write("android", "Массовый импорт рабочих серверов не удался", exception);
                RunOnUiThread(() => SetConnectionStatus("Импорт рабочих не удался: " + exception.Message));
            }
        });
    }

    private static string? ExtractImport(Intent? intent)
    {
        if (intent is null)
        {
            return null;
        }

        // Отладочная команда: adb … -e link "vless://…" (или linkB64). Поле ввода убрано,
        // поэтому такая ссылка сразу становится источником и попадает в список серверов.
        var extra = intent.GetStringExtra("link")?.Trim();
        if (!string.IsNullOrWhiteSpace(extra))
        {
            return extra;
        }

        var encoded = intent.GetStringExtra("linkB64");
        if (!string.IsNullOrWhiteSpace(encoded))
        {
            try
            {
                return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encoded)).Trim();
            }
            catch (FormatException)
            {
                return null;
            }
        }

        if (intent.Action == Intent.ActionSend)
        {
            var shared = intent.GetStringExtra(Intent.ExtraText)?.Trim();
            return string.IsNullOrWhiteSpace(shared) ? null : shared;
        }

        if (intent.Action == Intent.ActionView && intent.Data is { } uri &&
            uri.Scheme?.Equals("vienlink", StringComparison.OrdinalIgnoreCase) == true)
        {
            var value = uri.GetQueryParameter("url") ?? uri.GetQueryParameter("link");
            if (string.IsNullOrWhiteSpace(value))
            {
                value = uri.LastPathSegment;
            }

            return string.IsNullOrWhiteSpace(value) ? null : Uri.UnescapeDataString(value).Trim();
        }

        return null;
    }

#if DEBUG
    // Отладочные команды для adb (--ez autoConnect true / --ez stopTunnel true).
    // В release-сборке их нет: MainActivity экспортирована (launcher, vienlink://,
    // ActionSend), и любое приложение могло бы дёргать VPN через эти extra.
    private void HandleDebugCommands(Intent? intent)
    {
        if (intent is null)
        {
            return;
        }

        if (intent.GetBooleanExtra("autoConnect", false))
        {
            AppLog.Write("android", "Отладка: автоподключение через ActionAuto");
            _ = VpnStarter.StartUserAutoAsync(this);
        }

        if (intent.GetBooleanExtra("stopTunnel", false))
        {
            VpnStarter.Stop(this);
        }
    }
#endif

    private void OpenNodes()
    {
        var nodes = new Intent(this, typeof(NodesActivity));
        foreach (var key in new[] { "refresh", "test" })
        {
            if (Intent?.HasExtra(key) == true)
            {
                nodes.PutExtra(key, Intent.GetBooleanExtra(key, false));
            }
        }

        var selectTag = Intent?.GetStringExtra("selectTag");
        if (!string.IsNullOrWhiteSpace(selectTag))
        {
            nodes.PutExtra("selectTag", selectTag);
        }

        StartActivity(nodes);
    }
}
