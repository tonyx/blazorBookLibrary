using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

using Microsoft.EntityFrameworkCore;
using blazorBookLibrary.Components;
using blazorBookLibrary.Components.Account;
using blazorBookLibrary.Data;
using BookLibrary.Shared.Services;
using BookLibrary.Services;
using blazorBookLibrary.Shared.Infrastructure.Services;

using static BookLibrary.Shared.Commons; 
using static BookLibrary.CleanServices.CleanUpServices;
using BookLibrary.CleanServices;
using BookLibrary.Server.SeedServices;

using blazorBookLibrary.Infrastructure.Services;
using BookLibrary.Server.CleanServices;
using Microsoft.FSharp.Core;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddHttpContextAccessor();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddHubOptions(options => options.MaximumReceiveMessageSize = 10 * 1024 * 1024)
    .AddInteractiveWebAssemblyComponents()
    .AddAuthenticationStateSerialization();

builder.Services.AddLocalization();
builder.Services.AddControllersWithViews()
    .AddJsonOptions(options => {
        var fsharpOptions = BookLibrary.Shared.Commons.jsonOptions;
        options.JsonSerializerOptions.PropertyNamingPolicy = fsharpOptions.PropertyNamingPolicy;
        options.JsonSerializerOptions.DefaultIgnoreCondition = fsharpOptions.DefaultIgnoreCondition;
        foreach (var converter in fsharpOptions.Converters)
        {
            options.JsonSerializerOptions.Converters.Add(converter);
        }
    })
    .AddDataAnnotationsLocalization(options => {
        options.DataAnnotationLocalizerProvider = (type, factory) =>
            factory.Create(typeof(blazorBookLibrary.Shared.Resources.SharedResources));
    });

builder.Services.AddSingleton<BookLibrary.Utils.SecretsReader>();

builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<IdentityRedirectManager>();
builder.Services.AddScoped<AuthenticationStateProvider, PersistingRevalidatingAuthenticationStateProvider>();
builder.Services.AddScoped<blazorBookLibrary.Client.Services.TenantStateService>();
builder.Services.AddScoped<blazorBookLibrary.Client.Services.AiRateLimitStateService>();
builder.Services.AddScoped<blazorBookLibrary.Client.Services.IUserLocationService, blazorBookLibrary.Client.Services.UserLocationService>();
builder.Services.AddScoped<blazorBookLibrary.Client.Services.ITechnicalInfoService, blazorBookLibrary.Services.ServerTechnicalInfoService>();
builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddGoogle(options =>
    {
        options.ClientId = builder.Configuration["Authentication:Google:ClientId"] ?? "PLACEHOLDER_GOOGLE_ID";
        options.ClientSecret = builder.Configuration["Authentication:Google:ClientSecret"] ?? "PLACEHOLDER_GOOGLE_SECRET";
    })
    // To re-enable Facebook authentication when the Facebook app is ready, uncomment the block below:
    
    .AddFacebook(options =>
    {
        options.AppId = builder.Configuration["Authentication:Facebook:AppId"] ?? "PLACEHOLDER_FACEBOOK_APP_ID";
        options.AppSecret = builder.Configuration["Authentication:Facebook:AppSecret"] ?? "PLACEHOLDER_FACEBOOK_APP_SECRET";
    })
    
    .AddIdentityCookies();


var usersDbConnection = "";
using (var scope = builder.Services.BuildServiceProvider().CreateScope())
{
    var secretsManager = scope.ServiceProvider.GetRequiredService<BookLibrary.Utils.SecretsReader>();
    usersDbConnection = secretsManager.GetAspUsersConnectionString();
}

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(usersDbConnection));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddSingleton<IMailBodyRetriever, MailBodyRetriever>();
builder.Services.AddSingleton<IInAppMessagesRetriever, InAppMessagesRetriever>();
builder.Services.AddSingleton<IMailResenderService, MailResenderService>();

builder.Services.AddSingleton<IMailNotificator, MailNotificator>();
builder.Services.AddSingleton<INotificationDispatcher, NotificationDispatcher>();

