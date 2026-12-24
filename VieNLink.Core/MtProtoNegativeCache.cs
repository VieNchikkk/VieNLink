using System.Security.Cryptography;
using System.Text;

namespace VieNLink;

/// <summary>
/// Негативный кэш MTProto-прокси: проверенные мёртвые прокси не хранятся в списке и
/// кэше (их удаляем сразу), но сутки не проверяются заново — иначе каждый сбор каналов
/// снова гонял бы одни и те же мёртвые прокси. Пришёл свежий рабочий — запись снимается.
/// </summary>
internal static class MtProtoNegativeCache
{
    public const int MaxEntries = 20_000;

    private static readonly object Gate = new();
    private static Dictionary<string, DateTime>? _items;
    private static bool _dirty;

    internal static string? PathOverride { get; set; }
    internal static DateTime? NowOverride { get; set; }

    private static string FilePath => PathOverride ?? AppPaths.MtProtoDeadPath;
    private static DateTime UtcNow => NowOverride ?? DateTime.UtcNow;

    /// <summary>Прокси недавно проверен и не ответил Telegram — не берём его снова.</summary>
    public static bool IsBlocked(MtProtoProxy proxy)
    {
        if (string.IsNullOrWhiteSpace(proxy.Server) || string.IsNullOrWhiteSpace(proxy.Secret))
        {
            return false;
        }

        lock (Gate)
        {
            var now = UtcNow;
            var items = LoadLocked();
            if (PruneLocked(items, now))
            {
                SaveLocked();
            }

            return FindLocked(items, Key(proxy), now);
        }
    }

    /// <summary>Проверка не прошла: запоминаем Id на сутки, сам прокси не храним.</summary>
    public static void RecordDead(MtProtoProxy proxy)
    {
        if (string.IsNullOrWhiteSpace(proxy.Server) || string.IsNullOrWhiteSpace(proxy.Secret))
        {
            return;
        }

        Add(Key(proxy), UtcNow.AddHours(MtProtoRetention.DeadTtlHours));
    }

    /// <summary>Прокси ответил Telegram — снимаем блокировку.</summary>
    public static void Forget(MtProtoProxy proxy)
    {
        if (string.IsNullOrWhiteSpace(proxy.Server) || string.IsNullOrWhiteSpace(proxy.Secret))
        {
            return;
        }

        lock (Gate)
        {
            var items = LoadLocked();
            if (items.Remove(Key(proxy)))
            {
                _dirty = true;
            }
        }
    }

    /// <summary>Сбросить изменения на диск (в конце сбора или партии проверки).</summary>
    public static void Flush()
    {
        lock (Gate)
        {
            if (_items is null || !_dirty)
            {
                return;
            }

            PruneLocked(_items, UtcNow);
            SaveLocked();
        }
    }

    public static int Count
    {
        get
        {
            lock (Gate)
            {
                return LoadLocked().Count;
            }
        }
    }

    internal static void ResetForTests(string? path = null, DateTime? now = null)
    {
        lock (Gate)
        {
            PathOverride = path;
            NowOverride = now;
            _items = null;
            _dirty = false;
        }
    }

    private static string Key(MtProtoProxy proxy)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(proxy.Id)));
        return hash[..24];
    }

    private static Dictionary<string, DateTime> LoadLocked()
    {
        if (_items is not null)
        {
            return _items;
        }

        _items = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var file = JsonFileStore.Read<NegativeCacheFile>(FilePath);
        var now = UtcNow;
        foreach (var item in file?.Items ?? new List<NegativeCacheItem>())
        {
            if (string.IsNullOrWhiteSpace(item.Key) || item.ExpiresUtc <= now)
            {
                continue;
            }

            if (_items.Count >= MaxEntries)
            {
                break;
            }

            _items[item.Key] = item.ExpiresUtc;
        }

        return _items;
    }

    private static bool FindLocked(Dictionary<string, DateTime> items, string key, DateTime now)
    {
        if (!items.TryGetValue(key, out var expires))
        {
            return false;
        }

        if (expires > now)
        {
            return true;
        }

        items.Remove(key);
        _dirty = true;
        return false;
    }

    private static void Add(string key, DateTime expiresUtc)
    {
        lock (Gate)
        {
            var items = LoadLocked();
            if (items.TryGetValue(key, out var current) && current >= expiresUtc)
            {
                return;
            }

            items[key] = expiresUtc;
            _dirty = true;
            TrimLocked(items);
        }
    }

    private static bool PruneLocked(Dictionary<string, DateTime> items, DateTime now)
    {
        var expired = items
            .Where(pair => pair.Value <= now)
            .Select(pair => pair.Key)
            .ToList();
        foreach (var key in expired)
        {
            items.Remove(key);
        }

        return expired.Count > 0;
    }

    private static void TrimLocked(Dictionary<string, DateTime> items)
    {
        if (items.Count <= MaxEntries)
        {
            return;
        }

        var drop = items
            .OrderBy(pair => pair.Value)
            .Take(items.Count - MaxEntries)
            .Select(pair => pair.Key)
            .ToList();
        foreach (var key in drop)
        {
            items.Remove(key);
        }
    }

    private static void SaveLocked()
    {
        try
        {
            JsonFileStore.Write(FilePath, new NegativeCacheFile
            {
                Version = 1,
                SavedAtUtc = UtcNow,
                Items = _items!
                    .Select(pair => new NegativeCacheItem { Key = pair.Key, ExpiresUtc = pair.Value })
                    .ToList(),
            });
            _dirty = false;
        }
        catch (Exception exception)
        {
            AppLog.Write("mtproto", "Не удалось сохранить негативный кэш MTProto", exception);
        }
    }
}
