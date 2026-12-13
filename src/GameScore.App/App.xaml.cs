using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using GameScore.App.ViewModels;
using GameScore.Core.Interfaces;
using GameScore.Infrastructure.Data;
using GameScore.Infrastructure.ImportExport;
using GameScore.Infrastructure.Providers;
using GameScore.Infrastructure.Services;
using GameScore.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameScore.App;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        // Apply saved theme (Dark / Light) before creating MainWindow
        var settingsStore = _serviceProvider.GetRequiredService<JsonSettingsStore>();
        Helpers.ThemeManager.ApplyTheme(settingsStore.Load().Theme);

        var mainVm = _serviceProvider.GetRequiredService<MainViewModel>();
        var mainWindow = new MainWindow(mainVm);
        MainWindow = mainWindow;
        mainWindow.Show();

        // Let the window paint first frame instantaneously before loading DB off-thread
        await Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await mainVm.InitializeAsync();
            }
            catch (Exception ex)
            {
                Views.DarkMessageDialog.ShowError(mainWindow, "GameScore", $"初始化数据库失败：\n{ex.Message}");
            }
        }, DispatcherPriority.Loaded);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        var dbPath = AppPaths.GetDatabasePath();
        var dbOptions = new DbContextOptionsBuilder<GameScoreDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;

        services.AddSingleton(dbOptions);
        services.AddSingleton<IGameRepository, SqliteGameRepository>();
        services.AddSingleton<IExcelImporter, ZgnExcelImporter>();
        services.AddSingleton<JsonSettingsStore>();

        var sharedHttp = WindowsSystemAwareProxy.CreateConfiguredHttpClient(TimeSpan.FromSeconds(15));
        services.AddSingleton(sharedHttp);
        services.AddSingleton<CoverCacheService>();

        services.AddSingleton<IGameMetadataProvider>(sp =>
            new BangumiMetadataProvider(sp.GetRequiredService<HttpClient>()));
        services.AddSingleton<IGameMetadataProvider>(sp =>
        {
            var store = sp.GetRequiredService<JsonSettingsStore>();
            return new RawgMetadataProvider(sp.GetRequiredService<HttpClient>(), () => store.Load());
        });
        services.AddSingleton<IGameMetadataProvider>(sp =>
        {
            var store = sp.GetRequiredService<JsonSettingsStore>();
            return new IgdbMetadataProvider(sp.GetRequiredService<HttpClient>(), () => store.Load());
        });
        services.AddSingleton<IGameMetadataProvider>(sp =>
            new SteamStoreMetadataProvider(sp.GetRequiredService<HttpClient>()));

        services.AddSingleton<MetadataSearchCoordinator>();
        services.AddSingleton<SteamLibraryImportService>();
        services.AddSingleton<AiGameAuditService>(sp =>
        {
            var store = sp.GetRequiredService<JsonSettingsStore>();
            var aiHttp = WindowsSystemAwareProxy.CreateConfiguredHttpClient(Timeout.InfiniteTimeSpan);
            return new AiGameAuditService(aiHttp, () => store.Load());
        });
        services.AddSingleton<LibraryMetadataMatcher>(sp =>
        {
            var store = sp.GetRequiredService<JsonSettingsStore>();
            return new LibraryMetadataMatcher(
                sp.GetRequiredService<MetadataSearchCoordinator>(),
                sp.GetRequiredService<CoverCacheService>(),
                sp.GetRequiredService<AiGameAuditService>(),
                () => store.Load());
        });
        services.AddSingleton<MainViewModel>();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }
}
