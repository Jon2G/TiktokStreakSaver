using System.Text.Json;
using TiktokStreakSaver.Models;
using TiktokStreakSaver.Services.Storage;

namespace TiktokStreakSaver.Services;

/// <summary>
/// Service for managing app settings and persistent storage
/// </summary>
[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public class SettingsService
{
    private readonly IAppStorage _storage = AppStorageProvider.Current;

    private const string FriendsListKey = "friends_list";
    private const string MessageTextKey = "message_text";
    private const string LastRunKey = "last_run";
    private const string IsScheduledKey = "is_scheduled";
    private const string RunHistoryKey = "run_history";
    private const string IntervalHoursKey = "interval_hours";
    private const string SkipUnreachableUsersKey = "skip_unreachable_users";
    private const string UseFixedTimeKey = "use_fixed_time";
    private const string FixedTimeHourKey = "fixed_time_hour";
    private const string FixedTimeMinuteKey = "fixed_time_minute";
    private const string NextScheduledRunKey = "next_scheduled_run";
    private const string ChatPriorityKey = "chat_priority";
    private const string AppLanguageKey = "app_language";
    private const string UpdateChannelKey = "update_channel";

    // ── Resilience: retry tracking + event-driven recovery flags ──
    private const string RetryCountTodayKey = "retry_count_today";
    private const string RetryCountDateKey = "retry_count_date";
    private const string LastRunFailedKey = "last_run_failed";
    private const string LastRunFailureReasonKey = "last_run_failure_reason";
    private const string BatteryAnticipationDateKey = "battery_anticipation_date";
    private const string SendOnBatteryLowKey = "send_on_battery_low";

    /// <summary>
    /// Maximum hourly retries per calendar day, in addition to the original scheduled run.
    /// </summary>
    public const int MaxRetriesPerDay = 3;

    /// <summary>Failure-reason value: the run was skipped because there was no Wi‑Fi/cellular.</summary>
    public const string FailureReasonNoNetwork = "no_network";

    /// <summary>Failure-reason value: the run completed but one or more messages failed to send.</summary>
    public const string FailureReasonSendError = "send_error";

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(AppJsonSerialization.Settings)
        {
            TypeInfoResolver = AppJsonContext.Default
        };
        return options;
    }

    /// <summary>
    /// Default message to send (kept from original; do NOT change to "Streak").
    /// </summary>
    public static string DefaultMessage => Localization.L.T("Default_streak_message");

    /// <summary>
    /// Default interval in hours.
    /// </summary>
    public const int DefaultIntervalHours = 23;
    public const string ChatPriorityMixed = "mixed";
    public const string ChatPriorityFriendsFirst = "friends_first";
    public const string ChatPriorityGroupsFirst = "groups_first";

    #region Friends List

    private string ReadFriendsListJson()
    {
#if IOS
        var fromFile = Platforms.iOS.Services.IosFriendsFileStorage.ReadJson(migrateFromDefaults: true);
        if (!string.IsNullOrWhiteSpace(fromFile))
            return fromFile;
#endif
        return _storage.GetString(FriendsListKey, string.Empty);
    }

    private bool TryDeserializeFriends(string json, out List<FriendConfig>? friends)
    {
        friends = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            friends = new List<FriendConfig>();
            return true;
        }

        try
        {
            friends = JsonSerializer.Deserialize(json, AppJsonContext.Default.ListFriendConfig);
            if (friends != null)
                return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"TryDeserializeFriends source-gen failed: {ex.Message}");
        }

        try
        {
            friends = JsonSerializer.Deserialize<List<FriendConfig>>(json, JsonOptions);
            return friends != null;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"TryDeserializeFriends fallback failed: {ex.Message}");
            friends = null;
            return false;
        }
    }

    private bool TryLoadFriendsList(out List<FriendConfig>? friends, out string? error)
    {
        friends = null;
        error = null;

        var json = ReadFriendsListJson();
        if (string.IsNullOrWhiteSpace(json))
        {
            friends = new List<FriendConfig>();
            return true;
        }

        if (TryDeserializeFriends(json, out friends))
            return true;

#if IOS
        TryRecoverFriendsListFromStandardDefaults();
        json = ReadFriendsListJson();
        if (!string.IsNullOrWhiteSpace(json) && TryDeserializeFriends(json, out friends))
            return true;

        json = _storage.GetString(FriendsListKey, string.Empty);
        if (!string.IsNullOrWhiteSpace(json) && TryDeserializeFriends(json, out friends))
        {
            Platforms.iOS.Services.IosFriendsFileStorage.WriteJson(json);
            return true;
        }
#endif

        error = "Could not read saved friends list.";
        return false;
    }

    public List<FriendConfig> GetFriendsList()
    {
        if (TryLoadFriendsList(out var friends, out _))
            return friends ?? new List<FriendConfig>();

        return new List<FriendConfig>();
    }

    public bool TrySaveFriendsList(List<FriendConfig> friends, out string? error)
    {
        error = null;
        var json = JsonSerializer.Serialize(friends, AppJsonContext.Default.ListFriendConfig);

        if (!TryDeserializeFriends(json, out _))
        {
            error = "Could not serialize friends list.";
            return false;
        }

#if IOS
        if (!Platforms.iOS.Services.IosFriendsFileStorage.WriteJson(json))
        {
            error = "Could not write friends file.";
            return false;
        }
#endif

        _storage.SetString(FriendsListKey, json);

        var readBack = ReadFriendsListJson();
        if (string.IsNullOrWhiteSpace(readBack) || !TryDeserializeFriends(readBack, out var parsed) || parsed == null)
        {
            error = "Friends list did not persist on this device.";
            return false;
        }

        return true;
    }

    public void SaveFriendsList(List<FriendConfig> friends)
    {
        TrySaveFriendsList(friends, out _);
    }

