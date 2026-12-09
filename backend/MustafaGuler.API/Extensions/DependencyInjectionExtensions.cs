using System.Net.Http.Headers;
using MustafaGuler.Core.DTOs.Settings;
using MustafaGuler.Core.Interfaces;
using MustafaGuler.Core.Interfaces.Archives;
using MustafaGuler.Core.Interfaces.Archives.Providers;
using MustafaGuler.Repository.Repositories;
using MustafaGuler.Service.Services;
using MustafaGuler.Service.Services.Archives;
using MustafaGuler.Service.Services.Archives.Providers;
using MustafaGuler.Service.Services.Archives.Providers.Local;
using MustafaGuler.Service.BackgroundServices;


namespace MustafaGuler.API.Extensions
{
    public static class DependencyInjectionExtensions
    {
        // Encapsulates service registrations to keep Program.cs clean

        public static IServiceCollection AddApplicationServices(this IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration configuration)
        {
            services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));
            services.AddScoped<IUnitOfWork, UnitOfWork>();
            services.AddScoped<IUserRepository, UserRepository>();
            services.AddMemoryCache();


            services.AddScoped(typeof(IService<>), typeof(Service<>));
            services.AddScoped<IArticleService, ArticleService>();
            services.AddScoped<ICategoryService, CategoryService>();
            services.AddScoped<IImageService, ImageService>();
            services.AddScoped<IImageOptimizerService, ImageOptimizerService>();
            services.AddScoped<ITokenService, TokenService>();
            services.AddScoped<IAuthService, AuthService>();
            services.AddScoped<ISecurityService, SecurityService>();
            services.AddScoped<IAuthCookieService, AuthCookieService>();
            services.AddScoped<ICurrentUserService, CurrentUserService>();
            services.AddScoped<IMailService, MailManager>();
            services.AddScoped<IContactService, ContactService>();

            // Archives
            services.AddScoped<IMovieService, MovieService>();
            services.AddScoped<IBookService, BookService>();
            services.AddScoped<IQuoteService, QuoteService>();
            services.AddScoped<ITvSeriesService, TvSeriesService>();
            services.AddScoped<IAnimeService, AnimeService>();
            services.AddScoped<IGameService, GameService>();
            services.AddScoped<IMusicService, MusicService>();
            services.AddScoped<ITTRPGService, TTRPGService>();
            services.AddScoped<IArchivesStatsService, ArchivesStatsService>();
            services.AddScoped<IPublicActivityService, PublicActivityService>();
            services.AddScoped<IActivityService, ActivityService>();
            services.AddScoped<IMusicStatusService, MusicStatusService>();
            services.AddScoped<ISpotlightService, SpotlightService>();
            services.AddScoped<IMindmapService, MindmapService>();

            // Last Fm
            var lastFmSection = configuration.GetSection("LastFm");
            services.Configure<LastFmSettings>(lastFmSection);
            services.AddHttpClient<ILastFmService, LastFmService>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("MustafaGuler.Platform/1.0 (+https://mustafaguler.me)");
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            })
            // Last.fm credentials are in the query string, so log diagnostics in LastFmService.
            .RemoveAllLoggers();

            // Cache
            services.AddHttpClient<ICacheInvalidationService, CacheInvalidationService>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(5);
            });

            services.AddHttpClient("ImageDownloader", client =>
            {
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("MustafaGuler.Platform/1.0");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            });

            // Providers
            services.AddScoped<IProviderFactory, ProviderFactory>();

            services.AddScoped<IActivityProvider, LocalMovieProvider>();
            services.AddScoped<IActivityProvider, LocalBookProvider>();
            services.AddScoped<IActivityProvider, LocalTvSeriesProvider>();
            services.AddScoped<IActivityProvider, LocalMusicProvider>();
            services.AddScoped<IActivityProvider, LocalAnimeProvider>();
            services.AddScoped<IActivityProvider, LocalGameProvider>();
            services.AddScoped<IActivityProvider, LocalTTRPGProvider>();
            services.AddScoped<IActivityProvider, LocalQuoteProvider>();

            // Image warm-ups Service
            services.AddSingleton<ImageWarmupService>();
            services.AddSingleton<IImageWarmupService>(sp => sp.GetRequiredService<ImageWarmupService>());
            services.AddHostedService(sp => sp.GetRequiredService<ImageWarmupService>());
            services.AddHttpClient("ImageWarmup", client =>
            {
                client.Timeout = TimeSpan.FromSeconds(30);
            });

            // Background Services
            services.AddHostedService<DeletedImagesCleanupService>();

            // Last.fm moved user.getrecenttracks behind Pro (error 33), so music sync is off by default.
            // Set LastFm:Enabled=true with Last.fm Pro, or switch to a provider like ListenBrainz or Spotify.
            if (lastFmSection.GetValue<bool>(nameof(LastFmSettings.Enabled)))
            {
                services.AddHostedService<MusicSyncBackgroundService>();
            }

            // Email & Messaging Services:
            // Event-driven email delivery via Kafka (EmailQueueService + EmailWorkerService) is fully implemented,
            // but disabled by default to avoid unnecessary VPS RAM overhead (~528MB) at current traffic scale.
            // Set Kafka:BootstrapServers (e.g. "kafka:29092") to switch from direct SMTP delivery back to Kafka.
            var kafkaBootstrapServers = configuration["Kafka:BootstrapServers"];
            if (!string.IsNullOrWhiteSpace(kafkaBootstrapServers))
            {
                services.AddScoped<IEmailQueueService, EmailQueueService>();
                services.AddSingleton<IKafkaProducerService, KafkaProducerService>();
                services.AddHostedService<EmailWorkerService>();
            }
            else
            {
                services.AddScoped<IEmailQueueService, DirectEmailQueueService>();
            }

            return services;
        }
    }
}

