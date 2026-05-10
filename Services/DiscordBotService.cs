using Bot.Data;
using Bot.Models;
using Discord;
using Discord.WebSocket;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bot.Services;

public class DiscordBotService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly DiscordSocketClient _client;

    private bool _reminderSentToday = false;

    public DiscordBotService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;

        _client = new DiscordSocketClient(new DiscordSocketConfig
        {
            GatewayIntents =
                GatewayIntents.Guilds |
                GatewayIntents.GuildMessages |
                GatewayIntents.MessageContent |
                GatewayIntents.DirectMessages
        });
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _client.Log += LogAsync;
        _client.MessageReceived += MessageReceivedAsync;

        await _client.LoginAsync(
            TokenType.Bot,
            _configuration["Discord:Token"]);

        await _client.StartAsync();

        Console.WriteLine("Bot is online!");


        _ = Task.Run(StartupReminderCheck);
        _ = Task.Run(ReminderLoop);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private Task LogAsync(LogMessage log)
    {
        Console.WriteLine(log.ToString());
        return Task.CompletedTask;
    }

    private async Task StartupReminderCheck()
{
    await Task.Delay(5000); // wait for bot to fully connect

    await using var scope = _scopeFactory.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    var today = DateTime.UtcNow.Date;

    var users = await db.StreakUsers.ToListAsync();

    // check if reminders were already sent today
    var alreadySent = users.Any(x => x.LastReminderDate == today);

    if (alreadySent)
        return;

    Console.WriteLine("🔁 Catch-up reminder sending...");

    await SendReminders();

    // mark as sent
    foreach (var u in users)
        u.LastReminderDate = today;

    await db.SaveChangesAsync();
    }

    private async Task MessageReceivedAsync(SocketMessage message)
    {
        Console.WriteLine($"MESSAGE RECEIVED: {message.Content}");

        if (message.Author.IsBot)
            return;

        if (message.Channel is not SocketGuildChannel guildChannel)
            return; // ignore DMs for streak system

        var guildId = guildChannel.Guild.Id;
        var today = DateTime.UtcNow.Date;

        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // =========================
        // STREAK CHECK COMMAND
        // =========================
        if (message.Content.StartsWith("!streak"))
        {
            var mentionedUser = message.MentionedUsers.FirstOrDefault();

            if (mentionedUser == null)
            {
                await message.Channel.SendMessageAsync(
                    "Please mention a user.\nExample: !streak @user");
                return;
            }

            var streakUser = await db.StreakUsers
                .FirstOrDefaultAsync(x =>
                    x.DiscordUserId == mentionedUser.Id &&
                    x.GuildId == guildId);

            if (streakUser == null)
            {
                await message.Channel.SendMessageAsync(
                    $"{mentionedUser.Username} has no streak yet in this server.");
                return;
            }

            await message.Channel.SendMessageAsync(
                $"🔥 {mentionedUser.Username}'s streak is {streakUser.StreakCount} days!");

            return;
        }

        // =========================
        // AUTO STREAK UPDATE
        // =========================
        var userId = message.Author.Id;

        var user = await db.StreakUsers
            .FirstOrDefaultAsync(x =>
                x.DiscordUserId == userId &&
                x.GuildId == guildId);

        if (user == null)
        {
            user = new StreakUser
            {
                DiscordUserId = userId,
                GuildId = guildId,
                StreakCount = 1,
                LastMessageDate = today
            };

            db.StreakUsers.Add(user);
        }
        else
        {
            if (user.LastMessageDate.Date != today)
            {
                if (user.LastMessageDate.Date == today.AddDays(-1))
                    user.StreakCount++;
                else
                    user.StreakCount = 1;

                user.LastMessageDate = today;
            }
        }

        await db.SaveChangesAsync();
    }

    private async Task ReminderLoop()
{
    while (true)
    {
        var now = DateTime.Now;

        if (now.Hour == 21 && now.Minute == 0)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var today = DateTime.UtcNow.Date;

            var alreadySent = await db.StreakUsers
                .AnyAsync(x => x.LastReminderDate == today);

            if (!alreadySent)
            {
                await SendReminders();

                var users = await db.StreakUsers.ToListAsync();
                foreach (var u in users)
                    u.LastReminderDate = today;

                await db.SaveChangesAsync();
            }
        }

        await Task.Delay(TimeSpan.FromSeconds(30));
    }
}

    private async Task SendReminders()
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var today = DateTime.UtcNow.Date;

        var users = await db.StreakUsers.ToListAsync();

        foreach (var streakUser in users)
        {
            if (streakUser.LastMessageDate.Date != today)
            {
                try
                {
                    var user = await _client.GetUserAsync(streakUser.DiscordUserId);

                    if (user != null)
                    {
                        await user.SendMessageAsync(
                            $"⚠️ You haven't messaged today!\nCurrent streak: {streakUser.StreakCount}");
                    }
                }
                catch
                {
                    Console.WriteLine($"Could not DM {streakUser.DiscordUserId}");
                }
            }
        }
    }
}