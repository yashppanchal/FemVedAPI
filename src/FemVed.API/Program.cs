using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using DotNetEnv;
using FemVed.API.Extensions;
using FemVed.API.Middleware;
using FemVed.Application.Common.Behaviours;
using FemVed.Infrastructure.Extensions;
using FluentValidation;
using MediatR;
using Serilog;
using Serilog.Sinks.PostgreSQL.ColumnWriters;

// ── Load .env.local if it exists (local development only) ────────────────────
// Searches the current directory and all parent directories for .env.local.
// In production (Railway) this file does not exist — real env vars are used instead.
Env.TraversePath().Load(".env.local");

// ── Bootstrap Serilog from appsettings before anything else ──────────────────
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    Log.Information("Starting FemVed API");

    var builder = WebApplication.CreateBuilder(args);

    // ── Serilog ───────────────────────────────────────────────────────────────
    // Columns written to the `logs` table in PostgreSQL.
    // log_event (JSONB) contains ALL structured properties — fully queryable.
    var logColumnOptions = new Dictionary<string, ColumnWriterBase>
    {
        ["timestamp"]        = new TimestampColumnWriter(),
        ["level"]            = new LevelColumnWriter(renderAsText: true),
        ["message"]          = new RenderedMessageColumnWriter(),
        ["message_template"] = new MessageTemplateColumnWriter(),
        ["exception"]        = new ExceptionColumnWriter(),
        ["log_event"]        = new LogEventSerializedColumnWriter(), // full JSON
        ["source_context"]   = new SinglePropertyColumnWriter("SourceContext")
    };

    builder.Host.UseSerilog((ctx, lc) =>
    {
        lc.ReadFrom.Configuration(ctx.Configuration);

        var connStr = ctx.Configuration["DB_CONNECTION_STRING"];
        if (!string.IsNullOrWhiteSpace(connStr))
        {
            lc.WriteTo.PostgreSQL(
                connectionString:  connStr,
                tableName:         "logs",
                columnOptions:     logColumnOptions,
                needAutoCreateTable: true,
                schemaName:        "public",
                batchSizeLimit:    50,
                period:            TimeSpan.FromSeconds(5));
        }
    });

    // ── Controllers ──────────────────────────────────────────────────────────
    builder.Services.AddControllers()
        .AddJsonOptions(opts =>
            opts.JsonSerializerOptions.Converters.Add(
                new System.Text.Json.Serialization.JsonStringEnumConverter()));

    // ── Swagger ──────────────────────────────────────────────────────────────
    builder.Services.AddSwaggerWithAuth();

    // ── JWT Auth + Authorization Policies ────────────────────────────────────
    builder.Services.AddJwtAuthentication(builder.Configuration);
    builder.Services.AddAuthorizationPolicies();

    // ── MediatR + Pipeline Behaviours ────────────────────────────────────────
    // Order: ValidationBehaviour → CaptchaVerificationBehaviour → LoggingBehaviour → PerformanceBehaviour → Handler
    builder.Services.AddMediatR(cfg =>
    {
        cfg.RegisterServicesFromAssembly(typeof(FemVed.Application.Common.Behaviours.ValidationBehaviour<,>).Assembly);
        cfg.AddOpenBehavior(typeof(ValidationBehaviour<,>));
        cfg.AddOpenBehavior(typeof(CaptchaVerificationBehaviour<,>));
        cfg.AddOpenBehavior(typeof(LoggingBehaviour<,>));
        cfg.AddOpenBehavior(typeof(PerformanceBehaviour<,>));
    });

    // ── FluentValidation ─────────────────────────────────────────────────────
    builder.Services.AddValidatorsFromAssembly(typeof(FemVed.Application.Common.Behaviours.ValidationBehaviour<,>).Assembly);

    // ── Infrastructure (EF Core, Repositories, UoW) ──────────────────────────
    builder.Services.AddInfrastructure(builder.Configuration);

    // ── Rate Limiting (ASP.NET Core built-in) ────────────────────────────────
    // Design:
    //   • Named endpoint policies below cap the PER-MINUTE burst rate. They are all
    //     partitioned PER IP (or per user for orders) — one abuser can't starve others.
    //   • The GlobalLimiter (further down) runs on EVERY request in addition to the
    //     endpoint policy and enforces the sustained PER-HOUR caps, scoped by path.
    // NOTE: UseRateLimiter is placed AFTER UseAuthentication in the pipeline so that
    // per-user partitioning (orders) can read the authenticated user's id claim.
    static string ClientIp(HttpContext ctx) =>
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    static string ClientUserOrIp(HttpContext ctx) =>
        ctx.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? ctx.User?.FindFirst("sub")?.Value
        ?? ClientIp(ctx);

    static RateLimitPartition<string> PerIpFixedWindow(HttpContext ctx, string prefix, int permit, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{prefix}:{ClientIp(ctx)}",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window      = window,
                PermitLimit = permit,
                QueueLimit  = 0
            });

    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        // General API: 120 requests per minute PER IP.
        options.AddPolicy("global", ctx => PerIpFixedWindow(ctx, "global-min", 120, TimeSpan.FromMinutes(1)));

        // Auth endpoints: 10 requests per minute PER IP (brute-force protection).
        options.AddPolicy("auth", ctx => PerIpFixedWindow(ctx, "auth-min", 10, TimeSpan.FromMinutes(1)));

        // Contact form — burst cap: 1 request per minute PER IP.
        options.AddPolicy("contact", ctx => PerIpFixedWindow(ctx, "contact-min", 1, TimeSpan.FromMinutes(1)));

        // Waitlist signup — burst cap: 3 requests per minute PER IP (room for a typo fix).
        options.AddPolicy("waitlist", ctx => PerIpFixedWindow(ctx, "waitlist-min", 3, TimeSpan.FromMinutes(1)));

        // Payment webhooks — PER IP, generous so legitimate gateway retries are never dropped.
        options.AddPolicy("webhook", ctx => PerIpFixedWindow(ctx, "webhook-min", 60, TimeSpan.FromMinutes(1)));

        // Order initiation — burst cap: 5 per minute PER USER (falls back to IP for safety).
        // The per-IP sustained cap is added in the GlobalLimiter chain below, so both the
        // "many orders from one account" and "many accounts from one IP" shapes are covered.
        options.AddPolicy("orders", ctx =>
            RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: $"orders-min:{ClientUserOrIp(ctx)}",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    Window      = TimeSpan.FromMinutes(1),
                    PermitLimit = 5,
                    QueueLimit  = 0
                }));

        // ── Sustained per-hour caps (run on every request, scoped by path) ─────────
        // Chained so each limiter is evaluated independently; a request must pass all.
        // Paths that don't match return a no-op partition, leaving them untouched.
        options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
            // Contact — 10 requests per hour PER IP.
            PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                ctx.Request.Path.StartsWithSegments("/api/v1/contact")
                    ? PerIpFixedWindow(ctx, "contact-hour", 10, TimeSpan.FromHours(1))
                    : RateLimitPartition.GetNoLimiter("no-limit")),

            // Waitlist — 10 signups per hour PER IP.
            PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                ctx.Request.Path.StartsWithSegments("/api/v1/waitlist")
                    ? PerIpFixedWindow(ctx, "waitlist-hour", 10, TimeSpan.FromHours(1))
                    : RateLimitPartition.GetNoLimiter("no-limit")),

            // Orders — 20 initiations per hour PER USER.
            PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                ctx.Request.Path.StartsWithSegments("/api/v1/orders/initiate")
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey: $"orders-hour-user:{ClientUserOrIp(ctx)}",
                        factory: _ => new FixedWindowRateLimiterOptions
                        {
                            Window      = TimeSpan.FromHours(1),
                            PermitLimit = 20,
                            QueueLimit  = 0
                        })
                    : RateLimitPartition.GetNoLimiter("no-limit")),

            // Orders — 20 initiations per hour PER IP (catches many-accounts-one-IP abuse).
            PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                ctx.Request.Path.StartsWithSegments("/api/v1/orders/initiate")
                    ? PerIpFixedWindow(ctx, "orders-hour-ip", 20, TimeSpan.FromHours(1))
                    : RateLimitPartition.GetNoLimiter("no-limit")));
    });

    // ── CORS ─────────────────────────────────────────────────────────────────
    builder.Services.AddCors(options =>
    {
        options.AddPolicy("FemVedCors", policy =>
        {
            policy.WithOrigins(
                    builder.Configuration["APP_BASE_URL"] ?? "https://femved.com",
                    "https://femved.com",
                    "https://www.femved.com",
                    "http://localhost:3000",
                    "http://localhost:5173",
                    "https://femvedfrontend.netlify.app")
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        });
    });

    var app = builder.Build();

    // ── Auto-apply pending EF Core migrations on startup ─────────────────────
    try
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FemVed.Infrastructure.Persistence.AppDbContext>();
        db.Database.Migrate();
        Log.Information("Database migrations applied successfully");
    }
    catch (Exception ex)
    {
        Log.Warning(ex, "Auto-migration skipped — migrations may already be applied");
    }

    // ── Middleware Pipeline ───────────────────────────────────────────────────
    // 1. Correlation ID (first — all subsequent middleware can use it)
    app.UseMiddleware<CorrelationIdMiddleware>();

    // 2. Exception handling (wrap everything below so errors are formatted)
    app.UseMiddleware<ExceptionHandlingMiddleware>();

    // 3. Request logging
    app.UseMiddleware<RequestLoggingMiddleware>();

    // 4. Swagger
    // UI:   https://api.femved.com/           (root)
    // JSON: https://api.femved.com/swagger/v1/swagger.json
    //       https://api.femved.com/openapi.json  (alias for tooling)
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "FemVed API v1");
        c.RoutePrefix = string.Empty; // Swagger UI at root "/"
    });
    // Alias so tools that probe /openapi.json also work
    app.MapGet("/openapi.json", () => Results.Redirect("/swagger/v1/swagger.json"))
       .ExcludeFromDescription();

    // 5. Forwarded headers — reads X-Forwarded-For and X-Forwarded-Proto from
    // Railway's edge proxy so the app sees the correct client IP and scheme.
    app.UseForwardedHeaders(new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
    });

    // HTTPS redirect is only useful locally (where the app has an HTTPS port).
    // In production Railway terminates TLS at its edge and forwards plain HTTP
    // to the container — there is no HTTPS port for the app to redirect to,
    // which causes a "Failed to determine the https port" warning on every request.
    if (app.Environment.IsDevelopment())
    {
        app.UseHttpsRedirection();
    }

    // 6. CORS
    app.UseCors("FemVedCors");

    // 7. Authentication (before rate limiting so per-user rate partitions can read the
    //    authenticated user's id claim; authorization still runs after rate limiting).
    app.UseAuthentication();

    // 8. Rate limiting
    app.UseRateLimiter();

    // 9. Authorization
    app.UseAuthorization();

    // 9. Health check (outside rate limiter — always reachable by load balancer)
    app.MapHealthChecks("/health");

    // 11. Controllers
    app.MapControllers().RequireRateLimiting("global");

    Log.Information("FemVed API configured successfully");
    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "FemVed API terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}

// Needed for integration test WebApplicationFactory
/// <summary>Entry point partial class for WebApplicationFactory test access.</summary>
public partial class Program { }
