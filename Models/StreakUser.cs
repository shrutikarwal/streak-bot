namespace Bot.Models;

public class StreakUser
{
    public int Id { get; set; }
    public ulong GuildId { get; set; }

    public ulong DiscordUserId { get; set; }

    public int StreakCount { get; set; } = 1;

    public DateTime LastMessageDate { get; set; }

    public DateTime? LastReminderDate { get; set; }
}