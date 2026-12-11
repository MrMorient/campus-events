using Cems.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Cems.Data;

public static class Bootstrap
{
    public static async Task Initialize(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<CampusDb>();
        var config = provider.GetRequiredService<IConfiguration>();
        var environment = provider.GetRequiredService<IHostEnvironment>();
        var now = provider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var roles = provider.GetRequiredService<RoleManager<IdentityRole>>();
        var users = provider.GetRequiredService<UserManager<CampusUser>>();
        await db.Database.MigrateAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();

        foreach (var role in new[] { Roles.Participant, Roles.Organizer, Roles.Administrator })
            if (!await roles.RoleExistsAsync(role))
                Check(await roles.CreateAsync(new IdentityRole(role)));

        var adminEmail = config["Campus:AdminEmail"];
        var adminPassword = config["Campus:AdminPassword"];
        if (!string.IsNullOrWhiteSpace(adminEmail) && !string.IsNullOrWhiteSpace(adminPassword))
        {
            // Refuse to elevate a preexisting account through a bootstrap setting.
            var existing = await users.FindByEmailAsync(adminEmail);
            if (existing is null)
                await Create(users, adminEmail, "Campus Administrator", adminPassword, Roles.Administrator);
            else if (!await users.IsInRoleAsync(existing, Roles.Administrator))
                throw new InvalidOperationException("Choose an unused email for administrative bootstrap.");
        }

        await transaction.CommitAsync();

        if (!config.GetValue<bool>("Campus:Demo") || !environment.IsDevelopment() || await db.Events.AnyAsync())
            return;

        const string password = "CampusDemo!42";
        var organizer = await DemoUser("organizer@campus.example", "Maya Chen", Roles.Organizer);
        var alternate = await DemoUser("organizer2@campus.example", "Jordan Ellis", Roles.Organizer);
        await DemoUser("admin@campus.example", "Avery Reyes", Roles.Administrator);
        await DemoUser("participant@campus.example", "Sam Patel", Roles.Participant);
        var categories = await db.Categories.ToDictionaryAsync(category => category.Name);
        var firstDay = now.Date.AddDays(2);
        Add("Design Thinking Lab", "Workshops", "Innovation Hub, Room 204", 0, 14, 24,
            "Take a messy idea from a first sketch to a testable prototype. Work in small groups to map a student problem, try a few solutions, and get feedback from the design club. Materials are provided.");
        Add("Live on the Lawn", "Arts & Culture", "Main Quad", 2, 18, 120,
            "Bring a blanket and catch an evening of live sets from student artists. The lineup spans indie, jazz, and electronic music.", alternate);
        Add("Coffee & Connections", "Community", "Student Commons", 4, 11, 38,
            "Meet new people over coffee and conversation. Drop in, grab a drink, and join a table for a few low-pressure activities.");
        Add("Research Lightning Talks", "Academic", "Library Auditorium", 5, 15, 60,
            "Hear students from across campus explain their current research in five minutes each. Stay for an open Q&A.");
        Add("Evening Strength Circuit", "Sports", "Recreation Centre", 6, 17, 18,
            "Try a coach-led circuit with scalable stations for all levels.", alternate);
        Add("Build Your First Portfolio", "Workshops", "Digital Media Lab", 8, 13, 26,
            "Bring a laptop and turn your class projects into a portfolio you can share.");
        Add("Student Film Night", "Arts & Culture", "Cinema Hall", 9, 19, 72,
            "Watch short films made by campus filmmakers and stay for a discussion.", alternate);
        Add("Campus Book Swap", "Community", "Library Atrium", 10, 12, 32,
            "Bring a book you’ve finished and take one home from the community table.");
        Add("Meet the Lab Teams", "Academic", "Science Commons", 11, 16, 40,
            "Visit lab stations and learn how to get involved with ongoing projects.");
        Add("Open Court Social", "Sports", "Fieldhouse", 12, 15, 32,
            "Join casual pickup games. All skill levels are welcome.");
        Add("Intro to Printmaking", "Workshops", "Art Studio B", 13, 13, 14,
            "Carve a simple block and make a small edition of prints.", alternate);
        Add("Mini Zine Fair", "Arts & Culture", "Library Gallery", 14, 12, 45,
            "Browse handmade publications and meet the people who made them.");
        Add("Study Café", "Academic", "Learning Studio", 15, 14, 35,
            "Bring a project and meet peer tutors during a guided study session.");
        Add("Outdoor Sketch Circle", "Arts & Culture", "Botanical Garden", 16, 13, 18,
            "Spend an afternoon sketching simple compositions with other students.");
        Add("Volunteer Fair", "Community", "Student Commons", 17, 10, 1,
            "Learn about volunteer opportunities and sign up for a campus community shift.");
        Add("Climate Forum", "Academic", "Science Commons", 20, 14, 50,
            "Draft agenda for a campus climate conversation.", alternate, EventStatus.Draft);
        await db.SaveChangesAsync();
        return;

        async Task<CampusUser> DemoUser(string email, string name, string role) =>
            await users.FindByEmailAsync(email) ?? await Create(users, email, name, password, role);

        void Add(string title, string category, string location, int day, int hour, int capacity,
            string description, CampusUser? owner = null, EventStatus status = EventStatus.Published)
        {
            var start = firstDay.AddDays(day).AddHours(hour);
            db.Events.Add(new CampusEvent
            {
                Title = title, Category = categories[category], Location = location,
                Description = description, Organizer = owner ?? organizer,
                StartsAt = start, EndsAt = start.AddHours(2), Capacity = capacity, Status = status, CreatedAt = now
            });
        }
    }

    private static async Task<CampusUser> Create(UserManager<CampusUser> users, string email, string name,
        string password, string role)
    {
        var user = new CampusUser { UserName = email, Email = email, DisplayName = name };
        Check(await users.CreateAsync(user, password));
        Check(await users.AddToRoleAsync(user, role));
        return user;
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException("Campus role or account initialization failed: " +
                string.Join(", ", result.Errors.Select(error => error.Code)));
    }
}
