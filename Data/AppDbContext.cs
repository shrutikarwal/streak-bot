using Bot.Models;
using Microsoft.EntityFrameworkCore;

namespace Bot.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<StreakUser> StreakUsers => Set<StreakUser>();
}