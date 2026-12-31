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
    /// Сервер вручную: ссылка с ключом (vless://…) или IP:порт сервера, который уже есть
    /// в списках. Добавленный сервер проверяется вне общей очереди и сразу подключается.
    /// </summary>
    private void ShowAddServerDialog()
    {
        var input = new EditText(this)
        {
            Hint = "vless://… или 1.2.3.4:443",
        };
        input.SetSingleLine(false);
        input.SetMaxLines(4);
        Ui.StyleSystemText(input, 14.5f);
        input.SetTextColor(P.TextSoft());
        input.SetHintTextColor(P.Muted);
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("Добавить серверы");
        builder.SetMessage("Вставьте ссылку с ключом (vless://, vmess://, trojan://, ss://, hysteria2://), " +
                           "IP:порт сервера из списков или выберите файл со списком рабочих серверов VieNLink " +
                           "(vienlink-working-servers.txt). Добавленные серверы сразу проверяются.");
        builder.SetView(input);
        builder.SetPositiveButton("Добавить и проверить", (_, _) => _ = AddServerAndConnectAsync(input.Text));
        builder.SetNeutralButton("Из файла", (_, _) => PickServersFile());
        builder.SetNegativeButton("Отмена", (_, _) => { });
        var dialog = builder.Create();
        if (dialog is null)
        {
            return;
        }

        dialog.Show();
    }

    /// <summary>Список рабочих серверов (файл .txt): выбор через системный файловый диалог.</summary>
    private void PickServersFile()
    {
        try
        {
            var pick = new Intent(Intent.ActionOpenDocument)
                .AddCategory(Intent.CategoryOpenable)
                .SetType("*/*");
            StartActivityForResult(pick, ImportFileRequestCode);
        }
        catch (Exception exception)
        {
            AppLog.Write("android", "Не удалось открыть выбор файла", exception);
            Ui.Toast(this, "Не удалось открыть выбор файла: " + exception.Message);
        }
    }

    private async Task AddServerAndConnectAsync(string? text)
    {
        var raw = (text ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            return;
        }

        // Несколько строк или несколько ссылок — это уже список: импортируем и проверяем все.
        if (raw.Contains('\n') || raw.Contains('\r') || CountSchemeLinks(raw) > 1)
        {
            await ImportServersTextAsync(raw);
            return;
        }

        if (_connecting)
        {
            Ui.Toast(this, "Подключение уже идёт");
            return;
        }

        _connecting = true;
        var cts = new CancellationTokenSource();
        _connectCts = cts;
        try
        {
            await Task.Run(() => NodeStore.EnsureLoaded(), cts.Token);
            List<ProxyNode> candidates;
            if (raw.Contains("://", StringComparison.Ordinal))
            {
                var node = LinkParser.Parse(raw, "вручную")
                           ?? SubscriptionParser.Parse(raw, "вручную").FirstOrDefault();
                if (node is null)
                {
                    Ui.Toast(this, "Ссылка не разобралась: нужна ссылка на один сервер с ключом");
                    return;
                }

                await Task.Run(() => NodeStore.AddManual(node));
                candidates = new List<ProxyNode> { node };
            }
            else
            {
                var host = raw;
                var port = 0;
                var colon = raw.LastIndexOf(':');
                if (colon > 0 && int.TryParse(raw[(colon + 1)..], out var parsedPort))
                {
                    host = raw[..colon].Trim();
                    port = parsedPort;
                }

                candidates = NodeStore.Snapshot()
                    .Where(node => node.Status != NodeStatus.Dead &&
                                   node.Server.Equals(host, StringComparison.OrdinalIgnoreCase) &&
                                   (port == 0 || node.Port == port))
                    .Take(6)
                    .ToList();
                if (candidates.Count == 0)
                {
                    Ui.Toast(this,
                        $"Сервер {host}{(port > 0 ? ":" + port : string.Empty)} не найден в списках. " +
                        "Добавьте ссылку с ключом (vless://…).");
                    return;
                }
            }

            ReportConnect("Проверяю добавленный сервер…");
            var progress = new Progress<ProbeProgress>(state => ReportConnect(state.Describe()));
            var summary = await ProbeClient.RunUserAsync(candidates, cts.Token, progress);
            if (summary.Error is not null && summary.Tested == 0)
            {
                ReportConnect(summary.Error);
                return;
            }

            var now = DateTime.UtcNow;
            var best = candidates
                .Where(node => NodeAvailability.IsUsable(
                    node, ProbeProfile.SelectionFreshMinutes, NodeStore.Settings.ConnectOnlyMine, now))
                .OrderByDescending(node => NodeRanking.QualityStars(node))
                .ThenBy(node => node.DelayMs ?? int.MaxValue)
                .ThenByDescending(node => node.OpenDomains)
                .FirstOrDefault();
            if (best is null)
            {
                ReportConnect("Сервер не ответил");
                Ui.Toast(this, "Добавленный сервер не открыл проверочные сайты");
                return;
            }

            NodeStore.Select(best);
            var built = await Task.Run(() =>
            {
                var config = NodeStore.BuildTunnelConfig(out var error);
                return (Config: config, Error: error);
            });
            if (built.Config is null)
            {
                ReportConnect(built.Error ?? "Не удалось собрать конфиг");
                return;
            }

            _speedMeasured = false;
            _activeService = null;
            ReportConnect($"{best.Server}:{best.Port} · {best.DisplayDelay}");
            Ui.Toast(this, $"Сервер добавлен · {best.DisplayDelay}");
            await StartWithConfigAsync(built.Config);
        }
        catch (System.OperationCanceledException)
        {
            ReportConnect("Проверка отменена");
        }
        catch (Exception exception)
        {
            AppLog.Write("android", "Добавление сервера не удалось", exception);
            ReportConnect("Ошибка: " + exception.Message);
        }
        finally
        {
            _connecting = false;
            _connectText = null;
            if (ReferenceEquals(_connectCts, cts))
            {
                _connectCts = null;
            }

            cts.Dispose();
            ScheduleHeaderRefresh();
        }
    }

    private static int CountSchemeLinks(string text)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf("://", index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += 3;
        }

        return count;
    }

    /// <summary>
    /// Ссылка на файл из входящего Intent (шаринг файла из мессенджера или «Открыть с
    /// помощью»): content:// или file://. Ссылки vienlink:// и обычный текст — не файл.
    /// </summary>
    private static Android.Net.Uri? GetSharedFileUri(Intent? intent)
    {
        if (intent is null)
        {
            return null;
        }

        Android.Net.Uri? uri = null;
        if (intent.Action == Intent.ActionSend)
        {
            try
            {
                if (OperatingSystem.IsAndroidVersionAtLeast(33))
                {
                    var uriClass = Java.Lang.Class.FromType(typeof(Android.Net.Uri));
                    uri = uriClass is null
                        ? null
                        : intent.GetParcelableExtra(Intent.ExtraStream, uriClass) as Android.Net.Uri;
                }
                else
                {
                    uri = intent.GetParcelableExtra(Intent.ExtraStream) as Android.Net.Uri;
                }
            }
            catch (Exception)
            {
                uri = null;
            }

            if (uri is null && intent.ClipData is { ItemCount: > 0 })
            {
                uri = intent.ClipData.GetItemAt(0)?.Uri;
            }
        }
        else if (intent.Action == Intent.ActionView)
        {
            uri = intent.Data;
        }

        if (uri is null)
        {
            return null;
        }

        var scheme = uri.Scheme ?? string.Empty;
        return scheme.Equals("content", StringComparison.OrdinalIgnoreCase) ||
               scheme.Equals("file", StringComparison.OrdinalIgnoreCase)
            ? uri
            : null;
    }

    /// <summary>Читает файл со списком серверов и сразу проверяет их (лучший — подключает).</summary>
    private async Task ImportServersFromUriAsync(Android.Net.Uri uri)
    {
        string text;
        try
        {
            using var stream = ContentResolver!.OpenInputStream(uri);
            if (stream is null)
            {
                Ui.Toast(this, "Не удалось открыть файл");
                return;
            }

            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            var buffer = new char[64 * 1024];
            var builder = new System.Text.StringBuilder();
            int read;
            while ((read = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                builder.Append(buffer, 0, read);
                if (builder.Length > 2_000_000)
                {
                    break;
                }
            }

            text = builder.ToString();
        }
        catch (Exception exception)
        {
            AppLog.Write("android", "Не удалось прочитать файл со списком серверов", exception);
            Ui.Toast(this, "Не удалось прочитать файл: " + exception.Message);
            return;
        }

        await ImportServersTextAsync(text);
    }

    /// <summary>Разбирает файл списка: JSON seed или текстовый/base64 список ссылок.</summary>
    private static List<ProxyNode> ParseImportedServers(string text)
    {
        var trimmed = (text ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return new List<ProxyNode>();
        }

        if (trimmed.StartsWith('[') || trimmed.StartsWith('{'))
        {
            try
            {
                var seed = NodeSourceService.ParseSeedLinks(trimmed);
                if (seed.Count > 0)
                {
                    return seed.DistinctBy(node => node.Id).ToList();
                }
            }
            catch (Exception)
            {
                // Не JSON — пробуем как список ссылок ниже.
            }
        }

        var nodes = new List<ProxyNode>();
        try
        {
            nodes.AddRange(SubscriptionParser.Parse(trimmed, "файл"));
        }
        catch (Exception)
        {
            // Построчный разбор ниже.
        }

        if (nodes.Count == 0)
        {
            foreach (var line in trimmed.Replace("\r\n", "\n").Replace('\r', '\n')
                         .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                         .Distinct(StringComparer.Ordinal))
            {
                if (!line.Contains("://", StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    var node = LinkParser.Parse(line, "файл")
                               ?? SubscriptionParser.Parse(line, "файл").FirstOrDefault();
                    if (node is not null)
                    {
                        nodes.Add(node);
                    }
                }
                catch (Exception)
                {
                    // Битая строка — пропускаем.
                }
            }
        }

        return nodes
            .GroupBy(node => node.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
    }

    /// <summary>
    /// Импорт списка серверов (из файла или вставленного текста): добавляет их как
    /// «мои», сразу проверяет вне общей очереди и подключает лучший рабочий.
    /// </summary>
    private async Task ImportServersTextAsync(string text)
    {
        if (_connecting)
        {
            Ui.Toast(this, "Подключение уже идёт");
            return;
        }

        _connecting = true;
        var cts = new CancellationTokenSource();
        _connectCts = cts;
        try
        {
            ReportConnect("Разбираю список серверов…");
            var nodes = await Task.Run(() => ParseImportedServers(text), cts.Token);
            if (nodes.Count == 0)
            {
                ReportConnect("В списке не найдено ссылок на серверы");
                Ui.Toast(this, "В файле не найдено ссылок на серверы");
                return;
            }

            await Task.Run(() => NodeStore.EnsureLoaded(), cts.Token);
            var added = await Task.Run(() => NodeStore.AddManualBatch(nodes), cts.Token);
            AppLog.Write("android",
                $"Импорт списка серверов: в списке {nodes.Count}, добавлено {added} — проверяю");
            ReportConnect($"Проверяю серверы из списка: {nodes.Count}…");
            var progress = new Progress<ProbeProgress>(state => ReportConnect(state.Describe()));
            var summary = await ProbeClient.RunUserAsync(nodes, cts.Token, progress);
            if (summary.Error is not null && summary.Tested == 0)
            {
                ReportConnect(summary.Error);
                Ui.Toast(this, summary.Error);
                return;
            }

            var now = DateTime.UtcNow;
            var ids = nodes.Select(node => node.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var usable = NodeStore.Snapshot()
                .Where(node => ids.Contains(node.Id) &&
                               NodeAvailability.IsUsable(
                                   node, ProbeProfile.SelectionFreshMinutes,
                                   NodeStore.Settings.ConnectOnlyMine, now))
                .OrderByDescending(node => NodeRanking.QualityStars(node))
                .ThenBy(node => node.DelayMs ?? int.MaxValue)
                .ThenByDescending(node => node.OpenDomains)
                .FirstOrDefault();
            var result = $"Проверено {summary.Tested}: рабочих {summary.Working}";
            AppLog.Write("android", "Импорт списка серверов: " + result);
            RefreshHeader();
            if (usable is null)
            {
                ReportConnect(result + " — рабочих серверов нет");
                Ui.Toast(this, result + " · рабочих серверов нет");
                return;
            }

            NodeStore.Select(usable);
            var built = await Task.Run(() =>
            {
                var config = NodeStore.BuildTunnelConfig(out var error);
                return (Config: config, Error: error);
            });
            ReportConnect(result + $" · лучший {usable.Server}:{usable.Port} · {usable.DisplayDelay}");
            Ui.Toast(this, result + $" · подключаюсь: {usable.DisplayDelay}");
            if (built.Config is null)
            {
                ReportConnect(built.Error ?? "Не удалось собрать конфиг");
                return;
            }

            _speedMeasured = false;
            _activeService = null;
            await StartWithConfigAsync(built.Config);
        }
        catch (System.OperationCanceledException)
        {
            ReportConnect("Проверка отменена");
        }
        catch (Exception exception)
        {
            AppLog.Write("android", "Импорт списка серверов не удался", exception);
            ReportConnect("Ошибка: " + exception.Message);
        }
        finally
        {
            _connecting = false;
            _connectText = null;
            if (ReferenceEquals(_connectCts, cts))
            {
                _connectCts = null;
            }

            cts.Dispose();
            ScheduleHeaderRefresh();
        }
    }
}
