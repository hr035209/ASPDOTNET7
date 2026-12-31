using ASPDOTNET.Data;
using ASPDOTNET.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);

// A new value is created every time the application starts.
// Login cookies from an earlier run carry the old value, so they are
// rejected and everybody (even the admin) must log in again.
var sessionStamp = Guid.NewGuid().ToString("N");

builder.Services.AddControllersWithViews(options =>
{
    // every page needs a login, except the ones marked [AllowAnonymous]
    var policy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    options.Filters.Add(new AuthorizeFilter(policy));
});

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// Cookie login
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;

        options.Events = new CookieAuthenticationEvents
        {
            OnSigningIn = context =>
            {
                context.Principal?.Identities.FirstOrDefault()?
                    .AddClaim(new Claim("session_stamp", sessionStamp));

                return Task.CompletedTask;
            },

            OnValidatePrincipal = async context =>
            {
                var stamp = context.Principal?.FindFirst("session_stamp")?.Value;

                bool closed = false;

                // a student who was deleted is signed out at the next click, not only at the next login
                if (stamp == sessionStamp && context.Principal!.IsInRole(Roles.Student) &&
                    int.TryParse(context.Principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId))
                {
                    var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();

                    closed = await db.StudentRecords.AnyAsync(s => s.UserId == userId && s.DeletedAt != null);
                }

                if (stamp != sessionStamp || closed)
                {
                    context.RejectPrincipal();

                    await context.HttpContext.SignOutAsync(
                        CookieAuthenticationDefaults.AuthenticationScheme);
                }
            }
        };
    });

builder.Services.AddAuthorization();

// looks for the emails of the CONTACT page in the Gmail inbox of the institution (does nothing until ContactGmail is written in the settings)
builder.Services.AddHostedService<ASPDOTNET.Services.ContactGmailReader>();

var app = builder.Build();


if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();   // who is the user (must come first)
app.UseAuthorization();    // what is the user allowed to do

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();