builder.Services.AddSingleton<ICookieService, ServerCookieService>();
builder.Services.AddSingleton<IUserTenantResolverService, UserTenantResolverService>();

builder.Services.AddSingleton<IAuthorService, AuthorService>();
builder.Services.AddSingleton<IEditorService, EditorService>();
builder.Services.AddSingleton<IReservationService, ReservationService>();
builder.Services.AddSingleton<ILoanService, LoanService>();
builder.Services.AddSingleton<IVectorDbService, VectorDbService>();
builder.Services.AddSingleton<IBookService, BookService>();
builder.Services.AddSingleton<IReviewService, ReviewService>();
builder.Services.AddSingleton<IBooksMetadataSearchService, GoogleBooksService>();
builder.Services.AddSingleton<ITextEmbeddingService, TextEmbeddingService>();
builder.Services.AddSingleton<ILibrarianChatService, LibrarianChatService>();

builder.Services.AddSingleton<IEmbeddingOrchestrationService, EmbeddingOrchestrationService>();

builder.Services.AddSingleton<IUserService, UserService>();
builder.Services.AddHttpClient<IAuthorsSearchService, AuthorsSearchService>(client =>
{
    client.DefaultRequestHeaders.Add("User-Agent", "BlazorBookLibrary/1.0");
});
builder.Services.AddSingleton<IDistributionPointService, DistributionPointService>();

builder.Services.AddSingleton<IAdminServices, AdminService>();
builder.Services.AddSingleton<ITenantService, TenantService>();
builder.Services.AddSingleton<ITenantApiKeyService, TenantApiKeyService>();
builder.Services.AddSingleton<ITenantCacheWarmupService, TenantCacheWarmupService>();
builder.Services.AddSingleton<INotificationService, NotificationService>();

builder.Services.AddTransient<CleanUpService>();
builder.Services.AddSingleton<AutoRecoveryAnomalyHandler>(sp =>
{
    var secretsReader = sp.GetRequiredService<BookLibrary.Utils.SecretsReader>();
    var connStr = secretsReader.GetBookLibraryConnectionString();
    var eventStore = new Sharpino.PgStorage.PgEventStore(connStr);
    var logger = sp.GetRequiredService<ILogger<AutoRecoveryAnomalyHandler>>();
    return new AutoRecoveryAnomalyHandler(eventStore, logger);
});
builder.Services.AddHttpClient();

builder.Services.AddScoped<RandomAuthorGeneratorService>();
builder.Services.AddScoped<RandomBooksGeneratorService>();

// Optional: Configure Passkey options for ASP.NET Core 10 Identity WebAuthn support
builder.Services.Configure<IdentityPasskeyOptions>(options =>
{
    // Configure WebAuthn options here if needed, for instance customizing the relying party or challenge
    // options.ServerDomain = "localhost"; // Example configuration
});

builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();
builder.Services.AddSingleton<IDetailsService, DetailsService>();
builder.Services.AddScoped<IDataExportService, DataExportService>();
builder.Services.AddScoped<ICatalogImportService, CatalogImportService>();
builder.Services.AddHostedService<MailResenderScheduler>();
builder.Services.AddHostedService<ExpiredReservationsRemovalScheduler>();

