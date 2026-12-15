using PbCares.Core;
using PbCares.Portal.Components;
using PbCares.Portal.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Dev-only login: cookie auth with a staff ID picked from the seeded list. Replace with <BANK_SSO> (FSD §2) before go-live.
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.LogoutPath = "/auth/logout";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
    });
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

if (!builder.Environment.IsDevelopment())
    throw new InvalidOperationException("The portal currently uses development-only staff authentication and cannot run outside Development.");

FakeStore.HrCoreAvailable = builder.Configuration.GetValue("Fakes:HrCoreAvailable", true);
builder.Services.AddSingleton<IClock, PbCares.Core.SystemClock>();
builder.Services.AddSingleton<IHrCoreClient, FakeHrCoreClient>();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<SqlEventService>();
builder.Services.AddScoped<IEventService>(sp => sp.GetRequiredService<SqlEventService>());
builder.Services.AddScoped<IRegistrationService>(sp => sp.GetRequiredService<SqlEventService>());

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
app.UseAntiforgery();

// Dev login endpoints. Only the fake accounts with their dev passwords are accepted.
app.MapPost("/auth/login", async (HttpContext http) =>
{
    var form = await http.Request.ReadFormAsync();
    var username = form["username"].ToString().Trim().ToLowerInvariant();
    var password = form["password"].ToString();
    var returnUrl = form["returnUrl"].ToString();
    if (!FakeStore.Staff.TryGetValue(username, out var staff)
        || !FakeStore.DevPasswords.TryGetValue(username, out var expected)
        || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes(expected)))
        return Results.Redirect("/?signin=1&error=1&username=" + Uri.EscapeDataString(username)
            + "&returnUrl=" + Uri.EscapeDataString(returnUrl));

    var claims = new List<Claim> { new("staff_id", username), new(ClaimTypes.Name, staff.Name) };
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
    var safe = Uri.IsWellFormedUriString(returnUrl, UriKind.Relative) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//")
        ? returnUrl : "/";
    return Results.Redirect(safe);
}).DisableAntiforgery();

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

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
