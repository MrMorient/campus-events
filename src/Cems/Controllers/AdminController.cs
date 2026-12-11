using Cems.Data;
using Cems.Models;
using Cems.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cems.Controllers;

[Authorize(Roles = Roles.Administrator)]
public class AdminController(CampusDb db, UserManager<CampusUser> users, EventWorkflows workflow, TimeProvider clock)
    : BaseController
{
    public IActionResult Index() => RedirectToAction(nameof(Events));

    [HttpGet]
    public async Task<IActionResult> Events(string? page, string? pageSize)
    {
        var size = Size(pageSize);
        if (size is null)
            return InvalidSize();
        var slice = PageSlice.Create(page, size.Value, await db.Events.CountAsync());
        var items = await db.Events.AsNoTracking().OrderBy(item => item.StartsAt).ThenBy(item => item.Id)
            .Skip(slice.Offset).Take(slice.Size).Select(EventCard.Projection).ToListAsync();
        return View(new AdminEvents(items, slice, clock.GetUtcNow().UtcDateTime));
    }

    [HttpPost]
    public async Task<IActionResult> Cancel(int id, string? page, string? pageSize)
    {
        var size = Size(pageSize);
        if (size is null)
            return InvalidSize();
        var slice = PageSlice.Create(page, size.Value, await db.Events.CountAsync());
        var outcome = await workflow.AdminCancel(id);
        if (outcome == Outcome.Missing)
            return NotFound();
        Flash(outcome);
        return RedirectToAction(nameof(Events), new { page = slice.Number, pageSize = slice.Size });
    }

    [HttpGet]
    public async Task<IActionResult> People()
    {
        var rows = await db.Users.OrderBy(user => user.DisplayName).ThenBy(user => user.Id)
            .Select(user => new UserRow(user.Id, user.DisplayName, user.Email!,
                db.UserRoles.Any(link => link.UserId == user.Id &&
                    db.Roles.Any(role => role.Id == link.RoleId && role.Name == Roles.Organizer)))).ToListAsync();
        return View(rows);
    }

    [HttpPost]
    public async Task<IActionResult> OrganizerAccess(string id, bool? grant)
    {
        if (grant is null)
            return BadRequest();

        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = await users.FindByIdAsync(id);
        if (user is null)
            return NotFound();
        if (await users.IsInRoleAsync(user, Roles.Organizer) == grant.Value)
        {
            Flash(new Outcome("Organizer access is already up to date.", true));
            return RedirectToAction(nameof(People));
        }
        var result = grant.Value
            ? await users.AddToRoleAsync(user, Roles.Organizer)
            : await users.RemoveFromRoleAsync(user, Roles.Organizer);
        if (result.Succeeded)
            result = await users.UpdateSecurityStampAsync(user);
        if (result.Succeeded)
            await transaction.CommitAsync();

        Flash(result.Succeeded
            ? new Outcome(grant.Value ? "Organizer access granted." : "Organizer access removed.", true)
            : new Outcome("Organizer access could not be updated. Try again."));
        return RedirectToAction(nameof(People));
    }

    [HttpGet]
    public async Task<IActionResult> Categories(int? id)
    {
        var category = id is null ? null : await db.Categories.FindAsync(id.Value);
        if (id.HasValue && category is null)
            return NotFound();
        return await CategoryPage(new CategoryInput { Name = category?.Name ?? "" }, category);
    }

    [HttpPost]
    public async Task<IActionResult> Categories(int? id, [Bind(Prefix = "Form")] CategoryInput input)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var existing = id is null ? null : await db.Categories.FindAsync(id.Value);
        if (id.HasValue && existing is null)
            return NotFound();
        if (ModelState.IsValid)
        {
            var name = input.Name.Trim();
            var normalized = name.ToUpperInvariant();
            if (await db.Categories.AnyAsync(category => category.NormalizedName == normalized && category.Id != id))
                ModelState.AddModelError("Form.Name", "A category with this name already exists.");
            else
            {
                var category = existing ?? new Category();
                category.Name = name;
                category.NormalizedName = normalized;
                if (existing is null)
                    db.Categories.Add(category);
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                Flash(new Outcome(existing is null ? "Category created." : "Category updated.", true));
                return RedirectToAction(nameof(Categories));
            }
        }
        return await CategoryPage(input, existing);
    }

    [HttpPost]
    public async Task<IActionResult> DeleteCategory(int id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var category = await db.Categories.FindAsync(id);
        if (category is null)
            return NotFound();
        if (await db.Events.AnyAsync(item => item.CategoryId == id))
            Flash(new Outcome("This category is in use and cannot be deleted."));
        else
        {
            db.Categories.Remove(category);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            Flash(new Outcome("Category deleted.", true));
        }
        return RedirectToAction(nameof(Categories));
    }

    private async Task<IActionResult> CategoryPage(CategoryInput input, Category? category) =>
        View(nameof(Categories), new CategoryEditor(input, category,
            await db.Categories.AsNoTracking().OrderBy(item => item.Name).ToListAsync()));

    private int? Size(string? requested) =>
        PageSlice.ParseSize(requested, Request.Query.ContainsKey("pageSize") ||
            (Request.HasFormContentType && Request.Form.ContainsKey("pageSize")));

    private IActionResult InvalidSize() => BadRequest("Choose a page size of 10, 25, or 50.");
}