// Configure Rate Limiting for external paid AI services
var aiRateLimitingEnabled = builder.Configuration.GetValue<bool>("AiRateLimiting:Enabled", true);
var globalAiLimitPerMinute = builder.Configuration.GetValue<int>("AiRateLimiting:GlobalLimitPerMinute", 60);
var guestPermitLimit = builder.Configuration.GetValue<int>("AiRateLimiting:Guest:PermitLimit", 5);
var guestWindowMinutes = builder.Configuration.GetValue<int>("AiRateLimiting:Guest:WindowMinutes", 1);
var authPermitLimit = builder.Configuration.GetValue<int>("AiRateLimiting:Authenticated:PermitLimit", 20);
var authWindowMinutes = builder.Configuration.GetValue<int>("AiRateLimiting:Authenticated:WindowMinutes", 1);
var librarianPermitLimit = builder.Configuration.GetValue<int>("AiRateLimiting:Librarian:PermitLimit", 100);
var librarianWindowMinutes = builder.Configuration.GetValue<int>("AiRateLimiting:Librarian:WindowMinutes", 1);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.Headers.RetryAfter = "60";
        var isGuest = !(context.HttpContext.User.Identity?.IsAuthenticated ?? false);
        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            error = "Rate limit exceeded. Please wait a moment before trying again.",
            isGuest = isGuest,
            retryAfterSeconds = 60
        }, cancellationToken: token);
    };

    // Global rate limiter specifically for AI endpoints
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        if (!aiRateLimitingEnabled)
        {
            return RateLimitPartition.GetNoLimiter("global_disabled");
        }

        var path = httpContext.Request.Path;
        var isAiRequest = path.StartsWithSegments("/api/AIAssistant", StringComparison.OrdinalIgnoreCase)
                          || path.StartsWithSegments("/api/LibrarianChat", StringComparison.OrdinalIgnoreCase)
                          || path.StartsWithSegments("/api/TextEmbedding", StringComparison.OrdinalIgnoreCase);

        if (!isAiRequest)
        {
            return RateLimitPartition.GetNoLimiter("non_ai_request");
        }

        return RateLimitPartition.GetSlidingWindowLimiter("global_ai_ceiling", _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = globalAiLimitPerMinute,
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 4,
            QueueLimit = 0
        });
    });

    // Per-user / per-guest policy applied via [EnableRateLimiting("AiServicesPolicy")]
    options.AddPolicy("AiServicesPolicy", httpContext =>
    {
        if (!aiRateLimitingEnabled)
        {
            return RateLimitPartition.GetNoLimiter("ai_disabled");
        }

        // Tier 1: Librarian / Admin (High limit)
        if (httpContext.User.IsInRole("Admin") || httpContext.User.IsInRole("Librarian"))
        {
            var adminId = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                          ?? httpContext.User.Identity?.Name
                          ?? "admin_user";
            return RateLimitPartition.GetSlidingWindowLimiter($"ai_librarian_{adminId}", _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = librarianPermitLimit,
                Window = TimeSpan.FromMinutes(librarianWindowMinutes),
                SegmentsPerWindow = 4,
                QueueLimit = 0
            });
        }

        // Tier 2: Authenticated patron (by UserId)
        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            var userId = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                         ?? httpContext.User.Identity?.Name
                         ?? "auth_user";
            return RateLimitPartition.GetSlidingWindowLimiter($"ai_auth_{userId}", _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = authPermitLimit,
                Window = TimeSpan.FromMinutes(authWindowMinutes),
                SegmentsPerWindow = 4,
                QueueLimit = 0
            });
        }

        // Tier 3: Guest / Anonymous (by IP)
        var clientIp = httpContext.Request.Headers["CF-Connecting-IP"].FirstOrDefault()
                       ?? httpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()
                       ?? httpContext.Connection.RemoteIpAddress?.ToString()
                       ?? "guest_unknown";

        return RateLimitPartition.GetSlidingWindowLimiter($"ai_guest_{clientIp}", _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = guestPermitLimit,
            Window = TimeSpan.FromMinutes(guestWindowMinutes),
            SegmentsPerWindow = 2,
            QueueLimit = 0
        });
    });

    var catalogRateLimitPerMinute = builder.Configuration.GetValue<int>("Catalog:RateLimitPerMinute", 30);

    // Rate limiting for Catalog Ingestion API (API-Key or IP based, honoring Cloudflare CF-Connecting-IP)
    options.AddPolicy("CatalogIngestionPolicy", httpContext =>
    {
        // 1. API Key authentication header
        var apiKey = httpContext.Request.Headers["X-API-Key"].FirstOrDefault();
        if (!string.IsNullOrEmpty(apiKey))
        {
            return RateLimitPartition.GetSlidingWindowLimiter($"cat_key_{apiKey}", _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = catalogRateLimitPerMinute,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 4,
                QueueLimit = 0
            });
        }

        // 2. Authenticated user fallback
        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            var userId = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                         ?? httpContext.User.Identity?.Name
                         ?? "auth_user";
            return RateLimitPartition.GetSlidingWindowLimiter($"cat_user_{userId}", _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = catalogRateLimitPerMinute,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 4,
                QueueLimit = 0
            });
        }

        // 3. Guest / IP (honoring Cloudflare CF-Connecting-IP header)
        var clientIp = httpContext.Request.Headers["CF-Connecting-IP"].FirstOrDefault()
                       ?? httpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()
                       ?? httpContext.Connection.RemoteIpAddress?.ToString()
                       ?? "guest_unknown";

        return RateLimitPartition.GetSlidingWindowLimiter($"cat_guest_{clientIp}", _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(5, catalogRateLimitPerMinute / 3),
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 2,
            QueueLimit = 0
        });
    });
});

