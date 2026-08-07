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
    // Order: ValidationBehaviour → LoggingBehaviour → PerformanceBehaviour → Handler
    builder.Services.AddMediatR(cfg =>
    {
        cfg.RegisterServicesFromAssembly(typeof(FemVed.Application.Common.Behaviours.ValidationBehaviour<,>).Assembly);
        cfg.AddOpenBehavior(typeof(ValidationBehaviour<,>));
        cfg.AddOpenBehavior(typeof(LoggingBehaviour<,>));
        cfg.AddOpenBehavior(typeof(PerformanceBehaviour<,>));
    });

    // ── FluentValidation ─────────────────────────────────────────────────────
    builder.Services.AddValidatorsFromAssembly(typeof(FemVed.Application.Common.Behaviours.ValidationBehaviour<,>).Assembly);

    // ── Infrastructure (EF Core, Repositories, UoW) ──────────────────────────
    builder.Services.AddInfrastructure(builder.Configuration);

    // ── Rate Limiting (ASP.NET Core built-in) ────────────────────────────────
    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        // General API: 120 requests per minute per IP
        options.AddFixedWindowLimiter("global", limiterOptions =>
        {
            limiterOptions.Window      = TimeSpan.FromMinutes(1);
            limiterOptions.PermitLimit = 120;
            limiterOptions.QueueLimit  = 0;
        });

        // Auth endpoints: 10 requests per minute per IP (brute-force protection)
        options.AddFixedWindowLimiter("auth", limiterOptions =>
        {
            limiterOptions.Window      = TimeSpan.FromMinutes(1);
            limiterOptions.PermitLimit = 10;
            limiterOptions.QueueLimit  = 0;
        });

        // Contact form — burst cap: 1 request per minute PER IP.
        // Partitioned by client IP (the auth/global limiters above are single shared
        // buckets; this one is genuinely per-IP so one abuser can't starve everyone).
        options.AddPolicy("contact", httpContext =>
        {
            var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: $"contact-min:{ip}",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    Window      = TimeSpan.FromMinutes(1),
                    PermitLimit = 1,
                    QueueLimit  = 0
                });
        });

        // Contact form — sustained cap: 10 requests per hour PER IP.
        // The global limiter runs on EVERY request in addition to the endpoint policy,
        // so it stacks with the "contact" burst cap above. Scoped to the contact path
        // via a no-op partition everywhere else, leaving all other endpoints untouched.
        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        {
            if (!httpContext.Request.Path.StartsWithSegments("/api/v1/contact"))
            {
                return RateLimitPartition.GetNoLimiter("no-limit");
            }

            var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: $"contact-hour:{ip}",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    Window      = TimeSpan.FromHours(1),
                    PermitLimit = 10,
                    QueueLimit  = 0
                });
        });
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

    // 7. Rate limiting
    app.UseRateLimiter();

    // 8. Authentication & Authorization
    app.UseAuthentication();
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
