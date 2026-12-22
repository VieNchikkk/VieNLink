using Android.OS;

namespace VieNLink.Mobile;

/// <summary>
/// Диагностика памяти в журнале (тег «mem»): PSS процесса, managed-куча Mono,
/// Java-куча и native/dalvik. Пишем только при изменении PSS больше чем на 64 МБ
/// или раз в 10 минут — чтобы поймать пик (например, после TUN/проверок) без
/// постоянного шума в журнале. Помогло разобрать жалобу на рост до ~700 МБ.
/// </summary>
internal static class MemoryDiagnostics
{
    private const long StepKb = 64 * 1024;
    private static readonly TimeSpan RepeatInterval = TimeSpan.FromMinutes(10);
    private static long _lastPssKb;
    private static long _lastLoggedUtcTicks;

    public static void Log(string reason)
    {
        try
        {
            var info = new Debug.MemoryInfo();
            Debug.GetMemoryInfo(info);
            var pssKb = (long)info.TotalPss;
            var now = DateTime.UtcNow.Ticks;
            var changed = _lastPssKb == 0 || Math.Abs(pssKb - _lastPssKb) >= StepKb;
            var due = _lastLoggedUtcTicks == 0 || now - _lastLoggedUtcTicks >= RepeatInterval.Ticks;
            if (!changed && !due)
            {
                return;
            }

            _lastPssKb = pssKb;
            _lastLoggedUtcTicks = now;
            var runtime = Java.Lang.Runtime.GetRuntime();
            var javaUsed = runtime is null ? 0 : runtime.TotalMemory() - runtime.FreeMemory();
            var managed = GC.GetTotalMemory(false);
            var committed = GC.GetGCMemoryInfo().TotalCommittedBytes;
            AppLog.Write("mem",
                $"{reason}: PSS {pssKb / 1024} МБ (native {info.NativePss / 1024}, dalvik {info.DalvikPss / 1024}), " +
                $"managed {managed / 1048576} МБ (committed {committed / 1048576}), Java {javaUsed / 1048576} МБ");
        }
        catch (Exception exception)
        {
            Android.Util.Log.Warn("VieNLink", "memory diag: " + exception.Message);
        }
    }
}
