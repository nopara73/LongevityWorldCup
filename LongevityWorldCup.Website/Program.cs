using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Middleware;
using LongevityWorldCup.Website.Tools;
using SQLitePCL;
using System.Text.Json;
using LongevityWorldCup.Website.Jobs;
using Quartz;
using System.IO.Compression;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerUI;
using LongevityWorldCup.Website.Controllers;
using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using LongevityWorldCup.Website.Business.IndexNow;
using LongevityWorldCup.Website.ChatGpt;

namespace LongevityWorldCup.Website
{
    public class Program
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true }; // Cached options
        private static readonly JsonSerializerOptions HealthCheckJsonOptions = new(JsonSerializerDefaults.Web);
        private static readonly TimeSpan PublicPostRateLimitWindow = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan PublicAnalyticsPostRateLimitWindow = TimeSpan.FromMinutes(1);
        private const int PublicPostRateLimitPermitLimit = 120;
        private const int PublicAnalyticsPostRateLimitPermitLimit = 240;
        private const string PublicApiCorsPolicy = "AllowPublicApi";
        private const string SiteCorsPolicy = "AllowSpecificOrigin";
        private const string PublicApiPathPrefix = "/api/data";

        public static async Task Main(string[] args)
        {
            if (RecoveryBackupCommand.TryRun(args)) return;
            InitializeDefaultConfig(); // Ensure default config file is created

            var builder = WebApplication.CreateBuilder(args);
            // Trust the single loopback nginx hop for the public scheme and client IP.
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = 1;
            });
            var enableBrotliCompression = !builder.Environment.IsDevelopment();
            var enableScheduledJobs = builder.Configuration.GetValue("EnableScheduledJobs", !builder.Environment.IsDevelopment());
            var enableStartupBadgeRefresh = builder.Configuration.GetValue("EnableStartupBadgeRefresh", !builder.Environment.IsDevelopment());
            Batteries.Init();

            // Configure Kestrel to use settings from appsettings.json
            builder.WebHost.ConfigureKestrel((context, options) =>
            {
                var kestrelConfig = context.Configuration.GetSection("Kestrel");
                options.Configure(kestrelConfig);
            });

            // Add services to the container.
            builder.Services.AddControllersWithViews();
            builder.AddWorldCupPlugin();
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc("v1", new OpenApiInfo
                {
                    Title = "Longevity World Cup Public API",
                    Version = "v1",
                    Description = $"""
                        Public no-auth JSON endpoints for Longevity World Cup athlete, Event, field, biological aging clock calculation, and rank-preview data.

                        The documented endpoints are public data and biological aging clock calculation surfaces used by the website and external clients.

                        AI assistants can also connect to the read-only [MCP server]({PluginHost.Site}/plugin/support#mcp) at `{PluginHost.McpUrl}` over Streamable HTTP without an API key.

                        Access for every documented endpoint:

                        - **Auth: No.** No API key, OAuth, cookie, or other authentication is required.
                        - **HTTPS: Yes.** Use the production HTTPS server listed below.
                        - **CORS: Yes.** The production endpoints accept cross-origin browser requests from any origin without credentials.
                        """,
                    Contact = new OpenApiContact
                    {
                        Name = "Longevity World Cup",
                        Url = new Uri("https://longevityworldcup.com/")
                    }
                });
                options.CustomOperationIds(apiDescription =>
                    apiDescription.ActionDescriptor.RouteValues["action"] switch
                    {
                        "GetFlags" => "listFlags",
                        "GetDivisions" => "listDivisions",
                        "GetAthletes" => "listAthletes",
                        "CalculatePhenoAge" => "calculatePhenoAge",
                        "CalculateBortzAge" => "calculateBortzAge",
                        "GetHypotheticalRank" => "previewHypotheticalRank",
                        var action => action
                    });
                options.DocInclusionPredicate((_, apiDescription) =>
                    string.Equals(apiDescription.GroupName, "public-v1", StringComparison.Ordinal));
                options.IncludeXmlComments(typeof(Program).Assembly);
                options.OperationFilter<PublicDataSwaggerExamples>();
                options.SchemaFilter<PublicDataSchemaDescriptions>();
            });
            builder.Services.AddResponseCompression(options =>
            {
                options.EnableForHttps = true;
                options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(["text/markdown"]);
                options.Providers.Add<GzipCompressionProvider>();
                if (enableBrotliCompression)
                {
                    options.Providers.Add<BrotliCompressionProvider>();
                }
            });
            if (enableBrotliCompression)
            {
                builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
                {
                    options.Level = CompressionLevel.Fastest;
                });
            }
            builder.Services.Configure<GzipCompressionProviderOptions>(options =>
            {
                options.Level = CompressionLevel.Fastest;
            });

            builder.Services.AddHttpClient();
            builder.Services.AddMemoryCache();
            builder.Services
                .AddHealthChecks()
                .AddCheck<WebsiteHealthCheck>("website");
            builder.Services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                SubmissionLimits.Register(options);
                options.AddPolicy(WebPushTransport.RateLimitPolicy, context =>
                    !HttpMethods.IsPost(context.Request.Method) ? RateLimitPartition.GetNoLimiter("web-push-read") :
                    RateLimitPartition.GetFixedWindowLimiter(ClientIdentifier.From(context), _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                    }));
                options.AddPolicy(YouTubePreviewService.RateLimitPolicy, context =>
                    RateLimitPartition.GetFixedWindowLimiter(ClientIdentifier.From(context), _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                    }));
                // Result cards render from their link, so each client renders only a few a minute.
                options.AddPolicy(BioageResultOgImageService.RateLimitPolicy, context =>
                    RateLimitPartition.GetFixedWindowLimiter(ClientIdentifier.From(context), _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                    }));
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                {
                    if (!HttpMethods.IsPost(context.Request.Method))
                        return RateLimitPartition.GetNoLimiter("non-post");

                    var clientIdentifier = ClientIdentifier.From(context);
                    if (string.Equals(context.Request.Path.Value, "/api/site-statistics/event", StringComparison.OrdinalIgnoreCase))
                    {
                        return RateLimitPartition.GetFixedWindowLimiter(
                            $"analytics-post:{clientIdentifier}",
                            _ => new FixedWindowRateLimiterOptions
                            {
                                PermitLimit = PublicAnalyticsPostRateLimitPermitLimit,
                                Window = PublicAnalyticsPostRateLimitWindow,
                                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                                QueueLimit = 0,
                                AutoReplenishment = true
                            });
                    }

                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"post:{clientIdentifier}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = PublicPostRateLimitPermitLimit,
                            Window = PublicPostRateLimitWindow,
                            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                            QueueLimit = 0,
                            AutoReplenishment = true
                        });
                });
                options.OnRejected = (context, _) =>
                {
                    if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    {
                        context.HttpContext.Response.Headers.RetryAfter =
                            Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                    }

                    return ValueTask.CompletedTask;
                };
            });
            builder.Services.AddRequestTimeouts(options =>
            {
                options.AddPolicy(PublicRequestTimeoutPolicies.PublicWork, new RequestTimeoutPolicy
                {
                    Timeout = PublicRequestTimeoutPolicies.PublicWorkTimeout,
                    TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
                    WriteTimeoutResponse = static context =>
                    {
                        context.Response.ContentType = "application/json; charset=utf-8";
                        return context.Response.WriteAsync(
                            "{\"message\":\"The request took too long and was canceled.\"}",
                            CancellationToken.None);
                    }
                });
                options.AddPolicy(PublicRequestTimeoutPolicies.ApplicationSubmission, new RequestTimeoutPolicy
                {
                    Timeout = PublicRequestTimeoutPolicies.ApplicationSubmissionTimeout,
                    TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
                    WriteTimeoutResponse = static context =>
                    {
                        context.Response.ContentType = "application/json; charset=utf-8";
                        return context.Response.WriteAsync(
                            "{\"message\":\"The application submission took too long and was canceled.\"}",
                            CancellationToken.None);
                    }
                });
            });

            builder.Services.AddSingleton<AssetVersionProvider>();
            builder.Services.AddSingleton<DatabaseManager>();
            builder.Services.AddSingleton(sp => new RecoveryBackupService(
                sp.GetRequiredService<DatabaseManager>(),
                sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath,
                sp.GetRequiredService<IWebHostEnvironment>().WebRootPath ??
                    Path.Combine(sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath, "wwwroot"),
                sp.GetRequiredService<TimeProvider>()));
            builder.Services.AddSingleton<CrowdAgeGuessRateLimiter>();
            builder.Services.AddSingleton<NewsletterRateLimiter>();
            builder.Services.AddSingleton<AthleteDataCorrections>();
            builder.Services.AddSingleton(CompetitionRuling.MacLeod);
            builder.Services.AddSingleton<AthleteDataService>();
            builder.Services.AddSingleton<ProofPreviewService>();
            builder.Services.AddSingleton<IAthleteSnapshotProvider>(sp => sp.GetRequiredService<AthleteDataService>());
            builder.Services.AddSingleton<EventDataService>();
            builder.Services.AddHostedService(sp => sp.GetRequiredService<EventDataService>());
            builder.Services.AddSingleton<SeasonFinalizerService>();
            builder.Services.AddSingleton<BitcoinDataService>();
            builder.Services.AddSingleton<BadgeDataService>();
            builder.Services.AddSingleton<XImageService>();
            builder.Services.AddSingleton<AthleteCountMilestoneMemeService>();
            builder.Services.AddSingleton<CustomEventImageService>();
            builder.Services.AddSingleton<CustomEventLinkPreviewService>();
            builder.Services.AddSingleton<YouTubePreviewService>();
            builder.Services.AddHttpClient(nameof(YouTubePreviewService))
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
            builder.Services.AddSingleton<PageOgImageService>();
            builder.Services.AddSingleton<BioageResultOgImageService>();
            builder.Services.AddSingleton<HighlightCatalog>();
            builder.Services.AddSingleton<HighlightOgImageService>();
            builder.Services.AddSingleton<AthleteOgImageService>();
            builder.Services.AddSingleton<LeagueOgImageService>();
            builder.Services.AddSingleton<BadgeBurstOgImageService>();
            builder.Services.AddSingleton<LeaderboardFactsService>();
            builder.Services.AddSingleton<PublicStandingsService>();
            builder.Services.AddSingleton(sp => new ContentRevisionStore(Path.Combine(
                Path.GetDirectoryName(sp.GetRequiredService<DatabaseManager>().DbPath)!, "public-content-revisions.json")));
            builder.Services.AddSingleton<PublicContentFreshness>();
            builder.Services.AddHostedService(sp => sp.GetRequiredService<PublicContentFreshness>());
            builder.Services.AddSingleton<PageStructuredData>();
            builder.Services.AddSingleton<SitemapService>();
            builder.Services.Configure<IndexNowOptions>(builder.Configuration.GetSection("IndexNow"));
            builder.Services.AddSingleton(sp => new IndexNowStateStore(Path.Combine(
                Path.GetDirectoryName(sp.GetRequiredService<DatabaseManager>().DbPath)!, "indexnow-state.json")));
            builder.Services.AddSingleton<IndexNowPageContent>();
            builder.Services.AddSingleton<IndexNowContentSnapshot>();
            builder.Services.AddSingleton<IndexNowSubmitter>();
            builder.Services.AddHttpClient(nameof(IndexNowSubmitter), client => client.Timeout = TimeSpan.FromSeconds(20))
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
            builder.Services.AddHostedService<IndexNowWorker>();
            builder.Services.AddSingleton<SiteStatisticsService>();
            builder.Services.AddHostedService(sp => sp.GetRequiredService<SiteStatisticsService>());
            builder.Services.AddSingleton<ApplicationSubmissionRetryStore>();
            builder.Services.AddSingleton<SubmissionConfirmationStore>();
            builder.Services.AddSingleton<ISubmissionConfirmationSender, SmtpSubmissionConfirmationSender>();
            builder.Services.AddSingleton<SubmissionConfirmationDispatcher>();
            if (builder.Configuration.GetValue("EnableSubmissionConfirmations", builder.Environment.IsProduction()))
                builder.Services.AddHostedService<SubmissionConfirmationWorker>();

            var appConfig = await Config.LoadAsync();
            builder.Services.AddSingleton(appConfig);
            builder.Services.AddSingleton<ILoggerProvider>(_ => new DailyFileLoggerProvider());
            builder.Services.AddSingleton<ILoggerProvider>(_ => new SlackErrorLoggerProvider(appConfig.SlackErrorWebhookUrl));
            // Webhook paths, invoice IDs and profile hashes identify private requests.
            // Credentials and POST bodies must stay with the configured provider.
            static void ConfigurePrivateClient(IHttpClientBuilder client) =>
                client.RemoveAllLoggers().ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    ActivityHeadersPropagator = null
                });

            ConfigurePrivateClient(builder.Services.AddHttpClient<SlackWebhookClient>());
            builder.Services.AddSingleton<SlackEventService>();
            builder.Services.AddSingleton<XDevPreviewService>();
            ConfigurePrivateClient(builder.Services.AddHttpClient<XApiClient>());
            builder.Services.AddSingleton<XEventService>();
            ConfigurePrivateClient(builder.Services.AddHttpClient<ThreadsApiClient>());
            ConfigurePrivateClient(builder.Services.AddHttpClient<FacebookApiClient>());
            builder.Services.AddSingleton<ThreadsEventService>();
            builder.Services.AddSingleton<FacebookEventService>();
            ConfigurePrivateClient(builder.Services.AddHttpClient(nameof(MastodonApiClient),
                client => client.Timeout = TimeSpan.FromSeconds(30)));
            builder.Services.AddSingleton<MastodonApiClient>();
            ConfigurePrivateClient(builder.Services.AddHttpClient(nameof(BlueskyApiClient),
                client => client.Timeout = TimeSpan.FromSeconds(30)));
            builder.Services.AddSingleton<BlueskyApiClient>();
            builder.Services.AddSingleton<BlueskyAnnouncementService>();
            builder.Services.AddSingleton<SocialDeliveryStore>();
            ConfigurePrivateClient(builder.Services.AddHttpClient(nameof(WebPushTransport),
                client => client.Timeout = TimeSpan.FromSeconds(15)));
            builder.Services.AddSingleton<WebPushTransport>();
            builder.Services.AddSingleton<WebPushStore>();
            builder.Services.AddSingleton<WebPushAnnouncementService>();
            builder.Services.AddSingleton<MastodonAnnouncementService>();
            ConfigurePrivateClient(builder.Services.AddHttpClient(nameof(InstagramApiClient),
                client => client.Timeout = TimeSpan.FromSeconds(30)));
            builder.Services.AddSingleton<InstagramApiClient>();
            builder.Services.AddSingleton<InstagramPublishingStore>();
            builder.Services.AddSingleton<InstagramPublisher>();
            builder.Services.AddSingleton<InstagramImageService>();
            builder.Services.AddSingleton<InstagramAnnouncementImageService>();
            builder.Services.AddSingleton<InstagramAnnouncementService>();
            ConfigurePrivateClient(builder.Services.AddHttpClient(nameof(TelegramApiClient), client =>
            {
                client.BaseAddress = new Uri("https://api.telegram.org/");
                client.Timeout = TimeSpan.FromSeconds(20);
            }));
            builder.Services.AddSingleton<TelegramApiClient>();
            builder.Services.AddSingleton<TelegramAnnouncementService>();
            builder.Services.AddSingleton<INostrRelayTransport, NostrRelayTransport>();
            builder.Services.AddSingleton<NostrRelayClient>();
            builder.Services.AddSingleton<NostrAnnouncementService>();
            builder.Services.AddSingleton<RedditDeliveryStore>();
            builder.Services.AddSingleton<RedditAnnouncementService>();
            ConfigurePrivateClient(builder.Services.AddHttpClient(nameof(RedditIftttPublisher), client =>
            {
                client.BaseAddress = new Uri("https://maker.ifttt.com/");
                client.Timeout = TimeSpan.FromSeconds(20);
            }));
            builder.Services.AddSingleton<RedditIftttPublisher>();
            builder.Services.AddSingleton<XFillerPostLogService>();
            builder.Services.AddSingleton<ThreadsFillerPostLogService>();
            builder.Services.AddSingleton<FacebookFillerPostLogService>();
            builder.Services.AddSingleton<ILongevitymaxxingEmailSender, SmtpLongevitymaxxingEmailSender>();
            ConfigurePrivateClient(builder.Services.AddHttpClient(nameof(LongevitymaxxingChallengeService)));
            builder.Services.AddSingleton<LongevitymaxxingChallengeService>();
            ConfigurePrivateClient(builder.Services.AddHttpClient(nameof(BtcpayInvoiceClient)));
            builder.Services.AddSingleton<IBtcpayInvoiceClient, BtcpayInvoiceClient>();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton<ApplicationPaymentStore>();
            builder.Services.AddSingleton<IApplicationPaymentEmailSender, SmtpApplicationPaymentEmailSender>();
            builder.Services.AddSingleton<ApplicationPaymentReconciler>();
            if (builder.Configuration.GetValue("EnableApplicationPaymentReconciliation", builder.Environment.IsProduction()))
                builder.Services.AddHostedService<ApplicationPaymentWorker>();
            builder.Services.AddSingleton<IDiscountSignupReportEmailSender, SmtpDiscountSignupReportEmailSender>();
            builder.Services.AddSingleton<DiscountSignupReportService>();

            if (enableScheduledJobs)
            {
                builder.Services.AddQuartz(ScheduledJobs.Configure);
                builder.Services.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);
            }

            // Add CORS policies
            builder.Services.AddCors(options =>
            {
                options.AddPolicy(PublicApiCorsPolicy,
                    policy =>
                    {
                        policy.AllowAnyOrigin()
                              .AllowAnyHeader()
                              .AllowAnyMethod();
                    });
                options.AddPolicy(SiteCorsPolicy,
                    policy =>
                    {
                        policy.WithOrigins(
                            "https://www.longevityworldcup.com",
                            "http://lwc7tszawiykmkjoq4u2yxramezkwbdys2wxr2fmf6sdr6ug5t36ckqd.onion",
                            "https://lwc7tszawiykmkjoq4u2yxramezkwbdys2wxr2fmf6sdr6ug5t36ckqd.onion")
                               .AllowAnyHeader()
                               .AllowAnyMethod();
                    });
            });

            await RunWebsiteAsync(builder, enableStartupBadgeRefresh);
        }

        internal static async Task RunWebsiteAsync(WebApplicationBuilder builder, bool enableStartupBadgeRefresh)
        {
            // Roster and event initialization can fail before the host starts.
            // Own the app here so those failures also release watchers and SQLite.
            await using var app = builder.Build();

            var athleteDataService = app.Services.GetRequiredService<AthleteDataService>();
            var events = app.Services.GetRequiredService<EventDataService>();
            var (activeSlugs, archivedSlugs) = athleteDataService.GetRosterSlugs();
            var hiddenMissingAthleteEvents = events.CleanupEventsForMissingAthletes(activeSlugs, archivedSlugs);
            if (hiddenMissingAthleteEvents > 0)
            {
                app.Logger.LogInformation(
                    "Startup hid {EventCount} Event(s) referencing athletes missing from the leaderboard.",
                    hiddenMissingAthleteEvents);
            }

            foreach (var ruling in app.Services.GetServices<CompetitionRuling>())
                if (ruling.Disqualified.All(athlete => archivedSlugs.Contains(athlete.Slug)))
                    ruling.RecordOnWebsite(events);

            if (enableStartupBadgeRefresh)
            {
                app.Services.GetRequiredService<BadgeDataService>();
            }

            var lf = app.Services.GetRequiredService<ILoggerFactory>();
            EnvironmentHelpers.Log = lf.CreateLogger(nameof(EnvironmentHelpers));

            // Configure the HTTP request pipeline.
            app.UseForwardedHeaders();
            if (!app.Environment.IsDevelopment())
            {
                // Return an error directly. Re-executing a missing MVC route
                // replaces the original failure with the site's HTML 404.
                app.UseExceptionHandler(error => error.Run(context =>
                    Results.Problem(statusCode: StatusCodes.Status500InternalServerError).ExecuteAsync(context)));
                app.UseHsts();
            }

            app.UseMiddleware<BrowserSecurityHeadersMiddleware>();

            app.UseHttpsRedirection();
            app.UseResponseCompression();
            app.UseMiddleware<IndexNowKeyMiddleware>();
            app.UseRouting();

            // The documented public API is intentionally callable from any browser origin.
            static bool IsPublicApiRequest(HttpContext context) =>
                context.Request.Path.StartsWithSegments(PublicApiPathPrefix) ||
                context.Request.Path.Equals("/api/events", StringComparison.OrdinalIgnoreCase) ||
                context.Request.Path.Equals("/api/events/", StringComparison.OrdinalIgnoreCase) ||
                context.Request.Path.Equals("/.well-known/nostr.json", StringComparison.OrdinalIgnoreCase);

            app.UseWhen(
                IsPublicApiRequest,
                publicApi => publicApi.UseCors(PublicApiCorsPolicy));
            app.UseWhen(
                context => !IsPublicApiRequest(context),
                site => site.UseCors(SiteCorsPolicy));

            // Keep limiter rejections outside status-code re-execution so a
            // deliberate 429 cannot be transformed into the static 404 flow.
            app.UseMiddleware<SubmissionLimits>();
            app.UseRateLimiter();
            app.UseWorldCupPlugin();

            app.UseStatusCodePagesWithReExecute("/error/{0}.html");

            // Only 404 has an HTML error document. Do not turn a 405 (or any
            // other deliberate error status) into a missing error-template 404.
            app.Use(async (context, next) =>
            {
                try
                {
                    await next(context);
                }
                catch (BadHttpRequestException ex) when (!context.Response.HasStarted && ex.StatusCode is >= 400 and < 500)
                {
                    // The server can reject a body while MVC is reading it.
                    // Preserve the client error without echoing request details.
                    context.Response.Clear();
                    context.Response.StatusCode = ex.StatusCode;
                    context.Response.Headers.CacheControl = "no-store";
                }

                if (context.Response.StatusCode >= 400 && context.Response.StatusCode != StatusCodes.Status404NotFound
                    && context.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>() is { } statusCodePages)
                    statusCodePages.Enabled = false;
            });

            app.UseRequestTimeouts();
            app.UseMiddleware<ApplicationUploadLimitMiddleware>();

            app.UseMiddleware<CleanPathMiddleware>();

            app.UseMiddleware<PublicRouteMiddleware>();

            app.UseSwagger(options =>
            {
                options.PreSerializeFilters.Add((swaggerDocument, _) =>
                {
                    swaggerDocument.Security = [new OpenApiSecurityRequirement()];
                    swaggerDocument.Servers =
                    [
                        new OpenApiServer
                        {
                            Url = "https://longevityworldcup.com",
                            Description = "Production"
                        }
                    ];
                });
            });
            // The API docs are a site page: wwwroot/swagger/index.html carries the site's head,
            // header and footer and loads Swagger UI's bundle and generated index.js from here.
            app.UseWhen(
                context => context.Request.Path.Equals("/swagger/index.html", StringComparison.OrdinalIgnoreCase),
                apiDocs => apiDocs.UseMiddleware<HtmlInjectionMiddleware>());
            app.UseSwaggerUI(options =>
            {
                options.RoutePrefix = "swagger";
                options.SwaggerEndpoint("/swagger/v1/swagger.json", "Longevity World Cup Public API v1");
                options.DocExpansion(DocExpansion.List);
                options.DefaultModelExpandDepth(2);
                options.DefaultModelsExpandDepth(1);
                options.DefaultModelRendering(ModelRendering.Model);
                options.DisplayOperationId();
                options.DisplayRequestDuration();
                options.EnableDeepLinking();
                options.EnableFilter();
                options.EnableTryItOutByDefault();
                options.ShowCommonExtensions();
                options.ShowExtensions();
                options.SupportedSubmitMethods([SubmitMethod.Get, SubmitMethod.Post]);
                options.ConfigObject.PersistAuthorization = false;
                options.ConfigObject.ValidatorUrl = null;
            });

            app.UseMiddleware<EventBoardRedirectMiddleware>();

            // Register the custom HTML injection middleware
            app.UseMiddleware<HtmlInjectionMiddleware>();

            app.UseMiddleware<SitemapMiddleware>();

            // Register the tracking parameter stripper middleware
            app.UseMiddleware<TrackingParamStripperMiddleware>();

            // Enable default file serving (index.html) and static file serving
            app.UseDefaultFiles();  // Serve default files like index.html
            app.UseStaticFiles(new StaticFileOptions
            {
                OnPrepareResponse = ctx =>
                {
                    var request = ctx.Context.Request;
                    var hasVersion = request.Query.ContainsKey("v");
                    var path = request.Path.Value ?? "";
                    if (path == "/assets/media-kit/MediaKit.zip")
                        ctx.Context.Response.ContentType = "application/zip";
                    if (path == "/js/web-push-worker.js")
                    {
                        ctx.Context.Response.Headers["Service-Worker-Allowed"] = "/";
                        ctx.Context.Response.Headers.CacheControl = "no-cache";
                        return;
                    }
                    var isGeneratedOrAthleteImage = path.StartsWith("/athletes/", StringComparison.OrdinalIgnoreCase)
                        || path.StartsWith("/generated/", StringComparison.OrdinalIgnoreCase);

                    if (hasVersion)
                    {
                        ctx.Context.Response.Headers.CacheControl = "public,max-age=31536000,immutable";
                        ctx.Context.Response.Headers.Expires = DateTime.UtcNow.AddYears(1).ToString("R");
                    }
                    else if (isGeneratedOrAthleteImage)
                    {
                        ctx.Context.Response.Headers.CacheControl = "public,max-age=300,must-revalidate";
                        ctx.Context.Response.Headers.Expires = DateTime.UtcNow.AddMinutes(5).ToString("R");
                    }
                    else
                    {
                        ctx.Context.Response.Headers.CacheControl = "public,max-age=86400";
                        ctx.Context.Response.Headers.Expires = DateTime.UtcNow.AddDays(1).ToString("R");
                    }
                }
            });

            app.UseAuthorization();

            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Home}/{action=Index}/{id?}");

            app.MapHealthChecks("/health", new HealthCheckOptions
            {
                ResponseWriter = WriteHealthCheckResponse
            });

            if (app.Environment.IsDevelopment())
            {
                app.MapGet("/api/local-preview", (HttpContext context) =>
                {
                    var address = context.Connection.RemoteIpAddress;
                    if (address is null || !System.Net.IPAddress.IsLoopback(address))
                        return (IResult)Results.NotFound();
                    context.Response.Headers.CacheControl = "no-store";
                    return Results.Json(new
                    {
                        moduleVersionId = typeof(Program).Assembly.ManifestModule.ModuleVersionId,
                        contentRoot = Path.GetFullPath(app.Environment.ContentRootPath),
                        athleteRevision = athleteDataService.GetPreviewRevision(context.Request.Query["athlete"].ToString())
                    });
                }).ExcludeFromDescription();
            }

            await app.StartAsync();
            // Linked articles and artwork must be available when a platform fetches them.
            events.StartEventDispatch();
            await app.WaitForShutdownAsync();
        }

        private static Task WriteHealthCheckResponse(HttpContext context, HealthReport report)
        {
            context.Response.ContentType = "application/json; charset=utf-8";
            context.Response.Headers.CacheControl = "no-store";

            var response = new
            {
                status = report.Status.ToString(),
                checks = report.Entries.Select(entry => new
                {
                    name = entry.Key,
                    status = entry.Value.Status.ToString(),
                    description = entry.Value.Description,
                    durationMilliseconds = entry.Value.Duration.TotalMilliseconds,
                    data = entry.Value.Data
                })
            };

            return JsonSerializer.SerializeAsync(context.Response.Body, response, HealthCheckJsonOptions);
        }

        internal static void InitializeDefaultConfig(string configFilePath = "config.json")
        {
            // Check if the config file already exists
            if (File.Exists(configFilePath))
                return;

            // Create default configuration
            var defaultConfig = new
            {
                EmailFrom = "hi@longevityworldcup.com",
                EmailTo = "longevityworldcup@gmail.com",
                SmtpServer = "smtp.resend.com",
                SmtpPort = 587,
                SmtpUser = "resend",
                SmtpPassword = "",
                SlackWebhookUrl = "",
                SlackErrorWebhookUrl = "",
                DonationBitcoinAddress = "",
                BTCPayBaseUrl = "https://pay.longevityworldcup.com/",
                BTCPayStoreId = "HdMuY1SVeGgWomYAphnMQfnfhigQUcpSCmpbMegrVLNg",
                BTCPayGreenfieldApiKey = "",
                ThreadsAppId = "",
                ThreadsAppSecret = "",
                ThreadsAccessToken = "",
                ThreadsAccessTokenExpiresAtUtc = "",
                ThreadsAccessTokenLastRefreshAttemptAtUtc = "",
                FacebookAppId = "",
                FacebookAppSecret = "",
                FacebookPageId = "",
                FacebookUserAccessToken = "",
                FacebookPageAccessToken = "",
                BlueskyServiceUrl = "https://bsky.social",
                BlueskyIdentifier = "",
                BlueskyAppPassword = "",
                WebPushVapidSubject = "",
                WebPushVapidPublicKey = "",
                WebPushVapidPrivateKey = "",
                MastodonServerUrl = "https://mastodon.social",
                MastodonAccountId = "",
                MastodonAccessToken = "",
                NostrPrivateKeyHex = "",
                NostrPublicKeyHex = "",
                NostrRelayUrls = new[] { "wss://relay.damus.io", "wss://relay.primal.net", "wss://nostr.mom" },
                RedditEnabled = false,
                CustomEventDesignerSecretHash = "",
                LongevitymaxxingChallenge = new LongevitymaxxingChallengeConfig()
            };

            // Serialize to JSON and atomically publish it so parallel test hosts do not see a partial file.
            string configDirectory = Path.GetDirectoryName(Path.GetFullPath(configFilePath))
                ?? Directory.GetCurrentDirectory();
            string tempConfigFilePath = Path.Combine(
                configDirectory,
                $"config.{Guid.NewGuid():N}.tmp");

            try
            {
                using (var output = PrivateFiles.CreateNew(tempConfigFilePath))
                    JsonSerializer.Serialize(output, defaultConfig, JsonOptions);
                File.Move(tempConfigFilePath, configFilePath);
            }
            catch (IOException) when (File.Exists(configFilePath))
            {
                // Another startup path created the config first.
            }
            finally
            {
                if (File.Exists(tempConfigFilePath))
                    File.Delete(tempConfigFilePath);
            }
        }
    }
}
