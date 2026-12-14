using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Integrations.Dojah;
using PaySplit.Api.Integrations.Email;
using PaySplit.Api.Integrations.Monnify;
using PaySplit.Api.Jobs;
using PaySplit.Api.Options;
using PaySplit.Api.Services;
using QuestPDF.Infrastructure;
using Scalar.AspNetCore;

QuestPDF.Settings.License = LicenseType.Community;
// Store DateTime as plain UTC timestamps on Postgres (we only ever store UTC; see UtcDateTimeConverter).
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);
// Your own keys for local runs. This file is git-ignored and never copied into Docker images.
// Environment variables still win, so production settings are never overridden by it.
if (builder.Environment.IsDevelopment())
    builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true).AddEnvironmentVariables();
var config = builder.Configuration;

// ---------- Options (validated at startup so a missing key fails fast) ----------
void BindOptions<T>(string section) where T : class =>
    builder.Services.AddOptions<T>().Bind(config.GetSection(section)).ValidateDataAnnotations().ValidateOnStart();
BindOptions<AppOptions>(AppOptions.Section);
BindOptions<JwtOptions>(JwtOptions.Section);
BindOptions<SecurityOptions>(SecurityOptions.Section);
BindOptions<MonnifyOptions>(MonnifyOptions.Section);
BindOptions<DojahOptions>(DojahOptions.Section);
BindOptions<EmailOptions>(EmailOptions.Section);
BindOptions<SplitOptions>(SplitOptions.Section);

var appOptions = config.GetSection(AppOptions.Section).Get<AppOptions>() ?? new AppOptions();
var jwtOptions = config.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();

// ---------- Data ----------
var dataDir = Path.GetFullPath(appOptions.DataDirectory, builder.Environment.ContentRootPath);
Directory.CreateDirectory(dataDir);
// Postgres when ConnectionStrings:Postgres is set (online, e.g. Supabase); otherwise a local SQLite file.
var postgres = DatabaseSetup.NormalizePostgres(config.GetConnectionString("Postgres"));
if (postgres is not null)
{
    builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(postgres));
}
else
{
    var sqlite = config.GetConnectionString("Default")
                 ?? $"Data Source={Path.Combine(dataDir, "paysplit.db")};Default Timeout=30";
    builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(sqlite));
}

// Keys for Identity tokens and PII encryption. They must survive restarts: in the database on Postgres
// (hosts wipe their disks), or on the data folder with SQLite.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("PaySplit");
if (postgres is not null) dataProtection.PersistKeysToDbContext<AppDbContext>();
else dataProtection.PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDir, "keys")));

// ---------- Identity + JWT ----------
builder.Services.AddIdentityCore<AppUser>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 8;
        o.Password.RequireDigit = true;
        o.Password.RequireLowercase = true;
        o.Password.RequireUppercase = true;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.AllowedForNewUsers = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        // Email confirmation uses a 6-digit code (the Figma's "Please check your email" step), not a link.
        o.Tokens.EmailConfirmationTokenProvider = TokenOptions.DefaultEmailProvider;
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();
builder.Services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(3));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = TokenService.SigningKey(jwtOptions),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "sub",
            RoleClaimType = "role",
        };
        o.Events = new JwtBearerEvents
        {
            // Reject access tokens issued before a password change/reset/freeze (security stamp changed),
            // and tokens of frozen accounts.
            OnTokenValidated = async ctx =>
            {
                var sub = ctx.Principal?.FindFirst("sub")?.Value;
                var stamp = ctx.Principal?.FindFirst("sstamp")?.Value;
                if (!Guid.TryParse(sub, out var userId)) { ctx.Fail("Invalid subject."); return; }
                var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var current = await db.Users.AsNoTracking().Where(u => u.Id == userId)
                    .Select(u => new { u.SecurityStamp, u.IsFrozen }).FirstOrDefaultAsync();
                if (current is null || current.IsFrozen || current.SecurityStamp != stamp) ctx.Fail("Session is no longer valid.");
            },
        };
    });

// Secure by default: every endpoint needs a signed-in user unless marked [AllowAnonymous].
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy("Admin", p => p.RequireAuthenticatedUser().RequireRole(Roles.Admin));

