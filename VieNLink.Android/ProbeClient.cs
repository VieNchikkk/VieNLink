using System.Text;
using System.Text.Json;

namespace VieNLink.Mobile;

/// <summary>
/// Основной процесс запускает проверку в :probe и применяет результаты.
/// Проверка не трогает основное ядро и VPN: у неё свой процесс, порты и папка кэша.
/// </summary>
internal static partial class ProbeClient
{
    /// <summary>Ответ на попытку проверки, когда :probe уже занят другой партией.</summary>
    public const string BusyError = "Проверка уже идёт";

    /// <summary>Ответ, когда поиск остановлен пользователем или отменён вызывающим.</summary>
    public const string StoppedError = "Поиск серверов остановлен";

    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static bool IsRunning => Gate.CurrentCount == 0;

    private static CancellationTokenSource? _current;
    private static volatile bool _paused;
    /// <summary>Фоновая остановка :probe; новый ручной запуск ждёт её, чтобы старый
    /// StopProbeProcess не убил только что запущенный процесс проверки.</summary>
    private static Task _stopTask = Task.CompletedTask;

    private static void RequestStopProbe()
    {
        _stopTask = Task.Run(StopProbeProcess);
    }

    /// <summary>
    /// Поиск остановлен пользователем: фоновые партии не запускаются, пока он сам
    /// не нажмёт «Проверить серверы» или кнопку сервиса.
    /// </summary>
    public static bool IsPaused => _paused;

    /// <summary>
    /// Останавливает текущую проверку и приостанавливает фоновый поиск до следующего
    /// явного действия пользователя. Процесс :probe получает команду завершиться,
    /// чтобы не продолжать тратить трафик после отмены.
    /// </summary>
    public static void Cancel()
    {
        _paused = true;
        try
        {
            _current?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Проверка уже завершилась.
        }

        // Не блокируем UI: если :probe завис в native-коде, ожидание системного
        // сервиса или остановки процесса может занять секунды. Журнал тоже пишем в фоне:
        // запись файла на UI-потоке — лишняя задержка нажатия.
        _stopTask = Task.Run(() =>
        {
            StopProbeProcess();
            AppLog.Write("probe", "Поиск серверов остановлен пользователем");
        });
        ReportActivity("Поиск серверов остановлен", 15);
    }

    /// <summary>
    /// Прерывает текущую проверку и гасит :probe, не приостанавливая фоновый поиск.
    /// Нужно кнопке «Отмена» на экране отсева: без остановки процесса он продолжал бы
    /// проверять сервер (до минуты при подтверждении провала) и мог дописать результат
    /// уже после отмены — тот применился бы при следующем запуске как оставшийся.
    /// </summary>
    public static void StopCurrent()
    {
        try
        {
            _current?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Проверка уже завершилась.
        }

        RequestStopProbe();
    }

    /// <summary>Снова разрешает поиск: пользователь нажал «Проверить» или кнопку сервиса.</summary>
    public static void Resume()
    {
        if (_paused)
        {
            _paused = false;
            AppLog.Write("probe", "Поиск серверов возобновлён");
        }
    }

    /// <summary>Гасит отдельный процесс проверки: после отмены ему нечего делать.</summary>
    private static void StopProbeProcess()
    {
        if (TryKillProbeProcess())
        {
            return;
        }

        try
        {
            var context = Android.App.Application.Context;
            var intent = new Android.Content.Intent(context, typeof(ProbeService))
                .SetAction(ProbeProtocol.StopAction);
            context.StartService(intent);
        }
        catch (Exception exception)
        {
            AppLog.Write("probe", "Не удалось остановить процесс проверки", exception);
        }
    }

    /// <summary>
    /// Завершает живой :probe по PID (тот же UID). Так новый запуск гарантированно
    /// получает чистый процесс, даже если прошлая партия не ответила и осталась висеть.
    /// </summary>
    private static bool TryKillProbeProcess()
    {
        try
        {
            if (FindProbeProcess() is { } probe)
            {
                Android.OS.Process.KillProcess(probe.Pid);
                AppLog.Write("probe", "Процесс :probe завершён принудительно");
                return true;
            }
        }
        catch (Exception exception)
        {
            AppLog.Write("probe", "Не удалось принудительно завершить :probe", exception);
        }

        return false;
    }

    private static Android.App.ActivityManager.RunningAppProcessInfo? FindProbeProcess()
    {
        var context = Android.App.Application.Context;
        return context.GetSystemService(Android.Content.Context.ActivityService)
            is Android.App.ActivityManager manager
            ? manager.RunningAppProcesses?.FirstOrDefault(process =>
                string.Equals(process.ProcessName, context.PackageName + ":probe",
                    StringComparison.Ordinal))
            : null;
    }

    /// <summary>
    /// Гасит прошлый :probe и ждёт его выхода (до 3 с). Без ожидания старый процесс
    /// мог дописать файл результатов уже после того, как основной процесс его удалил.
    /// </summary>
    private static async Task StopPreviousProbeAsync(CancellationToken token)
    {
        if (!TryKillProbeProcess())
        {
            return;
        }

        for (var attempt = 0; attempt < 30; attempt++)
        {
            if (!IsProbeProcessAlive())
            {
                return;
            }

            await Task.Delay(100, token).ConfigureAwait(false);
        }

        AppLog.Write("probe", "Прошлый :probe не завершился за 3 с — запускаю новую партию");
    }

    private static bool IsProbeProcessAlive()
    {
        try
        {
            return FindProbeProcess() is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Чистит файлы прошлой партии. Вызывать только после остановки прошлого :probe:
    /// иначе устаревший результат вернулся бы как свежий.
    /// </summary>
    private static void DeleteProbeFiles()
    {
        foreach (var path in new[]
                 {
                     ProbeProtocol.ResultPath,
                     ProbeProtocol.ProgressPath,
                     ProbeProtocol.LivePath,
                 })
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Файл перезапишется новой партией.
            }
        }
    }

    private static string? _activity;
    private static DateTime _activityUntilUtc;

    /// <summary>
    /// Что сейчас делает проверка (включая фоновую): строка для шапки и экрана «Серверы».
    /// Погасает сама, чтобы не застрять на экране после завершения.
    /// </summary>
    public static string? ActivityText =>
        _activity is not null && DateTime.UtcNow < _activityUntilUtc ? _activity : null;

    private static void ReportActivity(string text, int holdSeconds = 10)
    {
        _activity = text;
        _activityUntilUtc = DateTime.UtcNow.AddSeconds(Math.Max(1, holdSeconds));
    }

    /// <summary>Партия ничего не проверяла: все серверы для неё уже свежие.</summary>
    public const string NothingToCheckError = "Проверять нечего: все серверы проверены недавно";
}
