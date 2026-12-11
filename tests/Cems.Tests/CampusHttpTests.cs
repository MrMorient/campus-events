using System.Net;
using System.Text.RegularExpressions;
using Cems.Data;
using Cems.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cems.Tests;

public partial class CampusHttpTests : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"cems-{Guid.NewGuid():N}");
    private string? testSqlConnection;
    private CampusFactory factory = null!;
    private const string Password = "CampusDemo!42";

    private sealed class CampusFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider, TestClock>();
            });
        }
    }

    private sealed class TestClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2030, 3, 1, 12, 0, 0, TimeSpan.Zero);
    }

    public Task InitializeAsync()
    {
        Environment.SetEnvironmentVariable("Campus__DataDirectory", directory);
        Environment.SetEnvironmentVariable("Campus__Demo", "true");
        var sqlServer = Environment.GetEnvironmentVariable("CEMS_TEST_SQL_SERVER");
        if (!string.IsNullOrWhiteSpace(sqlServer))
        {
            testSqlConnection = new SqlConnectionStringBuilder(sqlServer)
            {
                InitialCatalog = $"CemsTest_{Guid.NewGuid():N}"
            }.ConnectionString;
            Environment.SetEnvironmentVariable("ConnectionStrings__CampusSqlServer", testSqlConnection);
        }
        factory = new CampusFactory();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await factory.DisposeAsync();
        if (testSqlConnection is not null)
        {
            Environment.SetEnvironmentVariable("ConnectionStrings__CampusSqlServer", null);
            var options = new DbContextOptionsBuilder<SqlServerCampusDb>().UseSqlServer(testSqlConnection).Options;
            await using var db = new SqlServerCampusDb(options);
            await db.Database.EnsureDeletedAsync();
        }
        else
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
        Environment.SetEnvironmentVariable("Campus__DataDirectory", null);
        Environment.SetEnvironmentVariable("Campus__Demo", null);
    }

    [Fact]
    public async Task PublicCatalogNormalizesPagesAndKeepsFilters()
    {
        using var browser = Visitor();
        var first = await Html(browser, "/Events?page=-7");
        Assert.Contains("Page 1 of 2", first);
        var last = await Html(browser, "/Events?page=999&pageSize=10");
        Assert.Contains("Page 2 of 2", last);
        Assert.DoesNotContain("Design Thinking Lab", last);
        Assert.DoesNotContain("Climate Forum", last);
        var search = await Html(browser, "/Events?search=Main+Quad&page=no");
        Assert.Contains("1 matching event", search);
        Assert.Contains("Live on the Lawn", search);
        var category = await Query(db => db.Categories.Where(item => item.Name == "Community").Select(item => item.Id).SingleAsync());
        var empty = await Html(browser, $"/Events?search=Main+Quad&categoryId={category}&page=999");
        Assert.Contains("No events match your filters", empty);
        Assert.DoesNotContain("Event results pages", empty);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync("/Events?pageSize=")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync("/Events?pageSize=11")).StatusCode);
    }

    [Fact]
    public async Task AccountCreationGrantsParticipantAndLoginRetainsLocalReturn()
    {
        using var browser = Visitor();
        using var challenge = await browser.GetAsync("/Registrations");
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        var returnUrl = QueryHelpers.ParseQuery(new Uri(browser.BaseAddress!, challenge.Headers.Location!).Query)["ReturnUrl"].ToString();
        Assert.Equal("/Registrations", returnUrl);
        await SignUp(browser, "new@campus.example");
        using var duplicate = await Post(browser, "/Account/SignUp", "/Account/SignUp",
            ("DisplayName", "Second"), ("Email", "NEW@campus.example"), ("Password", Password), ("ConfirmPassword", Password));
        Assert.Contains("An account already uses this email.", await duplicate.Content.ReadAsStringAsync());
        using var wrong = await Post(browser, "/Account/Login", "/Account/Login",
            ("Email", "new@campus.example"), ("Password", "Wrong"));
        using var unknown = await Post(browser, "/Account/Login", "/Account/Login",
            ("Email", "missing@campus.example"), ("Password", "Wrong"));
        Assert.Contains("The email or password is incorrect.", await wrong.Content.ReadAsStringAsync());
        Assert.Contains("The email or password is incorrect.", await unknown.Content.ReadAsStringAsync());

        using var login = await SignIn(browser, "new@campus.example", returnUrl);
        Assert.Equal("/Registrations", login.Headers.Location!.OriginalString);
        Assert.Contains("My registrations", await Html(browser, "/Registrations"));
        using var signOut = await Post(browser, "/Account/Logout", "/Registrations");
        Assert.Equal(HttpStatusCode.Redirect, signOut.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/Registrations")).StatusCode);
    }

    [Fact]
    public async Task RegistrationRejectsDuplicateAndWithdrawalReleasesCapacity()
    {
        using var browser = Visitor();
        using var login = await SignIn(browser, "participant@campus.example");
        var id = await EventId("Volunteer Fair");
        var detail = $"/Events/Details/{id}";
        using var success = await Post(browser, $"/Registrations/Register/{id}", detail);
        Assert.Equal(HttpStatusCode.Redirect, success.StatusCode);
        Assert.Contains("1 registered", await Html(browser, detail));
        using var duplicate = await Post(browser, $"/Registrations/Register/{id}", detail);
        Assert.Equal(HttpStatusCode.Redirect, duplicate.StatusCode);
        Assert.Contains("already have a registration", await Html(browser, detail));
        Assert.Equal(1, await Count(id));
        await Assert.ThrowsAsync<DbUpdateException>(() => Query(async db =>
        {
            var userId = await db.Registrations.Where(item => item.EventId == id).Select(item => item.UserId).SingleAsync();
            db.Registrations.Add(new Registration { EventId = id, UserId = userId, CreatedAt = DateTime.UtcNow });
            return await db.SaveChangesAsync();
        }));
        Assert.Equal(1, await Count(id));

        using var cancelling = await Post(browser, $"/Registrations/Withdraw/{id}", "/Registrations");
        Assert.Equal(HttpStatusCode.Redirect, cancelling.StatusCode);
        Assert.Contains("0 registered", await Html(browser, detail));
        Assert.Equal(0, await Count(id));
    }

    [Fact]
    public async Task ConcurrentRequestsForLastSeatProduceOneRegistration()
    {
        using var first = Visitor();
        using var second = Visitor();
        await SignUp(second, "second@campus.example");
        using var firstLogin = await SignIn(first, "participant@campus.example");
        using var secondLogin = await SignIn(second, "second@campus.example");
        var id = await EventId("Volunteer Fair");
        var detail = $"/Events/Details/{id}";
        var firstToken = await Token(first, detail);
        var secondToken = await Token(second, detail);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<string> Register(HttpClient browser, string token) => Task.Run(async () =>
        {
            await start.Task;
            using var response = await Send(browser, $"/Registrations/Register/{id}", token);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            return await Html(browser, detail);
        });

        var outcomes = new[] { Register(first, firstToken), Register(second, secondToken) };
        start.SetResult();
        var feedback = await Task.WhenAll(outcomes);
        Assert.Single(feedback, page => page.Contains("You’re registered.", StringComparison.Ordinal));
        Assert.Single(feedback, page => page.Contains("No places are available.", StringComparison.Ordinal));
        Assert.Equal(1, await Count(id));
    }

    [Fact]
    public async Task RegistrationRejectsStartedCancelledAndDraftEvents()
    {
        using var browser = Visitor();
        using var login = await SignIn(browser, "participant@campus.example");
        var started = await EventId("Design Thinking Lab");
        var cancelled = await EventId("Live on the Lawn");
        var draft = await EventId("Climate Forum");
        await Query(async db =>
        {
            var item = await db.Events.SingleAsync(row => row.Id == started);
            item.StartsAt = new TestClock().GetUtcNow().UtcDateTime;
            (await db.Events.SingleAsync(row => row.Id == cancelled)).Status = EventStatus.Cancelled;
            return await db.SaveChangesAsync();
        });
        var token = await Token(browser, "/");
        using var startedResult = await Send(browser, $"/Registrations/Register/{started}", token);
        Assert.Equal(HttpStatusCode.Redirect, startedResult.StatusCode);
        Assert.Contains("Registration is unavailable", await Html(browser, $"/Events/Details/{started}"));
        using var cancelledResult = await Send(browser, $"/Registrations/Register/{cancelled}", token);
        Assert.Equal(HttpStatusCode.Redirect, cancelledResult.StatusCode);
        Assert.Contains("has been cancelled", await Html(browser, $"/Events/Details/{cancelled}"));
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(browser, $"/Registrations/Register/{draft}", token)).StatusCode);
        Assert.Equal(0, await Query(db => db.Registrations.CountAsync()));
    }

    [Fact]
    public async Task OrganizerOwnershipAndAntiforgeryAreEnforced()
    {
        using var browser = Visitor();
        using var login = await SignIn(browser, "organizer@campus.example");
        var foreign = await EventId("Climate Forum");
        var own = await EventId("Design Thinking Lab");
        using var detail = await browser.GetAsync($"/Events/Details/{foreign}");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        Assert.DoesNotContain("Climate Forum", await detail.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/Organizer/Roster/{foreign}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/Organizer/Edit/{foreign}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(browser, $"/Organizer/Publish/{foreign}", "/Organizer")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync($"/Organizer/Cancel/{own}", null)).StatusCode);
        Assert.Equal(EventStatus.Published, await Status(own));
        Assert.Equal(EventStatus.Draft, await Status(foreign));
    }

    [Fact]
    public async Task OrganizerLifecycleAcceptsBoundFormAndKeepsCancelFinal()
    {
        using var browser = Visitor();
        using var login = await SignIn(browser, "organizer@campus.example");
        var category = await Query(db => db.Categories.Select(row => row.Id).FirstAsync());
        var fields = new (string, string)[]
        {
            ("Form.Title", "Test event"), ("Form.Location", "Lab"),
            ("Form.Description", "A test description"), ("Form.CategoryId", category.ToString()),
            ("Form.StartsAt", "2030-03-15T14:00"), ("Form.EndsAt", "2030-03-15T16:00"), ("Form.Capacity", "2")
        };
        using var created = await Post(browser, "/Organizer/Create", "/Organizer/Create", fields);
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var id = await EventId("Test event");
        Assert.Equal(EventStatus.Draft, await Status(id));
        Assert.Equal(HttpStatusCode.Redirect, (await Post(browser, $"/Organizer/Publish/{id}", "/Organizer")).StatusCode);
        Assert.Equal(EventStatus.Published, await Status(id));
        fields[1] = ("Form.Location", "Updated Lab");
        Assert.Equal(HttpStatusCode.Redirect,
            (await Post(browser, $"/Organizer/Edit/{id}", $"/Organizer/Edit/{id}", fields)).StatusCode);
        Assert.Contains("Updated Lab", await Html(browser, $"/Events/Details/{id}"));
        Assert.Equal(HttpStatusCode.Redirect, (await Post(browser, $"/Organizer/Cancel/{id}", "/Organizer")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Post(browser, $"/Organizer/Publish/{id}", "/Organizer")).StatusCode);
        Assert.Equal(EventStatus.Cancelled, await Status(id));
        Assert.Contains("has been cancelled", await Html(browser, $"/Events/Details/{id}"));
        Assert.Equal(HttpStatusCode.Redirect, (await Post(browser, "/Organizer/Create", "/Organizer/Create", fields)).StatusCode);
        var draftId = await Query(db => db.Events.Where(item => item.Title == "Test event" && item.Status == EventStatus.Draft)
            .Select(item => item.Id).SingleAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await Post(browser, $"/Organizer/Delete/{draftId}", "/Organizer")).StatusCode);
        Assert.False(await Query(db => db.Events.AnyAsync(item => item.Id == draftId)));
    }

    [Fact]
    public async Task PublishedCapacityCannotDropBelowRegistrations()
    {
        using var browser = Visitor();
        using var login = await SignIn(browser, "organizer@campus.example");
        var id = await EventId("Design Thinking Lab");
        var category = await Query(async db =>
        {
            var item = await db.Events.SingleAsync(row => row.Id == id);
            var participants = await db.Users.OrderBy(user => user.Id).Take(2).Select(user => user.Id).ToArrayAsync();
            db.Registrations.AddRange(participants.Select(userId => new Registration
                { EventId = id, UserId = userId, CreatedAt = DateTime.UtcNow }));
            await db.SaveChangesAsync();
            return item.CategoryId;
        });
        var edit = $"/Organizer/Edit/{id}";
        using var result = await Post(browser, edit, edit,
            ("Form.Title", "Rejected title"), ("Form.Location", "Lab"), ("Form.Description", "Description"),
            ("Form.CategoryId", category.ToString()), ("Form.StartsAt", "2030-03-15T14:00"),
            ("Form.EndsAt", "2030-03-15T16:00"), ("Form.Capacity", "1"));
        Assert.Contains("Capacity cannot be lower", await result.Content.ReadAsStringAsync());
        Assert.Equal(id, await EventId("Design Thinking Lab"));
        Assert.Equal(2, await Count(id));
    }

    [Fact]
    public async Task AdminOversightPreservesPageAndRoleBoundaries()
    {
        using var admin = Visitor();
        using var adminLogin = await SignIn(admin, "admin@campus.example");
        using var participant = Visitor();
        using var participantLogin = await SignIn(participant, "participant@campus.example");
        Assert.Equal(HttpStatusCode.Redirect, (await participant.GetAsync("/Admin/Events")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await participant.GetAsync("/Account/Denied")).StatusCode);
        var adminPage = await Html(admin, "/Admin/Events?page=999&pageSize=10");
        Assert.Contains("Page 2 of 2", adminPage);
        Assert.Contains("Climate Forum", adminPage);
        Assert.DoesNotContain(">Registrations</a>", adminPage);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/Admin/Events?pageSize=malformed")).StatusCode);

        var id = await EventId("Mini Zine Fair");
        using var result = await Post(admin, $"/Admin/Cancel/{id}", "/Admin/Events?page=2&pageSize=10",
            ("page", "2"), ("pageSize", "10"));
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        Assert.Contains("page=2", result.Headers.Location!.OriginalString);
        Assert.Contains("pageSize=10", result.Headers.Location!.OriginalString);
        Assert.Equal(EventStatus.Cancelled, await Status(id));
    }

    [Fact]
    public async Task AdminCategoriesEnforceUniquenessAndReferenceProtection()
    {
        using var browser = Visitor();
        using var login = await SignIn(browser, "admin@campus.example");
        const string path = "/Admin/Categories";
        using var created = await Post(browser, path, path, ("Form.Name", "Student Clubs"));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        using var duplicate = await Post(browser, path, path, ("Form.Name", "student clubs"));
        Assert.Contains("already exists", await duplicate.Content.ReadAsStringAsync());
        var id = await Query(db => db.Categories.Where(item => item.Name == "Student Clubs").Select(item => item.Id).SingleAsync());
        using var edited = await Post(browser, $"{path}/{id}", $"{path}/{id}", ("Form.Name", "Campus Clubs"));
        Assert.Equal(HttpStatusCode.Redirect, edited.StatusCode);
        Assert.Contains("Campus Clubs", await Html(browser, path));
        using var deleted = await Post(browser, $"/Admin/DeleteCategory/{id}", path);
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.DoesNotContain("Campus Clubs", await Html(browser, path));
        var inUse = await Query(db => db.Categories.Where(item => item.Name == "Workshops").Select(item => item.Id).SingleAsync());
        using var refused = await Post(browser, $"/Admin/DeleteCategory/{inUse}", path);
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
        Assert.Contains("in use and cannot be deleted", await Html(browser, path));
    }

    [Fact]
    public async Task DualRoleReadsForeignRosterButCannotEditAndRoleRemovalTakesEffect()
    {
        using var admin = Visitor();
        using var login = await SignIn(admin, "admin@campus.example");
        var adminId = await Query(db => db.Users.Where(user => user.Email == "admin@campus.example").Select(user => user.Id).SingleAsync());
        const string people = "/Admin/People";
        using var granted = await Post(admin, $"/Admin/OrganizerAccess/{adminId}", people, ("grant", "true"));
        Assert.Equal(HttpStatusCode.Redirect, granted.StatusCode);
        using var afterGrant = await SignIn(admin, "admin@campus.example");
        var foreign = await EventId("Climate Forum");
        Assert.Contains("Current registrations", await Html(admin, $"/Organizer/Roster/{foreign}"));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/Organizer/Edit/{foreign}")).StatusCode);
        using var revoked = await Post(admin, $"/Admin/OrganizerAccess/{adminId}", people, ("grant", "false"));
        Assert.Equal(HttpStatusCode.Redirect, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await admin.GetAsync($"/Organizer/Roster/{foreign}")).StatusCode);
        using var afterRevoke = await SignIn(admin, "admin@campus.example");
        using var denied = await admin.GetAsync($"/Organizer/Roster/{foreign}");
        Assert.Equal("/Account/Denied", new Uri(admin.BaseAddress!, denied.Headers.Location!).AbsolutePath);
    }

    private HttpClient Visitor() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    private Task<int> EventId(string title) => Query(db => db.Events.Where(item => item.Title == title).Select(item => item.Id).SingleAsync());
    private Task<int> Count(int id) => Query(db => db.Registrations.CountAsync(item => item.EventId == id));
    private Task<EventStatus> Status(int id) => Query(db => db.Events.Where(item => item.Id == id).Select(item => item.Status).SingleAsync());

    private async Task<T> Query<T>(Func<CampusDb, Task<T>> get)
    {
        using var scope = factory.Services.CreateScope();
        return await get(scope.ServiceProvider.GetRequiredService<CampusDb>());
    }

    private static async Task SignUp(HttpClient browser, string email)
    {
        using var result = await Post(browser, "/Account/SignUp", "/Account/SignUp",
            ("DisplayName", "Test Student"), ("Email", email), ("Password", Password), ("ConfirmPassword", Password));
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
    }

    private static async Task<HttpResponseMessage> SignIn(HttpClient browser, string email, string returnUrl = "")
    {
        var result = await Post(browser, "/Account/Login", "/Account/Login",
            ("Email", email), ("Password", Password), ("ReturnUrl", returnUrl));
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        return result;
    }

    private static async Task<HttpResponseMessage> Post(HttpClient browser, string path, string page,
        params (string Name, string Value)[] fields) =>
        await Send(browser, path, await Token(browser, page), fields);

    private static async Task<HttpResponseMessage> Send(HttpClient browser, string path, string token,
        params (string Name, string Value)[] fields)
    {
        var values = fields.Append(("__RequestVerificationToken", token));
        using var content = new FormUrlEncodedContent(values.Select(pair => new KeyValuePair<string, string>(pair.Item1, pair.Item2)));
        return await browser.PostAsync(path, content);
    }

    private static async Task<string> Html(HttpClient browser, string path) =>
        WebUtility.HtmlDecode(await browser.GetStringAsync(path));

    private static async Task<string> Token(HttpClient browser, string path)
    {
        var match = TokenPattern().Match(await Html(browser, path));
        Assert.True(match.Success, $"No antiforgery field on {path}");
        return match.Groups[1].Value;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();
}