#if IOS
    private void TryRecoverFriendsListFromStandardDefaults()
    {
        Platforms.iOS.Services.AppGroupAppStorage.TryCopyNonEmptyStringFromStandard(
            FriendsListKey, _storage);
    }
#endif

    public bool TryAddFriend(FriendConfig friend, out string? error)
    {
        if (!TryLoadFriendsList(out var friends, out error) || friends == null)
            friends = new List<FriendConfig>();

        friends.Add(friend);
        return TrySaveFriendsList(friends, out error);
    }

    public void AddFriend(FriendConfig friend)
    {
        TryAddFriend(friend, out _);
    }

    public void RemoveFriend(string friendId)
    {
        var friends = GetFriendsList();
        friends.RemoveAll(f => f.Id == friendId);
        SaveFriendsList(friends);
        AvatarStore.Delete(friendId);
    }

    public void UpdateFriend(FriendConfig friend)
    {
        var friends = GetFriendsList();
        var index = friends.FindIndex(f => f.Id == friend.Id);
        if (index >= 0)
        {
            friends[index] = friend;
            SaveFriendsList(friends);
        }
    }

    public List<FriendConfig> GetEnabledFriends()
    {
        return GetFriendsList().Where(f => f.IsEnabled).ToList();
    }

    #endregion

    #region Message Configuration

    public string GetMessageText()
    {
        var fromFile = TryReadMessageTextFile();
        if (fromFile != null)
            return fromFile;

        var stored = _storage.GetString(MessageTextKey, string.Empty);
        return string.IsNullOrEmpty(stored) ? DefaultMessage : stored;
    }

    public void SetMessageText(string message)
    {
        var text = message ?? string.Empty;
        _storage.SetString(MessageTextKey, text);
        TryWriteMessageTextFile(text);
    }

    private static string SharedStorageDirectory
    {
        get
        {
#if IOS
            return Platforms.iOS.Services.AppGroupPaths.SharedStorageDirectory;
#else
            return FileSystem.AppDataDirectory;
#endif
        }
    }

    private static string MessageTextFilePath =>
        Path.Combine(SharedStorageDirectory, AppConstants.MessageTextFileName);

    private static string RandomizeMessagesFlagFilePath =>
        Path.Combine(SharedStorageDirectory, AppConstants.RandomizeMessagesFlagFileName);

    private static string? TryReadMessageTextFile()
    {
        try
        {
            if (!File.Exists(MessageTextFilePath))
                return null;

            return File.ReadAllText(MessageTextFilePath);
        }
        catch
        {
            return null;
        }
    }

    private static void TryWriteMessageTextFile(string text)
    {
        TryWriteTextFile(MessageTextFilePath, text);
    }

    private static void TryWriteTextFile(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, text);
            if (File.Exists(path))
                File.Delete(path);
            File.Move(temp, path);
        }
        catch
        {
            // UserDefaults / Preferences mirror remains the fallback.
        }
    }

    private static bool? TryReadBoolFlagFile(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            var text = File.ReadAllText(path).Trim();
            if (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1")
                return true;
            if (text.Equals("false", StringComparison.OrdinalIgnoreCase) || text == "0")
                return false;

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static void TryWriteBoolFlagFile(string path, bool value) =>
        TryWriteTextFile(path, value ? "true" : "false");

    // ── Randomized Normal Messages ──

    private const string RandomizeNormalMessagesKey = "randomize_normal_messages";

    /// <summary>
    /// Built-in streak messages matching the app language (Spanish, French, Portuguese, German, Italian, otherwise English).
    /// </summary>
    public static List<string> BuiltInStreakMessages =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
        {
            "es" => SpanishStreakMessages,
            "fr" => FrenchStreakMessages,
            "pt" => PortugueseStreakMessages,
            "de" => GermanStreakMessages,
            "it" => ItalianStreakMessages,
            _ => EnglishStreakMessages
        };

    /// <summary>
    /// 50 built-in short streak messages for randomized normal-mode sends.
    /// </summary>
    public static readonly List<string> EnglishStreakMessages = new()
    {
        "Streak",
        "streak",
        "streakk",
        "streaak",
        "streaakkk",
        "streaaak",
        "strk",
        "Strk",
        "s",
        "S",
        "streaks",
        "Streaks",
        "streakss",
        "streak lol",
        "yo streak",
        "yoo streak",
        "yoo streakk",
        "hey streak",
        "hii streak",
        "hi streak",
        "heyy streak",
        "streak hii",
        "streak hi",
        "streak yo",
        "streak yoo",
        "streakkk",
        "strek",
        "streek",
        "streeek",
        "streeeek",
        "yo",
        "yoo",
        "yooo",
        "hey",
        "hii",
        "heyy",
        "heyyy",
        "here",
        "heree",
        "strkeee",
        "streak rn",
        "quick streak",
        "streakk lol",
        "streak lmao",
        "lol streak",
        "streaaakk",
        "streakkk lol",
        "daily streak",
        "streak streak",
        "ayo streak"
    };

    /// <summary>
    /// 50 short streak messages popular in Spanish.
    /// </summary>
    public static readonly List<string> SpanishStreakMessages = new()
    {
        "Racha",
        "racha",
        "rachaa",
        "rachitaa",
        "la racha",
        "va la racha",
        "racha del día",
        "aquí va la racha",
        "no se pierda la racha",
        "rachaaa jaja",
        "holaa racha",
        "hey racha",
        "buenas, racha",
        "buenos días, racha",
        "buenas noches, racha",
        "qué onda, racha",
        "qué tal, racha",
        "qué rollo, racha",
        "qué hubo, racha",
        "y la racha?",
        "paso por la racha",
        "racha y me voy",
        "racha rápida",
        "racha express",
        "cumpliendo con la racha",
        "la rachita de hoy",
        "no rompas la racha",
        "seguimos con la racha",
        "racha sagrada",
        "ándale, la racha",
        "va que va, racha",
        "sale la racha",
        "aquí reportándome",
        "presente",
        "pasando lista",
        "saludooos",
        "holiii",
        "holaaa",
        "quiubo",
        "qué onda",
        "ey, tú",
        "toy aquí",
        "no me olvides",
        "te toca, racha",
        "racha o muere",
        "racha nivel pro",
        "un día más",
        "otro día de racha",
        "la del día",
        "rachaaa 🔥"
    };

    /// <summary>
    /// 50 short streak messages popular in Portuguese.
    /// </summary>
    public static readonly List<string> PortugueseStreakMessages = new()
    {
        "foguinho",
        "foguinhooo",
        "sequência",
        "sequênciaa",
        "fogo",
        "fogooo",
        "chama",
        "chaminha",
        "oi",
        "oii",
        "oiii",
        "oiê",
        "e aí",
        "eai",
        "salve",
        "fala",
        "bom dia",
        "boa tarde",
        "boa noite",
        "tudo bem?",
        "suave?",
        "de boa?",
        "🔥",
        "🔥🔥",
        "🔥🔥🔥",
        "✨",
        "👋",
        "😄",
        "foguinho 🔥",
        "sequência 🔥",
        "oi 🔥",
        "bora 🔥",
        "mantendo 🔥",
        "não deixa apagar",
        "foguinho do dia",
        "passando aqui",
        "só o foguinho",
        "pra não perder",
        "olha o fogo",
        "fogo aceso",
        "f",
        "ff",
        "seq",
        "fgnh",
        "alô",
        "aloha",
        "beijo",
        "até mais",
        "presente",
        "cheguei",
    };

    /// <summary>
    /// 50 short streak messages popular in German.
    /// </summary>
    public static readonly List<string> GermanStreakMessages = new()
    {
        "Flamme",
        "Flammeee",
        "Flämmchen",
        "Feuer",
        "Feueeer",
        "Streak",
        "Streakkk",
        "hi",
        "hii",
        "hiii",
        "hey",
        "heyy",
        "heyyy",
        "hallo",
        "halloo",
        "moin",
        "servus",
        "na?",
        "naaa",
        "na du",
        "alles klar?",
        "wie gehts?",
        "guten Morgen",
        "guten Abend",
        "gute Nacht",
        "🔥",
        "🔥🔥",
        "🔥🔥🔥",
        "✨",
        "👋",
        "😄",
        "Flamme 🔥",
        "Streak 🔥",
        "hi 🔥",
        "Feuer frei 🔥",
        "nicht ausgehen lassen",
        "Tagesflamme",
        "kurz da",
        "nur die Flamme",
        "damit sie bleibt",
        "bin da",
        "Flamme an",
        "F",
        "ff",
        "strk",
        "huhu",
        "jo",
        "yo",
        "bis später",
        "LG",
    };

    /// <summary>
    /// 50 short streak messages popular in Italian.
    /// </summary>
    public static readonly List<string> ItalianStreakMessages = new()
    {
        "fiamma",
        "fiammaaa",
        "fiammella",
        "fuoco",
        "fuocooo",
        "serie",
        "seriee",
        "ciao",
        "ciaoo",
        "ciaooo",
        "hey",
        "heyy",
        "ehi",
        "ehilà",
        "we",
        "bella",
        "buongiorno",
        "buonasera",
        "buonanotte",
        "come va?",
        "tutto bene?",
        "tutto ok?",
        "che fai?",
        "🔥",
        "🔥🔥",
        "🔥🔥🔥",
        "✨",
        "👋",
        "😄",
        "fiamma 🔥",
        "serie 🔥",
        "ciao 🔥",
        "dai 🔥",
        "teniamola accesa",
        "non spegnerla",
        "fiamma del giorno",
        "passo di qui",
        "solo la fiamma",
        "per non perderla",
        "ci sono",
        "fuoco acceso",
        "f",
        "ff",
        "srs",
        "salve",
        "yo",
        "un saluto",
        "a dopo",
        "presente",
        "eccomi",
    };

    /// <summary>
    /// 50 short streak messages popular in French.
    /// </summary>
    public static readonly List<string> FrenchStreakMessages = new()
    {
        "Flamme",
        "flamme",
        "la flamme",
        "flammes",
        "flammee",
        "petite flamme",
        "la flamme du jour",
        "voilà ta flamme",
        "flamme quotidienne",
        "on garde la flamme",
        "flamme avant d'oublier",
        "coucou flamme",
        "salut, flamme",
        "hello flamme",
        "bonjour, flamme",
        "bonsoir, flamme",
        "ça dit quoi, flamme",
        "wesh la flamme",
        "yo la flamme",
        "flamme rapide",
        "juste la flamme",
        "je passe pour la flamme",
        "flamme et je file",
        "casse pas la flamme",
        "on lâche rien",
        "flamme sacrée",
        "un jour de plus",
        "encore une",
        "la voilà",
        "présent",
        "coucouuu",
        "salut salut",
        "hellooo",
        "yo",
        "wesh",
        "ça va ?",
        "quoi de neuf",
        "petit coucou",
        "bisous",
        "m'oublie pas",
        "à toi",
        "allez, flamme",
        "flamme express",
        "flamme mdr",
        "ptdr la flamme",
        "hop, flamme",
        "et une flamme",
        "flamme du soir",
        "flamme du matin",
        "flammeee 🔥"
    };

    /// <summary>
    /// Get whether randomized built-in messages are enabled for normal mode
    /// </summary>
    public bool GetRandomizeNormalMessages()
    {
        var fromFile = TryReadBoolFlagFile(RandomizeMessagesFlagFilePath);
        if (fromFile.HasValue)
            return fromFile.Value;

        return _storage.GetBool(RandomizeNormalMessagesKey, false);
    }

    /// <summary>
    /// Set whether randomized built-in messages are enabled for normal mode
    /// </summary>
    public void SetRandomizeNormalMessages(bool enabled)
    {
        _storage.SetBool(RandomizeNormalMessagesKey, enabled);
        TryWriteBoolFlagFile(RandomizeMessagesFlagFilePath, enabled);
    }

    #endregion

    #region Scheduling

    /// <summary>
    /// Interval between automatic runs, in hours (clamped to 1..23).
    /// </summary>
    public int GetIntervalHours()
    {
        var v = (int)_storage.GetLong(IntervalHoursKey, DefaultIntervalHours);
        return Math.Clamp(v, 1, 23);
    }

    /// <summary>
    /// Set the interval in hours (clamped to 1..23).
    /// </summary>
    public void SetIntervalHours(int hours)
    {
        _storage.SetLong(IntervalHoursKey, Math.Clamp(hours, 1, 23));
    }

    public DateTime? GetLastRunTime()
    {
        var ticks = _storage.GetLong(LastRunKey, 0L);
        return ticks > 0 ? new DateTime(ticks) : null;
    }

    public void SetLastRunTime(DateTime time)
    {
        _storage.SetLong(LastRunKey, time.Ticks);
    }

    /// <summary>
    /// Default off (matches fork). Users opt in via the Profile toggle.
    /// </summary>
    public bool IsScheduled()
    {
        return _storage.GetBool(IsScheduledKey, false);
    }

    /// <summary>
    /// Whether automatic streak runs are expected. On iOS this means a Shortcuts automation
    /// (onboarding complete); on Android it follows the in-app schedule toggle.
    /// </summary>
    public bool IsAutomationActive()
    {
#if IOS
        if (IsScheduled())
            return true;

        return _storage.GetBool(AppConstants.IosOnboardingCompleteKey, false);
#else
        return IsScheduled();
#endif
    }

    public void SetScheduled(bool scheduled)
    {
        _storage.SetBool(IsScheduledKey, scheduled);
    }

    /// <summary>
    /// Default ON (kept from original): a missing friend should not abort the whole run.
    /// </summary>
    public bool GetSkipUnreachableUsers()
    {
        return _storage.GetBool(SkipUnreachableUsersKey, true);
    }

    public void SetSkipUnreachableUsers(bool skip)
    {
        _storage.SetBool(SkipUnreachableUsersKey, skip);
    }

    public string GetChatPriority()
    {
        var value = _storage.GetString(ChatPriorityKey, ChatPriorityMixed);
        return value is ChatPriorityFriendsFirst or ChatPriorityGroupsFirst
            ? value
            : ChatPriorityMixed;
    }

    public void SetChatPriority(string value)
    {
        var normalized = value is ChatPriorityFriendsFirst or ChatPriorityGroupsFirst
            ? value
            : ChatPriorityMixed;
        _storage.SetString(ChatPriorityKey, normalized);
    }

    public string GetAppLanguage() =>
        AppLanguagePolicy.Normalize(_storage.GetString(AppLanguageKey, AppLanguagePolicy.SystemDefault));

    public void SetAppLanguage(string? language) =>
        _storage.SetString(AppLanguageKey, AppLanguagePolicy.Normalize(language));

    public UpdateChannel GetUpdateChannel() =>
        UpdateChannelPolicy.ParseChannel(
            _storage.GetString(UpdateChannelKey, string.Empty),
            GetInstalledVersionString());

    public void SetUpdateChannel(UpdateChannel channel) =>
        _storage.SetString(UpdateChannelKey, UpdateChannelPolicy.ToStorageValue(channel));

    private static string? GetInstalledVersionString()
    {
        try
        {
            return AppInfo.Current.VersionString;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Alarm actually armed by the scheduler (daily slot or hourly retry), if any.
    /// </summary>
    public DateTime? GetStoredNextScheduledRun()
    {
        var ticks = _storage.GetLong(NextScheduledRunKey, 0L);
        return ticks > 0 ? new DateTime(ticks) : null;
    }

    public void SetStoredNextScheduledRun(DateTime time) =>
        _storage.SetLong(NextScheduledRunKey, time.Ticks);

    public void ClearStoredNextScheduledRun() =>
        _storage.SetLong(NextScheduledRunKey, 0L);

    /// <summary>
    /// Next fire time for UI: prefers the stored alarm when present and not stale,
    /// otherwise recomputes from fixed/interval settings.
    /// </summary>
    public DateTime GetNextRunTime()
    {
        var stored = GetStoredNextScheduledRun();
        if (stored.HasValue && stored.Value > DateTime.Now.AddMinutes(-1))
            return stored.Value;

        return ScheduleTimeCalculator.ComputeNextRun(
            DateTime.Now,
            GetUseFixedTime(),
            GetFixedTimeHour(),
            GetFixedTimeMinute(),
            GetIntervalHours(),
            GetLastRunTime());
    }

    /// <summary>
    /// When true, scheduling uses a fixed daily clock time (Hour:Minute) instead of
    /// the rolling interval based on last run.
    /// </summary>
    public bool GetUseFixedTime() => _storage.GetBool(UseFixedTimeKey, false);

    public void SetUseFixedTime(bool value) => _storage.SetBool(UseFixedTimeKey, value);

    /// <summary>
    /// Hour of day (0-23) for fixed daily schedule.
    /// </summary>
    public int GetFixedTimeHour()
    {
        var stored = _storage.GetLong(FixedTimeHourKey, -1);
        return stored >= 0 ? (int)stored : DateTime.Now.Hour;
    }

    public void SetFixedTimeHour(int hour) => _storage.SetLong(FixedTimeHourKey, Math.Clamp(hour, 0, 23));

    /// <summary>
    /// Minute (0-59) for fixed daily schedule.
    /// </summary>
    public int GetFixedTimeMinute()
    {
        var stored = _storage.GetLong(FixedTimeMinuteKey, -1);
        return stored >= 0 ? (int)stored : DateTime.Now.Minute;
    }

    public void SetFixedTimeMinute(int minute) => _storage.SetLong(FixedTimeMinuteKey, Math.Clamp(minute, 0, 59));

    #endregion

    #region Resilience: retry counter, failure flag, battery toggle

    /// <summary>
    /// Current count of hourly retries used today. Auto-resets when the stored date
    /// stamp is not today's date (so the counter naturally rolls over at midnight).
    /// </summary>
    public int GetTodayRetryCount()
    {
        var storedDateTicks = _storage.GetLong(RetryCountDateKey, 0L);
        var today = DateTime.Now.Date.Ticks;
        if (storedDateTicks != today)
            return 0;
        return (int)_storage.GetLong(RetryCountTodayKey, 0);
    }

    /// <summary>
    /// Increments today's retry counter (rolling the date stamp if it's a new day)
    /// and returns the new value.
    /// </summary>
    public int IncrementTodayRetryCount()
    {
        var today = DateTime.Now.Date.Ticks;
        var storedDateTicks = _storage.GetLong(RetryCountDateKey, 0L);
        var current = storedDateTicks == today ? (int)_storage.GetLong(RetryCountTodayKey, 0) : 0;
        var next = current + 1;
        _storage.SetLong(RetryCountDateKey, today);
        _storage.SetLong(RetryCountTodayKey, next);
        return next;
    }

    /// <summary>Reset today's retry counter (typically on a fully successful run).</summary>
    public void ResetTodayRetryCount()
    {
        _storage.SetLong(RetryCountDateKey, DateTime.Now.Date.Ticks);
        _storage.SetLong(RetryCountTodayKey, 0);
    }

    /// <summary>
    /// Flag indicating that the last attempted run failed and a recovery (e.g. on
    /// network restore) may be worth attempting.
    /// </summary>
    public bool GetLastRunFailed() => _storage.GetBool(LastRunFailedKey, false);

    /// <summary>Set / clear the last-run-failed flag, optionally tagging the reason.</summary>
    public void SetLastRunFailed(bool failed, string? reason)
    {
        _storage.SetBool(LastRunFailedKey, failed);
        if (failed && !string.IsNullOrEmpty(reason))
            _storage.SetString(LastRunFailureReasonKey, reason);
        else
            _storage.Remove(LastRunFailureReasonKey);
    }

    /// <summary>Reason tag set the last time the run failed, or null when cleared.</summary>
    public string? GetLastRunFailureReason()
    {
        var v = _storage.GetString(LastRunFailureReasonKey, string.Empty);
        return string.IsNullOrEmpty(v) ? null : v;
    }

    /// <summary>
    /// True if the battery-low anticipation already fired today (we only fire it once
    /// per calendar day to avoid loops if the device keeps oscillating around 15%).
    /// </summary>
    public bool WasBatteryAnticipationUsedToday()
    {
        var storedTicks = _storage.GetLong(BatteryAnticipationDateKey, 0L);
        return storedTicks == DateTime.Now.Date.Ticks;
    }

    /// <summary>Mark today as already used for battery-low anticipation.</summary>
    public void MarkBatteryAnticipationUsedToday()
    {
        _storage.SetLong(BatteryAnticipationDateKey, DateTime.Now.Date.Ticks);
    }

    /// <summary>
    /// User toggle: when ON, the app will start the streak run early if Android fires
    /// the system battery-low broadcast and today's streak hasn't been sent yet.
    /// Default ON.
    /// </summary>
    public bool GetSendOnBatteryLow() => _storage.GetBool(SendOnBatteryLowKey, true);

    public void SetSendOnBatteryLow(bool value) => _storage.SetBool(SendOnBatteryLowKey, value);

    #endregion

    #region Run History

    public List<StreakRunResult> GetRunHistory()
    {
#if IOS
        var fromFile = Platforms.iOS.Services.IosRunHistoryFileStorage.ReadHistory();
        if (fromFile.Count > 0)
            return fromFile;
#endif

        var json = _storage.GetString(RunHistoryKey, string.Empty);
        if (string.IsNullOrWhiteSpace(json))
            return new List<StreakRunResult>();

        try
        {
            return JsonSerializer.Deserialize(json, AppJsonContext.Default.ListStreakRunResult)
                ?? new List<StreakRunResult>();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"GetRunHistory deserialize failed: {ex.Message}");
#if IOS
            Platforms.iOS.Services.IosRunTrace.Append($"GetRunHistory deserialize failed: {ex.Message}");
#endif
            return new List<StreakRunResult>();
        }
    }

    public void AddRunResult(StreakRunResult result)
    {
        var history = GetRunHistory();
        history.Insert(0, result);

        if (history.Count > 50)
            history = history.Take(50).ToList();

        var json = JsonSerializer.Serialize(history, AppJsonContext.Default.ListStreakRunResult);
        _storage.SetString(RunHistoryKey, json);
#if IOS
        Platforms.iOS.Services.IosRunHistoryFileStorage.WriteHistory(history);
#endif
    }

    #endregion

    #region Clear Data

    public void ClearRunHistory()
    {
        _storage.Remove(RunHistoryKey);
#if IOS
        Platforms.iOS.Services.IosRunHistoryFileStorage.Clear();
#endif
    }

    public void ClearAll()
    {
        _storage.Clear();
    }

    #endregion
}
