using Cems.Data;
using Cems.Models;
using Cems.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cems.Controllers;

[Authorize(Roles = Roles.Participant)]
public class RegistrationsController(CampusDb db, EventWorkflows workflow, TimeProvider clock) : BaseController
{
    public async Task<IActionResult> Index()
    {
        var items = await db.Events.AsNoTracking()
            .Where(item => item.Registrations.Any(registration => registration.UserId == UserId))
            .OrderBy(item => item.StartsAt).ThenBy(item => item.Id).Select(EventCard.Projection).ToListAsync();
        return View(new ManagedEvents(items, clock.GetUtcNow().UtcDateTime));
    }

    [HttpPost]
    public async Task<IActionResult> Register(int id)
    {
        var outcome = await workflow.Register(id, UserId);
        if (outcome == Outcome.Missing)
            return NotFound();
        Flash(outcome);
        return RedirectToAction("Details", "Events", new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Withdraw(int id)
    {
        var outcome = await workflow.Withdraw(id, UserId);
        if (outcome == Outcome.Missing)
            return NotFound();
        Flash(outcome);
        return RedirectToAction(nameof(Index));
    }
}
