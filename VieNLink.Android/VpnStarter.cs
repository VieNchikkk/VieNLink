using Android.App;
using Android.Content;
using Android.Net;
using Android.OS;

namespace VieNLink.Mobile;

/// <summary>
/// Запуск VPN одинаково из всех экранов: разрешение <c>VpnService.Prepare</c>,
/// foreground-служба и передача готового конфига sing-box.
/// </summary>
internal static class VpnStarter
{
    /// <summary>Намерение запроса разрешения VPN; null — разрешение уже выдано.</summary>
    public static Intent? PrepareRequest(Activity activity) => VpnService.Prepare(activity);

    public static void Start(Context context, string configJson)
    {
        var intent = new Intent(context, typeof(TunnelService)).SetAction(TunnelService.ActionStart);
        if (!string.IsNullOrWhiteSpace(configJson))
        {
            intent.PutExtra(TunnelService.ExtraConfig, configJson);
        }

        StartForeground(context, intent);
    }

    /// <summary>Подключение без готового конфига: служба сама выберет сервер и соберёт конфиг.</summary>
    public static void StartAuto(Context context) =>
        StartForeground(context, new Intent(context, typeof(TunnelService)).SetAction(TunnelService.ActionAuto));

    /// <summary>
    /// Пользовательский запуск сервера: сначала останавливает и дожидается фоновую
    /// проверку отсева, чтобы она не перехватила туннель и не погасила его в конце.
    /// </summary>
    public static async Task StartUserAsync(Context context, string configJson)
    {
        RejectedBootCheckService.BeginUserConnect();
        try
        {
            await WaitRejectedBootCheckAsync().ConfigureAwait(false);
            TunnelService.EndTestTunnel();
            Start(context, configJson);
            await WaitForTunnelStartAsync().ConfigureAwait(false);
        }
        finally
        {
            RejectedBootCheckService.EndUserConnect();
        }
    }

    /// <summary>Пользовательский автозапуск (плитка, --ez autoConnect, после перезагрузки).</summary>
    public static async Task StartUserAutoAsync(Context context)
    {
        RejectedBootCheckService.BeginUserConnect();
        try
        {
            await WaitRejectedBootCheckAsync().ConfigureAwait(false);
            TunnelService.EndTestTunnel();
            StartAuto(context);
            await WaitForTunnelStartAsync().ConfigureAwait(false);
        }
        finally
        {
            RejectedBootCheckService.EndUserConnect();
        }
    }

    /// <summary>
    /// Включение «как в прошлый раз»: если последним был TUN-обход — поднимаем его
    /// с пресетом текущей сети, иначе обычное подключение к серверу.
    /// </summary>
    public static async Task StartPreferredAsync(Context context)
    {
        // В ТВ-сборке TUN-обход вырезан: всегда обычный прокси-сервер.
        if (AndroidSettingsStore.Current.LastRunWasBypass && DeviceProfile.IsTelevision)
        {
            AndroidSettingsStore.Current.LastRunWasBypass = false;
            AndroidSettingsStore.Save();
        }

        if (AndroidSettingsStore.Current.LastRunWasBypass)
        {
            var mode = Enum.TryParse<StreamFragmentMode>(NetworkPresets.ResolvePage(context), out var parsed)
                ? parsed
                : StreamFragmentMode.Oob;
            StartBypass(context, mode);
            return;
        }

        await StartUserAutoAsync(context).ConfigureAwait(false);
    }

