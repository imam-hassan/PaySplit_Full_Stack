using Microsoft.AspNetCore.Identity;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;

namespace PaySplit.Api.Services;

/// <summary>
/// Creates the Admin role, and the first admin from Admin:Email / Admin:Password if both are set.
/// Set them as secrets (never in appsettings.json), start the app once, then you can remove the password.
/// </summary>
public static class AdminSeeder
{
    public static async Task SeedAsync(IServiceProvider services, IConfiguration config, ILogger logger)
    {
        var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roles.RoleExistsAsync(Roles.Admin))
            await roles.CreateAsync(new IdentityRole<Guid>(Roles.Admin) { Id = Guid.NewGuid() });

        var email = config["Admin:Email"]?.Trim().ToLowerInvariant();
        var password = config["Admin:Password"];
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password)) return;

        var users = services.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            var db = services.GetRequiredService<AppDbContext>();
            var ledger = services.GetRequiredService<LedgerService>();
            var clock = services.GetRequiredService<TimeProvider>();
            user = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FirstName = "PaySplit",
                LastName = "Admin",
                CreatedAt = clock.UtcNow(),
            };
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                logger.LogError("Could not create the admin user: {Errors}", string.Join("; ", created.Errors.Select(e => e.Description)));
                return;
            }
            ledger.CreateUserAccounts(user.Id);
            db.SplitSettings.Add(new SplitSettings { UserId = user.Id, UpdatedAt = clock.UtcNow() });
            await db.SaveChangesAsync();
            logger.LogInformation("Admin user {Email} created", Masking.Email(email));
        }

        if (!await users.IsInRoleAsync(user, Roles.Admin))
            await users.AddToRoleAsync(user, Roles.Admin);
    }
}
