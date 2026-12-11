using Cems.Data;
using Cems.Models;
using Cems.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var keys = builder.Services.AddDataProtection().SetApplicationName("CEMS");
var sqlServer = builder.Configuration.GetConnectionString("CampusSqlServer");
if (!string.IsNullOrWhiteSpace(sqlServer))
{
    builder.Services.AddDbContext<SqlServerCampusDb>(options => options.UseSqlServer(sqlServer));
    builder.Services.AddScoped<CampusDb>(services => services.GetRequiredService<SqlServerCampusDb>());
    keys.PersistKeysToDbContext<SqlServerCampusDb>();
}
else
{
    var data = Path.GetFullPath(builder.Configuration["Campus:DataDirectory"] ??
        Path.Combine(builder.Environment.ContentRootPath, "App_Data"));
    Directory.CreateDirectory(data);
    var connection = new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(data, "campus.db"),
        ForeignKeys = true,
        DefaultTimeout = 10
    }.ToString();
    builder.Services.AddDbContext<CampusDb>(options => options.UseSqlite(connection));
    keys.PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(data, "keys")));
}
builder.Services.AddIdentity<CampusUser, IdentityRole>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 10;
}).AddEntityFrameworkStores<CampusDb>().AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/Denied";
    options.Cookie.Name = "Campus.Events.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    // Keep login and access-denied redirects on the browser's public hostname.
    options.Events.OnRedirectToLogin = context => RedirectWithinSite(context.Response, context.RedirectUri);
    options.Events.OnRedirectToAccessDenied = context => RedirectWithinSite(context.Response, context.RedirectUri);
    options.Events.OnValidatePrincipal = async context =>
    {
        var manager = context.HttpContext.RequestServices.GetRequiredService<SignInManager<CampusUser>>();
        if (await manager.ValidateSecurityStampAsync(context.Principal) is not null)
            return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
    };
});
builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
    ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always);
builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<EventWorkflows>();

var app = builder.Build();
app.UseExceptionHandler(handler => handler.Run(context =>
    ErrorPages.Write(context, 500, "Something went wrong.", "Please try again in a moment.")));
app.UseStatusCodePages(context =>
{
    var code = context.HttpContext.Response.StatusCode;
    return code switch
    {
        404 => ErrorPages.Write(context.HttpContext, code, "Page unavailable.", "This page could not be found."),
        403 => ErrorPages.Write(context.HttpContext, code, "Access denied.", "Your account does not have access to this page."),
        400 => ErrorPages.Write(context.HttpContext, code, "Request could not be completed.", "Return to the page and try again."),
        _ => Task.CompletedTask
    };
});
app.UseStaticFiles();
app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "private, no-store";
    await next();
});
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/healthz", () => Results.Text("ok"));
app.MapControllerRoute("default", "{controller=Events}/{action=Index}/{id?}");

await Bootstrap.Initialize(app.Services);
await app.RunAsync();

static Task RedirectWithinSite(HttpResponse response, string destination)
{
    response.Redirect(Uri.TryCreate(destination, UriKind.Absolute, out var address)
        ? address.PathAndQuery : destination);
    return Task.CompletedTask;
}

public partial class Program;

static class ErrorPages
{
    public static async Task Write(HttpContext context, int code, string title, string message)
    {
        context.Response.StatusCode = code;
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "private, no-store";
        await context.Response.WriteAsync($"""
            <!doctype html><html lang="en"><meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{title} · Campus Events</title><link rel="stylesheet" href="/site.css">
            <main class="frame error-page"><h1>{title}</h1><p>{message}</p><a href="/">Explore events</a></main></html>
            """);
    }
}