// ---------- Rate limits ----------
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    static string Ip(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    static string UserOrIp(HttpContext c) => c.User.FindFirst("sub")?.Value ?? Ip(c);
    static FixedWindowRateLimiterOptions Window(int permits, int minutes) =>
        new() { PermitLimit = permits, Window = TimeSpan.FromMinutes(minutes), QueueLimit = 0 };

    o.AddPolicy("auth", c => RateLimitPartition.GetFixedWindowLimiter(Ip(c), _ => Window(10, 1)));
    o.AddPolicy("kyc", c => RateLimitPartition.GetFixedWindowLimiter(UserOrIp(c), _ => Window(5, 10)));
    o.AddPolicy("lookup", c => RateLimitPartition.GetFixedWindowLimiter(UserOrIp(c), _ => Window(30, 1)));
    o.AddPolicy("money", c => RateLimitPartition.GetFixedWindowLimiter(UserOrIp(c), _ => Window(10, 1)));
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/problem+json";
        await ctx.HttpContext.Response.WriteAsJsonAsync(new
        {
            status = 429, title = "Too many requests. Please wait a moment and try again.", code = "rate_limited",
        }, ct);
    };
});

// ---------- Web ----------
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddMemoryCache();
builder.Services.AddCors(o => o.AddPolicy("web", p => p
    .WithOrigins(appOptions.AllowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials() // refresh-token cookie
    .WithExposedHeaders("Content-Disposition")));
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // Hosting platforms (Render, Railway, Fly) terminate TLS in a proxy in front of us.
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});

// ---------- Integrations ----------
builder.Services.AddHttpClient<IMonnifyClient, MonnifyClient>((sp, http) =>
{
    var o = sp.GetRequiredService<IOptions<MonnifyOptions>>().Value;
    http.BaseAddress = new Uri(o.BaseUrl);
    http.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
});
builder.Services.AddHttpClient<IDojahClient, DojahClient>((sp, http) =>
{
    var o = sp.GetRequiredService<IOptions<DojahOptions>>().Value;
    http.BaseAddress = new Uri(o.BaseUrl);
    http.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
});
if (string.Equals(config["Email:Mode"], "Smtp", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<IEmailTransport, SmtpEmailTransport>();
else
    builder.Services.AddSingleton<IEmailTransport, LogEmailTransport>();

// ---------- App services ----------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<WebhookQueue>();
builder.Services.AddScoped<LedgerService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<PiiProtector>();
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<KycService>();
builder.Services.AddScoped<CollectionAccountService>();
builder.Services.AddScoped<SplitService>();
builder.Services.AddScoped<TransferService>();
builder.Services.AddScoped<PayInService>();
builder.Services.AddScoped<WebhookService>();
builder.Services.AddScoped<DocumentService>();
builder.Services.AddScoped<InsightsService>();

if (config.GetValue("Workers:Enabled", true))
{
    builder.Services.AddHostedService<WebhookDispatcher>();
    builder.Services.AddHostedService<WebhookRetryWorker>();
    builder.Services.AddHostedService<TransferWorker>();
    builder.Services.AddHostedService<PayCycleScheduler>();
    builder.Services.AddHostedService<EmailWorker>();
}

var app = builder.Build();

// ---------- Database ----------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (db.Database.GetMigrations().Any())
        db.Database.Migrate();
    else if (db.Database.IsNpgsql())
        await DatabaseSetup.CreatePostgresTablesAsync(db, app.Logger);
    else
    {
        app.Logger.LogWarning("No EF migrations found; creating the schema directly. Run 'dotnet ef migrations add InitialCreate' for production.");
        db.Database.EnsureCreated();
        SchemaPatches.Apply(db, app.Logger);
    }
    // WAL lets readers and the background workers run alongside writers (SQLite only).
    if (db.Database.IsSqlite()) db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
    await scope.ServiceProvider.GetRequiredService<LedgerService>().EnsureSystemAccountsAsync();
    await AdminSeeder.SeedAsync(scope.ServiceProvider, config, app.Logger);
}

// ---------- Pipeline ----------
app.UseForwardedHeaders();
app.UseExceptionHandler();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Cache-Control"] = "no-store"; // financial data must not be cached
    await next();
});

app.UseCors("web");
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

if (app.Environment.IsDevelopment() || config.GetValue<bool>("App:EnableApiDocs"))
{
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference().AllowAnonymous(); // browse the API at /scalar
}

app.Run();

public partial class Program;
