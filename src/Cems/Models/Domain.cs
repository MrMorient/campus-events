using Microsoft.AspNetCore.Identity;

namespace Cems.Models;

public static class Roles
{
    public const string Participant = nameof(Participant);
    public const string Organizer = nameof(Organizer);
    public const string Administrator = nameof(Administrator);
}

public class CampusUser : IdentityUser
{
    public string DisplayName { get; set; } = "";
}

public enum EventStatus { Draft, Published, Cancelled }

public class Category
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    public string Image { get; set; } = "campus";
}

public class CampusEvent
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Location { get; set; } = "";
    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public string OrganizerId { get; set; } = "";
    public CampusUser Organizer { get; set; } = null!;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public int Capacity { get; set; }
    public EventStatus Status { get; set; }
    public List<Registration> Registrations { get; set; } = [];
}

public class Registration
{
    public int EventId { get; set; }
    public CampusEvent Event { get; set; } = null!;
    public string UserId { get; set; } = "";
    public CampusUser User { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
}
