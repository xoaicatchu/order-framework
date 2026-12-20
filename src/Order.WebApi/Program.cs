using System.Text;
using System.Net;
using System.Threading.RateLimiting;
using JasperFx;
using JasperFx.CodeGeneration;
using JasperFx.CodeGeneration.Model;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Serilog;
using Wolverine;
using Wolverine.FluentValidation;
using WolverineApp.Application.Common.Interfaces;
using WolverineApp.Infrastructure.Auth;
using WolverineApp.Infrastructure.BackgroundServices;
using WolverineApp.Infrastructure.Persistence;
using WolverineApp.Infrastructure.Persistence.Interceptors;
using WolverineApp.Infrastructure.Persistence.Repositories;
using WolverineApp.Infrastructure.Health;
using WolverineApp.Infrastructure.Middleware;
using WolverineApp.Infrastructure.Caching;
using WolverineApp.Infrastructure.Identity;
using WolverineApp.Infrastructure.Messaging;
using WolverineApp.Application.Common.Reporting;
using WolverineApp.Infrastructure.Reporting;
using WolverineApp.Infrastructure.Reporting.TemplateStores;
using WolverineApp.Infrastructure.Reporting.Renderers;
using WolverineApp.Infrastructure.Options;
using WolverineApp.ServiceDefaults;
using WolverineApp.Infrastructure.Web;
using IdGen;
using Microsoft.AspNetCore.Mvc;
using WolverineApp.Application.Common.Models;

var builder = WebApplication.CreateBuilder(args);
var isCodegenCommand = DynamicCodeBuilder.WithinCodegenCommand;
builder.Services.AddOrderServiceDefaults();

builder.Services.AddOptions<DatabaseOptions>()
    .Bind(builder.Configuration.GetSection(DatabaseOptions.SectionName))
    .Validate(options => options.Provider.Equals("postgresql", StringComparison.OrdinalIgnoreCase)
                         || options.Provider.Equals("postgres", StringComparison.OrdinalIgnoreCase)
                         || options.Provider.Equals("sqlite", StringComparison.OrdinalIgnoreCase),
        "Database:Provider must be 'postgresql' or 'sqlite'.")
    .Validate(options => !options.RequireExternalMigration || !options.AutoMigrate,
        "Database:AutoMigrate must be false when Database:RequireExternalMigration is true.")
    .ValidateOnStart();
builder.Services.AddOptions<OutboxOptions>()
    .Bind(builder.Configuration.GetSection(OutboxOptions.SectionName))
    .Validate(options => options.MaxRetries is >= 1 and <= 100, "Outbox:MaxRetries must be between 1 and 100.")
    .ValidateOnStart();

Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .CreateLogger();

builder.Host.UseSerilog();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

    var configuredProxies = builder.Configuration
        .GetSection("ForwardedHeaders:KnownProxies")
        .Get<string[]>() ?? [];

    foreach (var proxy in configuredProxies)
    {
        if (IPAddress.TryParse(proxy, out var address))
        {
            options.KnownProxies.Add(address);
        }
    }
});

var jwtAuthority = builder.Configuration["Jwt:Authority"];
var jwtSecretKey = builder.Configuration["Jwt:SecretKey"];
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "EnterpriseDistributedCore";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "EnterpriseDistributedCoreClients";

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = builder.Configuration.GetValue("Jwt:RequireHttpsMetadata", true);
    options.SaveToken = false;

    if (!string.IsNullOrWhiteSpace(jwtAuthority))
    {
        options.Authority = jwtAuthority;
        options.Audience = jwtAudience;
    }
    else
    {
        if (!isCodegenCommand && !builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Test"))
        {
            // VNPT §6: production tokens are RS256 from the identity provider (Jwt:Authority). A shared HS256 key is dev/test only.
            throw new InvalidOperationException("Jwt:Authority is required outside Development/Test. Jwt:SecretKey (HS256) is not allowed.");
        }

        if (string.IsNullOrWhiteSpace(jwtSecretKey))
        {
            if (!isCodegenCommand)
            {
                throw new InvalidOperationException("Configure Jwt:Authority or provide Jwt:SecretKey through a secret manager.");
            }

            // Code generation does not start the application or validate tokens.
            jwtSecretKey = "codegen-only-secret-key-000000000000000000000000000000";
        }

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecretKey)),
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
    }

    options.Events = new JwtBearerEvents
    {
        // 401 is written by EnvelopeAuthorizationResultHandler in the standard envelope.
        OnChallenge = context =>
        {
            context.HandleResponse();
            return ApiEnvelopeWriter.WriteAsync(context.HttpContext, StatusCodes.Status401Unauthorized,
                "Thiếu hoặc sai access token.", "API-00401");
        }
    };
});

builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddSingleton<IAuthorizationPolicyProvider, DynamicPermissionPolicyProvider>();
// VNPT §6 fail-closed: every endpoint requires an authenticated user unless it is explicitly [AllowAnonymous].
builder.Services.AddAuthorization(options =>
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationMiddlewareResultHandler, WolverineApp.Api.EnvelopeAuthorizationResultHandler>();

// Snowflake generator for X-Transaction-Id (VNPT §3.3). Worker id 0..1023 from SNOWFLAKE_WORKER_ID.
var snowflakeWorkerId = int.TryParse(Environment.GetEnvironmentVariable("SNOWFLAKE_WORKER_ID"), out var parsedWorker) ? parsedWorker : 0;
builder.Services.AddSingleton<IIdGenerator<long>>(_ => new IdGenerator(
    snowflakeWorkerId,
    new IdGeneratorOptions(IdStructure.Default, new DefaultTimeSource(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero)))));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return new ValueTask(ApiEnvelopeWriter.WriteAsync(context.HttpContext, StatusCodes.Status429TooManyRequests,
            "Bạn gửi quá nhiều yêu cầu. Vui lòng thử lại sau.", "API-00429"));
    };
    // VNPT §3.8: limit per user (sub) when authenticated, per client IP otherwise.
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.User.FindFirst("sub")?.Value is { Length: > 0 } sub
                ? $"user:{sub}"
                : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 100,
                QueueLimit = 0,
                Window = TimeSpan.FromMinutes(1)
            }));
});

builder.Services.AddControllers(options => options.Filters.Add<WolverineApp.Api.ApiEnvelopeResultFilter>());
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    // Model binding errors (malformed JSON, wrong parameter type) use the VNPT envelope instead of ProblemDetails.
    options.InvalidModelStateResponseFactory = context =>
    {
        var fields = context.ModelState
            .Where(entry => entry.Value?.Errors.Count > 0)
            .Select(entry => new MessageField(entry.Key.TrimStart('$', '.'), "API-00400", "Giá trị không đúng định dạng."))
            .ToList();
        return new BadRequestObjectResult(ApiResponse<object>.Fail("Yêu cầu không đúng định dạng.", "API-00400", fields));
    };
});
builder.Services.AddCors(options =>
{
    options.AddPolicy("ConfiguredFrontend", policy =>
    {
        var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        if (origins.Length > 0)
        {
            policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod();
        }
    });
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "Enterprise Distributed Application Platform API", Version = "v1" });

    var securityScheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Description = "Enter JWT Bearer token: Bearer {token}",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    };

    c.AddSecurityDefinition("Bearer", securityScheme);
    c.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

Mapster.TypeAdapterConfig.GlobalSettings.Scan(System.Reflection.Assembly.GetExecutingAssembly());

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantProvider, TenantProvider>();
builder.Services.AddScoped<ITenantMembershipService, TenantMembershipService>();
builder.Services.AddScoped<ICurrentUserProvider, CurrentUserProvider>();

builder.Services.AddScoped<AuditableEntityInterceptor>();

