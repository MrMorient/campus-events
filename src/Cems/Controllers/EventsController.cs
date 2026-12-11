using Cems.Data;
using Cems.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cems.Controllers;

public class EventsController(CampusDb db, TimeProvider clock) : BaseController
{
    public async Task<IActionResult> Index(string? search, int? categoryId, string? page, string? pageSize)
    {
        var size = PageSlice.ParseSize(pageSize, Request.Query.ContainsKey(nameof(pageSize)));
        if (size is null)
            return BadRequest("Choose a page size of 10, 25, or 50.");
        var now = clock.GetUtcNow().UtcDateTime;
        var query = db.Events.AsNoTracking().Where(item => item.Status == EventStatus.Published && item.StartsAt > now);
        search = search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            var term = search.Length > 160 ? search[..160] : search;
            search = term;
            var normalized = term.ToLowerInvariant();
            query = query.Where(item => item.Title.ToLower().Contains(normalized) ||
                item.Location.ToLower().Contains(normalized));
        }
        if (categoryId.HasValue)
            query = query.Where(item => item.CategoryId == categoryId.Value);

        var slice = PageSlice.Create(page, size.Value, await query.CountAsync());
        var items = await query.OrderBy(item => item.StartsAt).ThenBy(item => item.Id)
            .Skip(slice.Offset).Take(slice.Size).Select(EventCard.Projection).ToListAsync();
        var categories = await db.Categories.OrderBy(item => item.Name)
            .Select(item => new CategoryChoice(item.Id, item.Name)).ToListAsync();
        return View(new Catalog(items, categories, search, categoryId, slice));
    }

    public async Task<IActionResult> Details(int id)
    {
        var canSeeDraft = User.IsInRole(Roles.Organizer);
        var userId = UserId;
        var query = db.Events.AsNoTracking().Where(item => item.Id == id &&
            (item.Status != EventStatus.Draft || (canSeeDraft && item.OrganizerId == userId)));
        var now = clock.GetUtcNow().UtcDateTime;
        var model = await query.Select(item => new EventDetails(
            new EventCard(item.Id, item.Title, item.Category.Name, item.Category.Image,
                item.Location, item.StartsAt, item.Capacity, item.Registrations.Count, item.Status,
                item.Organizer.DisplayName),
            item.Description, item.EndsAt, item.Registrations.Any(registration => registration.UserId == userId),
            item.StartsAt > now)).SingleOrDefaultAsync();
        return model is null ? NotFound() : View(model);
    }
}
