namespace TiktokStreakSaver.Models;

/// <summary>
/// Represents a friend configuration for sending streak messages
/// </summary>
[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public class FriendConfig
{
    /// <summary>
    /// Unique identifier for this friend entry
    /// </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// TikTok username of the friend (without @)
    /// </summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Display name for easier identification
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Whether this friend is enabled for streak messages
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Last time a streak message was successfully sent to this friend
    /// </summary>
    public DateTime? LastMessageSent { get; set; }

    /// <summary>
    /// Consecutive days this app has sent a message. Not TikTok's official streak count.
    /// </summary>
    public int StreakDays { get; set; }

    /// <summary>TikTok's flame as read from the chat at the last send. Null if unknown.</summary>
    public TiktokStreakSaver.Services.StreakFlame? Flame { get; set; }

    /// <summary>
    /// Whether the friend had written since our previous message, as seen at the last send. Null if unknown.
    /// </summary>
    public bool? FriendRepliedSinceLast { get; set; }

    /// <summary>
    /// Number of successful messages sent
    /// </summary>
    public int SuccessCount { get; set; }

    /// <summary>
    /// Number of failed attempts
    /// </summary>
    public int FailureCount { get; set; }

    /// <summary>
    /// Number of consecutive terminal send failures since the last confirmed success.
    /// </summary>
    public int ConsecutiveFailures { get; set; }

    /// <summary>
    /// If true, this entry represents a TikTok group chat matched by display name
    /// instead of by username (groups have no profile link / @handle).
    /// </summary>
    public bool IsGroup { get; set; } = false;
}

/// <summary>
/// Represents the result of a streak run
/// </summary>
[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public class StreakRunResult
{
    public DateTime RunTime { get; set; } = DateTime.Now;
    public TimeSpan? Duration { get; set; }
    public bool Success { get; set; }
    public bool IsTargetedRetry { get; set; }
    public string? ErrorMessage { get; set; }
    public string? FriendsErrorMessage => string.Join(',', FriendResults?.Where(x => x.Failed)?.Select(x => x.ErrorMessage) ?? []);
    public List<FriendMessageResult> FriendResults { get; set; } = new();
    public bool Failed => !Success && (!string.IsNullOrEmpty(FriendsErrorMessage) || !string.IsNullOrEmpty(ErrorMessage));
}

/// <summary>
/// Result of sending a message to a specific friend
/// </summary>
[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public class FriendMessageResult
{
    /// <summary>The text that was sent, so randomized messages can be reviewed.</summary>
    public string? Message { get; set; }
    public string FriendId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public bool Success { get; set; }
    public bool Failed => !Success && !string.IsNullOrEmpty(ErrorMessage);
    public string? ErrorMessage { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;
}