    /// <summary>Ждёт завершения фоновой проверки отсева и гасит её тестовый туннель.</summary>
    internal static async Task WaitRejectedBootCheckAsync()
    {
        if (RejectedBootCheckService.IsRunning)
        {
            // Внутри проверка останавливает свой TUN и ждёт до 12 с; даём запас.
            await RejectedBootCheckService.CancelAndWaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Ждёт, пока служба перейдёт из Stopped в Starting/Running: пока идёт этот
    /// переход, фоновая проверка отсева уже не должна успеть стартовать.
    /// </summary>
    internal static async Task WaitForTunnelStartAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (TunnelService.State == TunnelState.Stopped && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    /// <summary>TUN-обход без сервера: служба поднимет форвардер и TUN-конфиг.</summary>
    public static void StartBypass(Context context, StreamFragmentMode mode)
    {
        // В ТВ-сборке TUN-обход вырезан полностью.
        if (DeviceProfile.IsTelevision)
        {
            return;
        }

        StartForeground(context, new Intent(context, typeof(TunnelService))
            .SetAction(TunnelService.ActionBypass)
            .PutExtra(TunnelService.ExtraStrategy, mode.ToString()));
    }

    private static void StartForeground(Context context, Intent intent)
    {
        // Любой запуск (обход или сервер) отменяет идущий подбор стратегии: иначе автоподбор
        // продолжал бы крутить свои форвардеры поверх уже поднятого туннеля.
        StrategyAutotune.CancelActive();
        TunnelService.ClearTunDenied();

        // Начиная с Android 8 службу с уведомлением запускают через StartForegroundService.
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            context.StartForegroundService(intent);
        }
        else
        {
            context.StartService(intent);
        }
    }

    public static void Stop(Context context) => StopCore(context, internalStop: false);

    /// <summary>
    /// Остановка тестового туннеля самой автопроверкой отсева: не отменяет её
    /// CancellationToken (в отличие от пользовательской остановки).
    /// </summary>
    internal static void StopTestTunnel(Context context) => StopCore(context, internalStop: true);

    private static void StopCore(Context context, bool internalStop)
    {
        var intent = new Intent(context, typeof(TunnelService)).SetAction(TunnelService.ActionStop);
        if (internalStop)
        {
            intent.PutExtra(TunnelService.ExtraInternalStop, true);
        }

        // Остановка не показывает уведомление: StartForegroundService здесь привёл бы
        // к падению «не вызван startForeground». Приложение на экране — StartService можно.
        // В самом сервисе ветка ActionStop всё равно сначала вызывает startForeground:
        // на некоторых оболочках/из плитки такой старт приходит как foreground-запуск.
        context.StartService(intent);
    }

    /// <summary>TUN-обход сейчас работает.</summary>
    public static bool IsBypassRunning =>
        TunnelService.State == TunnelState.Running && TunnelService.IsBypassMode;

    /// <summary>Прокси-сервер сейчас работает.</summary>
    public static bool IsServerRunning =>
        TunnelService.State == TunnelState.Running && !TunnelService.IsBypassMode;

    /// <summary>Режимы взаимоисключающие: обход нельзя включать поверх сервера.</summary>
    public static bool CanStartBypass(out string reason)
    {
        if (DeviceProfile.IsTelevision)
        {
            reason = "TUN-обход отключён в ТВ-сборке";
            return false;
        }

        if (IsServerRunning)
        {
            reason = "Сначала отключите прокси-сервер";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>Сервер нельзя включать поверх TUN-обхода.</summary>
    public static bool CanStartServer(out string reason)
    {
        if (IsBypassRunning)
        {
            reason = "Сначала выключите TUN-обход";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>
    /// Активен ли сейчас VPN другого приложения (наш туннель при этом не запущен).
    /// Android разрешает одновременно только один VpnService: пока чужой VPN (Happ и т.п.)
    /// занимает слот, наш TUN не поднимется с «bad file descriptor». Фоновые попытки
    /// подключения в это время нужно отложить, а не считать серверы нерабочими.
    /// </summary>
    public static bool IsOtherVpnActive(Context? context = null)
    {
        if (TunnelService.State != TunnelState.Stopped || CoreRuntime.IsRunning)
        {
            return false;
        }

        // NetworkCapabilities.OwnerUid доступен только с API 30; на более старых версиях
        // нельзя отличить свою ещё не исчезнувшую VPN-сеть от чужой — не выдаём ложное «занято».
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            return false;
        }

        try
        {
            var manager = (ConnectivityManager?)(context ?? Android.App.Application.Context)
                .GetSystemService(Context.ConnectivityService);
            if (manager is null)
            {
                return false;
            }

            foreach (var network in NetworkCompat.AllNetworks(manager))
            {
                var capabilities = manager.GetNetworkCapabilities(network);
                if (capabilities is null)
                {
                    continue;
                }

                if (!capabilities.HasTransport(TransportType.Vpn))
                {
                    continue;
                }

                // Своя VPN-сеть может ещё не исчезнуть из списка при остановке — не путаем.
                if (capabilities.OwnerUid == Android.OS.Process.MyUid())
                {
                    continue;
                }

                return true;
            }
        }
        catch (Exception exception)
        {
            Android.Util.Log.Warn("VieNLink", "проверка активного VPN: " + exception.Message);
        }

        return false;
    }

    /// <summary>Человеческое описание состояния службы для экранов.</summary>
    public static string StateLabel => TunnelService.State switch
    {
        TunnelState.Running => "Туннель работает",
        TunnelState.Starting => "Подключаюсь…",
        _ => "VPN не подключён",
    };
}
