using Cems.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Cems.Data;

public class CampusDb(DbContextOptions<CampusDb> options) : IdentityDbContext<CampusUser>(options)
{
    public DbSet<CampusEvent> Events => Set<CampusEvent>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Registration> Registrations => Set<Registration>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<CampusUser>().Property(user => user.DisplayName).HasMaxLength(80);
        model.Entity<Category>().Property(category => category.Name).HasMaxLength(60);
        model.Entity<Category>().HasIndex(category => category.NormalizedName).IsUnique();
        model.Entity<Category>().HasData(
            SeedCategory(1, "Workshops", "workshop"),
            SeedCategory(2, "Arts & Culture", "music"),
            SeedCategory(3, "Community", "community"),
            SeedCategory(4, "Academic", "academics"),
            SeedCategory(5, "Sports", "sports"));

        var events = model.Entity<CampusEvent>();
        events.ToTable(table =>
        {
            table.HasCheckConstraint("CK_Events_Capacity", "Capacity > 0");
            table.HasCheckConstraint("CK_Events_Timing", "StartsAt < EndsAt");
        });
        events.HasIndex(item => new { item.Status, item.StartsAt, item.Id });
        events.HasIndex(item => new { item.StartsAt, item.Id });
        events.HasOne(item => item.Category).WithMany().OnDelete(DeleteBehavior.Restrict);
        events.HasOne(item => item.Organizer).WithMany().OnDelete(DeleteBehavior.Restrict);
        events.Property(item => item.Title).HasMaxLength(120);
        events.Property(item => item.Description).HasMaxLength(4000);
        events.Property(item => item.Location).HasMaxLength(160);

        var registrations = model.Entity<Registration>();
        registrations.HasKey(item => new { item.EventId, item.UserId });
        registrations.HasOne(item => item.Event).WithMany(item => item.Registrations).OnDelete(DeleteBehavior.Restrict);
        registrations.HasOne(item => item.User).WithMany().OnDelete(DeleteBehavior.Restrict);
    }

    private static Category SeedCategory(int id, string name, string image) =>
        new() { Id = id, Name = name, NormalizedName = name.ToUpperInvariant(), Image = image };
}