var app = builder.Build();

app.Use(async (context, next) =>
{
    // Legge la lista dei domini autorizzati dalle variabili d'ambiente di Azure
    // Se non trova nulla (es. in locale durante lo sviluppo), lascia passare per non bloccarti
    var allowedHostsConfig = builder.Configuration["Cloudflare:AllowedHosts"] ?? builder.Configuration["Cloudfare:AllowedHosts"];
    var originSecretConfig = builder.Configuration["Cloudflare:OriginSecret"] ?? builder.Configuration["Cloudfare:OriginSecret"];
    
    if (!string.IsNullOrEmpty(originSecretConfig))
    {
        var secretHeader = context.Request.Headers["X-Origin-Secret"].ToString();
        if (!string.Equals(secretHeader, originSecretConfig, StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsync("Direct access to origin disabled.");
            return;
        }
    }

    if (!string.IsNullOrEmpty(allowedHostsConfig))
    {
        var allowedHosts = allowedHostsConfig.Split(',', StringSplitOptions.TrimEntries);
        var currentHost = context.Request.Host.Host;

        if (!allowedHosts.Contains(currentHost, StringComparer.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync("Direct access to origin disabled.");
            return; 
        }
    }

    await next(context);
});


// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

var supportedCultures = new[] { "it-IT", "en-US", "en-GB", "en" };
var localizationOptions = new RequestLocalizationOptions()
    .SetDefaultCulture("it-IT")
    .AddSupportedCultures(supportedCultures)
    .AddSupportedUICultures(supportedCultures);

app.UseRequestLocalization(localizationOptions);

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.UseRateLimiter();

app.Use(async (context, next) =>
{
    if (context.Request.Path.Equals("/service-worker.js", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            return Task.CompletedTask;
        });
    }

    await next(context);
});

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(blazorBookLibrary.Client._Imports).Assembly);

app.MapControllers();
app.MapHub<BookLibrary.Hubs.LibraryHub>("/hubs/library");

// Add additional endpoints required by the Identity /Account Razor components.
app.MapAdditionalIdentityEndpoints();

