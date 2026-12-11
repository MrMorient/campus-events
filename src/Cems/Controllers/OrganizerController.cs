using Cems.Data;
using Cems.Models;
using Cems.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Cems.Controllers;

[Authorize(Roles = Roles.Organizer)]
public class OrganizerController(CampusDb db, EventWorkflows workflow, TimeProvider clock) : BaseController
{
    private IQueryable<CampusEvent> Owned => db.Events.Where(item => item.OrganizerId == UserId);

    public async Task<IActionResult> Index()
    {
        var items = await Owned.AsNoTracking().OrderBy(item => item.StartsAt).ThenBy(item => item.Id)
            .Select(EventCard.Projection).ToListAsync();
        return View(new ManagedEvents(items, clock.GetUtcNow().UtcDateTime));
    }

    [HttpGet]
    public Task<IActionResult> Create() => Editor(null, new EventInput());

    [HttpPost]
    public async Task<IActionResult> Create([Bind(Prefix = "Form")] EventInput form)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await Valid(form))
            return await Editor(null, form);

        var item = new CampusEvent { OrganizerId = UserId, CreatedAt = clock.GetUtcNow().UtcDateTime };
        form.Apply(item);
        db.Events.Add(item);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        Flash(new Outcome("Draft created.", true));
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var item = await Owned.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id);
        if (item is null)
            return NotFound();
        if (item.Status == EventStatus.Cancelled)
            return CancelledEdit();
        return await Editor(id, new EventInput
        {
            Title = item.Title, Description = item.Description, Location = item.Location,
            CategoryId = item.CategoryId, StartsAt = item.StartsAt, EndsAt = item.EndsAt, Capacity = item.Capacity
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, [Bind(Prefix = "Form")] EventInput form)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var item = await Owned.SingleOrDefaultAsync(item => item.Id == id);
        if (item is null)
            return NotFound();
        if (item.Status == EventStatus.Cancelled)
            return CancelledEdit();
        if (!await Valid(form))
            return await Editor(id, form);

        if (item.Status == EventStatus.Published &&
            await db.Registrations.CountAsync(registration => registration.EventId == id) > form.Capacity)
        {
            ModelState.AddModelError("Form.Capacity", "Capacity cannot be lower than the number of current registrations.");
            return await Editor(id, form);
        }

        form.Apply(item);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        Flash(new Outcome("Event updated.", true));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public Task<IActionResult> Publish(int id) => Transition(id, LifecycleAction.Publish);

    [HttpPost]
    public Task<IActionResult> Cancel(int id) => Transition(id, LifecycleAction.Cancel);

    [HttpPost]
    public Task<IActionResult> Delete(int id) => Transition(id, LifecycleAction.Delete);

    public async Task<IActionResult> Roster(int id)
    {
        var events = User.IsInRole(Roles.Administrator) ? db.Events : Owned;
        var model = await events.AsNoTracking().Where(item => item.Id == id)
            .Select(item => new Roster(item.Title, item.Id, item.Capacity,
                item.Registrations.OrderBy(registration => registration.CreatedAt).ThenBy(registration => registration.UserId)
                    .Select(registration => new ParticipantRow(registration.User.DisplayName,
                        registration.User.Email!, registration.CreatedAt)).ToList()))
            .SingleOrDefaultAsync();
        return model is null ? NotFound() : View(model);
    }

    private async Task<bool> Valid(EventInput form)
    {
        if (ModelState.IsValid && !await db.Categories.AnyAsync(item => item.Id == form.CategoryId))
            ModelState.AddModelError("Form.CategoryId", "Choose an existing category.");
        return ModelState.IsValid;
    }

    private async Task<IActionResult> Editor(int? id, EventInput form)
    {
        var categories = await db.Categories.OrderBy(item => item.Name)
            .Select(item => new SelectListItem(item.Name, item.Id.ToString())).ToListAsync();
        return View("Editor", new EventEditor(id, form, categories));
    }

    private IActionResult CancelledEdit()
    {
        Flash(new Outcome("A cancelled event cannot be edited."));
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> Transition(int id, LifecycleAction action)
    {
        var outcome = await workflow.ChangeOwnedStatus(id, UserId, action);
        if (outcome == Outcome.Missing)
            return NotFound();
        Flash(outcome);
        return RedirectToAction(nameof(Index));
    }
}
