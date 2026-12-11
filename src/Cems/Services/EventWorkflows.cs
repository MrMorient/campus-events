using Cems.Data;
using Cems.Models;
using Microsoft.EntityFrameworkCore;

namespace Cems.Services;

public record Outcome(string Message, bool Success = false)
{
    public static Outcome Missing { get; } = new("This event or registration could not be found.");
}

public enum LifecycleAction { Publish, Cancel, Delete }

public class EventWorkflows(CampusDb db, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // With Microsoft.Data.Sqlite, BeginTransaction starts an immediate write transaction.
    // Every event mutation and registration mutation uses this same locking boundary.
    public async Task<Outcome> Register(int eventId, string userId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var item = await db.Events.Where(item => item.Id == eventId)
            .Select(item => new { item.Status, item.StartsAt, item.Capacity, Count = item.Registrations.Count,
                Registered = item.Registrations.Any(registration => registration.UserId == userId) })
            .SingleOrDefaultAsync();
        if (item is null || item.Status == EventStatus.Draft)
            return Outcome.Missing;
        if (item.Status != EventStatus.Published || item.StartsAt <= Now)
            return new("Registration is unavailable for this event.");
        if (item.Registered)
            return new("You already have a registration for this event.");
        if (item.Count >= item.Capacity)
            return new("This event is full. No places are available.");

        db.Registrations.Add(new Registration { EventId = eventId, UserId = userId, CreatedAt = Now });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new("You’re registered. Find this event in My registrations.", true);
    }

    public async Task<Outcome> Withdraw(int eventId, string userId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var registration = await db.Registrations.Include(item => item.Event)
            .SingleOrDefaultAsync(item => item.EventId == eventId && item.UserId == userId);
        if (registration is null)
            return Outcome.Missing;
        if (registration.Event.StartsAt <= Now)
            return new("Registration can only be cancelled before the event starts.");

        db.Registrations.Remove(registration);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new("Your registration was cancelled and your place has been released.", true);
    }

    public Task<Outcome> ChangeOwnedStatus(int id, string ownerId, LifecycleAction action) =>
        ChangeStatus(db.Events.Where(item => item.Id == id && item.OrganizerId == ownerId), action);

    public Task<Outcome> AdminCancel(int id) =>
        ChangeStatus(db.Events.Where(item => item.Id == id), LifecycleAction.Cancel);

    private async Task<Outcome> ChangeStatus(IQueryable<CampusEvent> query, LifecycleAction action)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var item = await query.SingleOrDefaultAsync();
        if (item is null)
            return Outcome.Missing;

        string message;
        switch (action)
        {
            case LifecycleAction.Publish when item.Status == EventStatus.Draft && item.StartsAt > Now:
                item.Status = EventStatus.Published;
                message = "Event published.";
                break;
            case LifecycleAction.Cancel when item.Status == EventStatus.Published && item.StartsAt > Now:
                item.Status = EventStatus.Cancelled;
                message = "Event cancelled.";
                break;
            case LifecycleAction.Delete when item.Status == EventStatus.Draft &&
                !await db.Registrations.AnyAsync(registration => registration.EventId == item.Id):
                db.Events.Remove(item);
                message = "Draft deleted.";
                break;
            case LifecycleAction.Publish:
                return new("Only a draft with a future start time can be published.");
            case LifecycleAction.Cancel:
                return new("Only a published event that has yet to start can be cancelled.");
            default:
                return new("Only a draft with no registrations can be deleted.");
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(message, true);
    }
}