// Seed Admin role to a specified user from appsettings if they exist
using (var scope = app.Services.CreateScope())
{
    var startupUserService = scope.ServiceProvider.GetRequiredService<BookLibrary.Shared.Services.IUserService>();

    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    var adminUsername = app.Configuration["AdminUsername"];
    if (!string.IsNullOrWhiteSpace(adminUsername))
    {
        var adminUser = await userManager.FindByEmailAsync(adminUsername) ?? await userManager.FindByNameAsync(adminUsername);
        if (adminUser != null)
        {
            if (!await userManager.IsInRoleAsync(adminUser, "Admin"))
            {
                await userManager.AddToRoleAsync(adminUser, "Admin");
            }
        }
    }

    // Synchronize ASP.NET Identity users with Sharpino Domain users
    if (app.Configuration.GetValue<bool>("SyncUsersOnStartup", false))
    {
        var userService = scope.ServiceProvider.GetRequiredService<BookLibrary.Shared.Services.IUserService>();
        var allIdentityUsers = await userManager.Users.ToListAsync();

        foreach (var identityUser in allIdentityUsers)
        {
            if (Guid.TryParse(identityUser.Id, out var userGuid))
            {
                var sharpinoUserId = BookLibrary.Shared.Commons.UserId.NewUserId(userGuid);
                var sharpinoUserResult = await userService.GetUserUnsafeAsync(sharpinoUserId, Microsoft.FSharp.Core.FSharpOption<System.Threading.CancellationToken>.None);

                if (sharpinoUserResult.IsError) // User not found in event store
                {
                    var newSharpinoUser = BookLibrary.Domain.User.New(sharpinoUserId);
                    var createResult = await userService.CreateUserAsync(UserContext.Anonymous, newSharpinoUser, Microsoft.FSharp.Core.FSharpOption<System.Threading.CancellationToken>.None);
                    
                    if (createResult.IsError)
                    {
                        Console.WriteLine($"[Sync] Failed to create Sharpino user for {identityUser.UserName}: {createResult.ErrorValue}");
                    }
                    else
                    {
                        Console.WriteLine($"[Sync] Created Sharpino user record for {identityUser.UserName}");
                    }
                }
            }
        }
    }
    if (app.Configuration.GetValue<bool>("UpdateUsersOnStartup", false))
    {
        var userService = scope.ServiceProvider.GetRequiredService<BookLibrary.Shared.Services.IUserService>();
        var allIdentityUsers = await userManager.Users.ToListAsync();

        foreach (var identityUser in allIdentityUsers)
        {
            if (Guid.TryParse(identityUser.Id, out var userGuid))
            {
                var sharpinoUserId = UserId.NewUserId(userGuid);
                // var sharpinoUserResult = await userService.GetUserAsync(UserContext.Anonymous, sharpinoUserId, FSharpOption<CancellationToken>.None);
                var sharpinoUserResult = await userService.GetUserUnsafeAsync(sharpinoUserId);
                
                if (sharpinoUserResult.IsOk)
                {
                    var sharpinoId = UserId.NewUserId(new Guid(identityUser.Id));
                    await userService.SetAppUserInfoUnsafeAsync(sharpinoId, UserMapping.toAppUserInfo(identityUser), FSharpOption<CancellationToken>.None);
                } 
                else
                {
                    Console.WriteLine($"201 - User not found: {identityUser.UserName}");
                }
            }
        }
    }

    // Invoke CleanUpService to force snapshots on startup if configured
    // CleanUpService cleanUpService = scope.ServiceProvider.GetRequiredService<BookLibrary.CleanServices.CleanUpServices.CleanUpService>();

    // Register AutoRecoveryAnomalyHandler in Sharpino to heal evolve failures on-the-fly
    var autoRecoveryHandler = scope.ServiceProvider.GetRequiredService<AutoRecoveryAnomalyHandler>();
    Sharpino.Core.setAnomalyHandler(autoRecoveryHandler);

    var cleanUpService = scope.ServiceProvider.GetRequiredService<CleanUpService>();
    FSharpResult<Unit, string> cleanupResult = await cleanUpService.ReSnapshotOnStartup();

    if (cleanupResult.IsError)
    {
        var cleanUpLogger = scope.ServiceProvider.GetRequiredService<ILogger<CleanUpService>>();
        cleanUpLogger.LogError("Snapshot cleanup service failed: {Error}", cleanupResult.ErrorValue);
    }
    if (app.Configuration.GetValue<bool>("TestDataSeedSetup:SeedRandomAuthors", false))
    {
        var randomAuthorGeneratorService = scope.ServiceProvider.GetRequiredService<RandomAuthorGeneratorService>();
        var result = await randomAuthorGeneratorService.SeedRandomAuthorsAccordingToThreshold();
        if (result.IsError)
        {
            var randomAuthorGeneratorLogger = scope.ServiceProvider.GetRequiredService<ILogger<RandomAuthorGeneratorService>>();
            randomAuthorGeneratorLogger.LogError("Random author generator service failed: {Error}", result.ErrorValue);
        }
    }
    if (app.Configuration.GetValue<bool>("TestDataSeedSetup:SeedRandomBooks", false))
    {
        var randomBookGeneratorService = scope.ServiceProvider.GetRequiredService<RandomBooksGeneratorService>();
        var result = await randomBookGeneratorService.SeedRandomBooksAccordingToThreshold();
        if (result.IsError)
        {
            var randomBookGeneratorLogger = scope.ServiceProvider.GetRequiredService<ILogger<RandomBooksGeneratorService>>();
            randomBookGeneratorLogger.LogError("Random book generator service failed: {Error}", result.ErrorValue);
        }
    }

    // only to setup the mail queue instance at startup if missing
    var mailResenderService = scope.ServiceProvider.GetRequiredService<IMailResenderService>();
    await mailResenderService.CreateInitialMailQueueInstanceAsync(Microsoft.FSharp.Core.FSharpOption<System.Threading.CancellationToken>.None);

    var firstAdmin = (await userManager.GetUsersInRoleAsync("Admin")).FirstOrDefault();
    if (firstAdmin != null)
    {
        var adminUserId = UserId.NewUserId(Guid.Parse(firstAdmin.Id));
        // var userServie = scope.ServiceProvider.GetRequiredService<IUserService>();
        var tenantService = scope.ServiceProvider.GetRequiredService<ITenantService>();
        var tenantResult = await tenantService.EnsureDefaultTenantExistsAsync(adminUserId);
        if (tenantResult.IsError)
        {
            Console.WriteLine($"[Startup] Failed to ensure default tenant: {tenantResult.ErrorValue}");
        }
        else
        {
            var warmupService = scope.ServiceProvider.GetRequiredService<BookLibrary.Shared.Services.ITenantCacheWarmupService>();
            await warmupService.WarmupTenantAsync(TenantId.Default, CancellationToken.None);
        }
    }
    else
    {
        Console.WriteLine($"[Startup] No admin user found");
    }
}

