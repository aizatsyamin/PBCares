using PbCares.Core;
using PbCares.Portal.Components;
using PbCares.Portal.Services;
using PbCares.Portal.Presentation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.HttpResults;
using System.Security.Claims;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.LogoutPath = "/auth/logout";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.Cookie.Name = ".PbCares.AdAuthentication";
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    });
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

if (!builder.Environment.IsDevelopment())
    throw new InvalidOperationException("The portal has no HR integration and cannot run outside Development.");

builder.Services.AddSingleton<IClock, PbCares.Core.SystemClock>();
builder.Services.AddSingleton<IHrCoreClient, UnavailableHrCoreClient>();
builder.Services.AddSingleton<IDirectoryCredentialValidator, DirectoryCredentialValidator>();
builder.Services.AddSingleton<ActiveDirectoryAuthenticator>();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<SqlEventService>();
builder.Services.AddScoped<IEventService>(sp => sp.GetRequiredService<SqlEventService>());
builder.Services.AddScoped<IRegistrationService>(sp => sp.GetRequiredService<SqlEventService>());
builder.Services.AddScoped<IEventBannerService>(sp => sp.GetRequiredService<SqlEventService>());

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();

app.MapPost("/auth/login", async (HttpContext http, IAntiforgery antiforgery, ActiveDirectoryAuthenticator directory) =>
{
    if (!http.Request.IsHttps || !http.Request.HasFormContentType)
        return Results.BadRequest("Sign-in requires HTTPS and a valid form.");
    try
    {
        await antiforgery.ValidateRequestAsync(http);
    }
    catch (AntiforgeryValidationException)
    {
        return Results.BadRequest("The sign-in form expired. Reload the page and try again.");
    }
    var form = await http.Request.ReadFormAsync();
    var username = form["username"].ToString();
    var password = form["password"].ToString();
    var returnUrl = form["returnUrl"].ToString();
    var safe = returnUrl.Length <= 2048 && Uri.IsWellFormedUriString(returnUrl, UriKind.Relative)
        && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\")
        ? returnUrl : "/";
    var result = directory.Authenticate(username, password);
    if (result.Status != DirectorySignInStatus.Success)
    {
        var error = result.Status == DirectorySignInStatus.Unavailable ? "unavailable" : "credentials";
        return Results.Redirect("/?signin=1&error=" + error + "&returnUrl=" + Uri.EscapeDataString(safe));
    }
    var claims = new List<Claim> { new("staff_id", result.StaffId!), new(ClaimTypes.Name, result.Name!) };
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
    return Results.Redirect(safe);
}).RequireRateLimiting("login");

// Sign-in is a dialog on the list page, so /login just opens it.
app.MapGet("/login", (HttpContext http) =>
{
    var query = http.Request.QueryString.HasValue ? "&" + http.Request.QueryString.Value![1..] : "";
    return Results.Redirect("/?signin=1" + query);
});

app.MapGet("/auth/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/");
});

app.MapGet("/event-banners/{eventId:long}", async Task<Results<FileContentHttpResult, RedirectHttpResult, NotFound>> (
    long eventId, IEventBannerService service, HttpContext http, CancellationToken cancellationToken) =>
{
    var banner = await service.GetBannerAsync(eventId, cancellationToken);
    if (banner is null) return TypedResults.NotFound();
    if (banner.Content is null || banner.MimeType is null)
        return TypedResults.Redirect(Fmt.CategoryImage(banner.Category));
    http.Response.Headers["X-Content-Type-Options"] = "nosniff";
    return TypedResults.File(banner.Content, banner.MimeType);
}).AllowAnonymous().WithName("GetEventBanner").WithSummary("Get a published event banner");

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
