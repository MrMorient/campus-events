using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Cems.Models;

public record CategoryChoice(int Id, string Name);
public record EventCard(int Id, string Title, string Category, string Image, string Location,
    DateTime StartsAt, int Capacity, int Registered, EventStatus Status, string Organizer)
{
    public int Remaining => Capacity - Registered;

    public static Expression<Func<CampusEvent, EventCard>> Projection => item => new EventCard(
        item.Id, item.Title, item.Category.Name, item.Category.Image, item.Location, item.StartsAt,
        item.Capacity, item.Registrations.Count, item.Status, item.Organizer.DisplayName);
}

public record PageSlice(int Number, int Size, int Total)
{
    public int Pages => Math.Max(1, (int)Math.Ceiling((double)Total / Size));
    public int Offset => (Number - 1) * Size;
    public int First => Total == 0 ? 0 : Offset + 1;
    public int Last => (int)Math.Min((long)Offset + Size, Total);

    public static IReadOnlyList<int> AllowedSizes { get; } = Array.AsReadOnly(new[] { 10, 25, 50 });

    public static int? ParseSize(string? requested, bool explicitlySupplied) =>
        requested is null && !explicitlySupplied ? AllowedSizes[0] :
        int.TryParse(requested, out var size) && AllowedSizes.Contains(size) ? size : null;

    public static PageSlice Create(string? requested, int size, int total)
    {
        var first = new PageSlice(1, size, total);
        return int.TryParse(requested, out var number)
            ? first with { Number = Math.Clamp(number, 1, first.Pages) }
            : first;
    }
}

public record Catalog(IReadOnlyList<EventCard> Events, IReadOnlyList<CategoryChoice> Categories,
    string? Search, int? CategoryId, PageSlice Page);
public record EventDetails(EventCard Event, string Description, DateTime EndsAt, bool Registered, bool Upcoming);
public record AdminEvents(IReadOnlyList<EventCard> Events, PageSlice Page, DateTime Now);
public record ManagedEvents(IReadOnlyList<EventCard> Events, DateTime Now);
public record ParticipantRow(string Name, string Email, DateTime RegisteredAt);
public record Roster(string Title, int EventId, int Capacity, IReadOnlyList<ParticipantRow> Participants);
public record UserRow(string Id, string Name, string Email, bool Organizer);

public class EventInput : IValidatableObject
{
    [Required, StringLength(120)]
    public string Title { get; set; } = "";
    [Required, StringLength(4000)]
    public string Description { get; set; } = "";
    [Required, StringLength(160)]
    public string Location { get; set; } = "";
    [Display(Name = "Category"), Range(1, int.MaxValue, ErrorMessage = "Choose a category.")]
    public int CategoryId { get; set; }
    [Display(Name = "Starts (UTC)"), Required]
    public DateTime? StartsAt { get; set; }
    [Display(Name = "Ends (UTC)"), Required]
    public DateTime? EndsAt { get; set; }
    [Range(1, int.MaxValue)]
    public int Capacity { get; set; } = 30;

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (StartsAt >= EndsAt)
            yield return new ValidationResult("End time must be after start time.", [nameof(EndsAt)]);
    }

    public void Apply(CampusEvent item)
    {
        item.Title = Title.Trim();
        item.Description = Description.Trim();
        item.Location = Location.Trim();
        item.CategoryId = CategoryId;
        item.StartsAt = StartsAt!.Value;
        item.EndsAt = EndsAt!.Value;
        item.Capacity = Capacity;
    }
}

public record EventEditor(int? Id, EventInput Form, IReadOnlyList<SelectListItem> Categories);

public class LoginInput
{
    [Required, EmailAddress, StringLength(254)]
    public string Email { get; set; } = "";
    [Required, DataType(DataType.Password), StringLength(128)]
    public string Password { get; set; } = "";
    public string? ReturnUrl { get; set; }
}

public class SignUpInput : LoginInput
{
    [Display(Name = "Full name"), Required, StringLength(80)]
    public string DisplayName { get; set; } = "";
    [Display(Name = "Confirm password"), Required, DataType(DataType.Password), Compare(nameof(Password))]
    public string ConfirmPassword { get; set; } = "";
}

public class CategoryInput
{
    [Required, StringLength(60)]
    public string Name { get; set; } = "";
}

public record CategoryEditor(CategoryInput Form, Category? Category, IReadOnlyList<Category> Categories);

public record ConfirmAction(string Controller, string Action, int Id, string Label, string Prompt,
    int? Page = null, int? PageSize = null);