// Subscribe to Sharpino DetailsCache refreshes
Sharpino.Cache.DetailsCache.Instance.OnDetailsRefreshed += (sender, args) =>
{
    var (typeName, id) = args;
    using (var scope = app.Services.CreateScope())
    {
        var hubContext = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.SignalR.IHubContext<BookLibrary.Hubs.LibraryHub>>();
        if (typeName == "RefreshableTenantDetails")
        {
            hubContext.Clients.Group($"Tenant_{id}").SendAsync("TenantTagsChanged", id);
            hubContext.Clients.Group($"Tenant_{id}").SendAsync("TenantListChanged", id);
        }
        else if (typeName == "RefreshableLoanDetails")
        {
            hubContext.Clients.All.SendAsync("LoanListChanged", id);
            hubContext.Clients.All.SendAsync("LoanDetailsChanged", id);
        }
        else if (typeName == "RefreshableReservationDetails")
        {
            hubContext.Clients.All.SendAsync("ReservationListChanged", id);
            hubContext.Clients.All.SendAsync("ReservationDetailsChanged", id);
        }
        else if (typeName == "RefreshableBookDetails")
        {
            hubContext.Clients.Group($"Book_{id}").SendAsync("BookCatalogChanged", id);
            hubContext.Clients.Group($"Book_{id}").SendAsync("BookDetailsChanged", id);
        }
        else if (typeName == "RefreshableAuthorDetails")
        {
            hubContext.Clients.All.SendAsync("AuthorCatalogChanged", id);
            hubContext.Clients.All.SendAsync("AuthorDetailsChanged", id);
        }
        else if (typeName == "RefreshableReviewDetails")
        {
            hubContext.Clients.All.SendAsync("ReviewsListChanged", id);
            hubContext.Clients.All.SendAsync("ReviewDetailsChanged", id);
        }
    }
};

app.Run();