builder.Services.AddDbContext<ApplicationDbContext>((sp, options) =>
{
    var interceptor = sp.GetRequiredService<AuditableEntityInterceptor>();
    var provider = builder.Configuration["Database:Provider"] ?? "postgresql";
    var connStr = builder.Configuration.GetConnectionString("DefaultConnection");

    if (provider.Equals("sqlite", StringComparison.OrdinalIgnoreCase))
    {
        if (builder.Environment.IsProduction())
        {
            throw new InvalidOperationException("SQLite is only supported for Development/Test. Configure PostgreSQL in Production.");
        }

        options.UseSqlite(string.IsNullOrWhiteSpace(connStr) ? "Data Source=orders.db" : connStr);
    }
    else
    {
        if (string.IsNullOrWhiteSpace(connStr) && !isCodegenCommand)
        {
            throw new InvalidOperationException("ConnectionStrings:DefaultConnection is required for PostgreSQL.");
        }

        options.UseNpgsql(connStr ?? "Host=localhost;Database=order_framework;Username=postgres;Password=postgres");
    }

    options.UseQueryTrackingBehavior(QueryTrackingBehavior.TrackAll)
           .AddInterceptors(interceptor);
});

builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
builder.Services.AddScoped<IIdempotencyService, IdempotencyService>();
builder.Services.AddSingleton<IOutboxSignal, OutboxSignal>();

var redisConnectionString = builder.Configuration.GetConnectionString("Redis");
var requireDistributedCache = builder.Configuration.GetValue("Cache:RequireDistributedCache", !builder.Environment.IsDevelopment());
if (requireDistributedCache && !isCodegenCommand && string.IsNullOrWhiteSpace(redisConnectionString))
{
    throw new InvalidOperationException("Configure ConnectionStrings:Redis for production distributed cache.");
}

if (!string.IsNullOrWhiteSpace(redisConnectionString))
{
    builder.Services.AddStackExchangeRedisCache(options =>
    {
        options.Configuration = redisConnectionString;
        options.InstanceName = "EDAP_";
    });
}

#pragma warning disable EXTEXP0018
builder.Services.AddHybridCache(options =>
{
    options.DefaultEntryOptions = new HybridCacheEntryOptions
    {
        Expiration = TimeSpan.FromMinutes(5),
        LocalCacheExpiration = TimeSpan.FromMinutes(2)
    };
});
#pragma warning restore EXTEXP0018

builder.Services.AddSingleton<ICacheService, HybridCacheService>();
builder.Services.AddHostedService<OutboxBackgroundProcessor>();

// Enterprise Template-Driven Reporting & Document Rendering Engine (Database-Backed Template Store)
builder.Services.AddScoped<IReportTemplateStore, WolverineApp.Infrastructure.Reporting.TemplateStores.DbReportTemplateStore>();
builder.Services.AddScoped<WolverineApp.Application.Common.Reporting.ISemanticDatasetService, WolverineApp.Infrastructure.Reporting.SemanticDatasetService>();
builder.Services.AddSingleton<WolverineApp.Application.Common.Reporting.IDocumentRenderer, WolverineApp.Infrastructure.Reporting.Renderers.QuestPdfDocumentRenderer>();
builder.Services.AddSingleton<WolverineApp.Application.Common.Reporting.IDocumentRenderer, WolverineApp.Infrastructure.Reporting.Renderers.HtmlDocumentRenderer>();
builder.Services.AddScoped<WolverineApp.Application.Common.Reporting.IReportEngine, WolverineApp.Infrastructure.Reporting.LiquidReportEngine>();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<ApplicationDbContext>(name: "database", tags: ["ready"])
    .AddCheck<OutboxHealthCheck>(name: "outbox", tags: ["ready"])
    .AddCheck<SystemMemoryHealthCheck>(name: "memory", tags: ["live", "ready"]);

builder.Host.UseWolverine(opts =>
{
    opts.Discovery.IncludeAssembly(typeof(WolverineApp.Application.Commands.Orders.CreateOrder.CreateOrderCommandHandler).Assembly);
    opts.ServiceLocationPolicy = ServiceLocationPolicy.AllowedButWarn;
    // Committed generated handlers live in Generated/WolverineHandlers (see docs/development/developer-guide.md);
    // without this, 'codegen write' writes a second copy to Internal/Generated and the Release publish fails (CS0101).
    opts.CodeGeneration.GeneratedCodeOutputPath = Path.Combine(builder.Environment.ContentRootPath, "Generated");
    opts.CodeGeneration.TypeLoadMode = builder.Environment.IsProduction()
        ? TypeLoadMode.Static
        : TypeLoadMode.Dynamic;
    opts.UseFluentValidation();
    opts.Policies.AddMiddleware(typeof(CacheInvalidationMiddleware));
});

var app = builder.Build();

if (!isCodegenCommand)
{
    using (var scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var databaseOptions = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<DatabaseOptions>>().Value;
        if (databaseOptions.AutoMigrate)
        {
            if (databaseOptions.Provider.Equals("sqlite", StringComparison.OrdinalIgnoreCase))
            {
                // SQLite is an isolated local/test database. It intentionally uses
                // EnsureCreated because production migrations are PostgreSQL-specific.
                await db.Database.EnsureCreatedAsync();
            }
            else
            {
                await db.Database.MigrateAsync();
            }
        }
        else if (databaseOptions.RequireExternalMigration)
        {
            Log.Information("Database automatic migration is disabled. Schema must be upgraded by the deployment migration job.");

            // VNPT §5.1 fail-closed: refuse to start when the schema is behind the code.
            var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
            if (pending.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Database schema is out of date ({pending.Count} pending migrations, first: {pending[0]}). Run the migration job before starting the API.");
            }
        }

        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await DbInitializer.SynchronizePermissionsAsync(
            unitOfWork,
            typeof(WolverineApp.Controllers.RolesController).Assembly,
            app.Logger);

        var explicitProvisioning = builder.Configuration.GetValue("Database:ProvisionDemoData", false);
        if (databaseOptions.SeedDemoData && (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Test") || explicitProvisioning))
        {
            await DbInitializer.SeedDevelopmentDataAsync(unitOfWork, app.Logger);
        }
    }
}

// Order is mandatory: transaction id first, then the single global exception handler (VNPT skill §12).
app.UseMiddleware<TransactionIdMiddleware>();
app.UseMiddleware<GlobalExceptionHandlerMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseForwardedHeaders();
// Empty-body 404/405/415 responses get the standard envelope (instead of ProblemDetails).
app.UseStatusCodePages(context =>
{
    var status = context.HttpContext.Response.StatusCode;
    var message = status switch
    {
        StatusCodes.Status404NotFound => "Không tìm thấy tài nguyên.",
        StatusCodes.Status405MethodNotAllowed => "Phương thức HTTP không được hỗ trợ.",
        StatusCodes.Status415UnsupportedMediaType => "Content-Type không được hỗ trợ.",
        _ => "Yêu cầu không hợp lệ."
    };
    return ApiEnvelopeWriter.WriteAsync(context.HttpContext, status, message);
});
app.UseCors("ConfiguredFrontend");
app.UseRateLimiter();

app.UseSerilogRequestLogging(opts =>
{
    opts.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
    opts.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        diagnosticContext.Set("ClientIp", httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        diagnosticContext.Set("TenantId", httpContext.User.FindFirst("tenant_id")?.Value ?? httpContext.User.FindFirst("tenant")?.Value ?? "anonymous");
        diagnosticContext.Set("UserId", httpContext.User.FindFirst("sub")?.Value ?? httpContext.User.Identity?.Name ?? "anonymous");
    };
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Enterprise Platform API v1");
        c.RoutePrefix = "swagger";
    });
}

if (builder.Configuration.GetValue("HttpsRedirection:Enabled", false))
{
    app.UseHttpsRedirection();
}
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<IdempotencyKeyMiddleware>();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live"),
    ResponseWriter = HealthCheckResponseWriter.WriteResponse
}).AllowAnonymous(); // public: liveness probe (no data)

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = HealthCheckResponseWriter.WriteResponse
}).AllowAnonymous(); // public: readiness probe (no data)

app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResponseWriter = HealthCheckResponseWriter.WriteResponse
});

app.MapControllers();

return await app.RunJasperFxCommands(args);
public partial class Program;
