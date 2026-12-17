using Avalonia;
using BuildFirm.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace BuildFirm.Desktop;

internal static class Program
{
    internal static ServiceProvider Services { get; private set; } = null!;

    [STAThread]
    public static int Main(string[] args)
    {
        var path = Environment.GetEnvironmentVariable("BUILDFIRM_DB");
        if (string.IsNullOrWhiteSpace(path))
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuildFirm", "buildfirm.db");

        try
        {
            using var provider = new ServiceCollection().AddBuildFirm(path)
                .AddTransient<ViewModels.ShellViewModel>()
                .AddTransient<ViewModels.ProjectsViewModel>()
                .AddTransient<ViewModels.ContractsViewModel>()
                .AddTransient<ViewModels.EngineeringViewModel>()
                .AddTransient<ViewModels.WarehouseViewModel>()
                .AddTransient<ViewModels.FinanceViewModel>()
                .AddTransient<ViewModels.AccountingViewModel>()
                .AddTransient<ViewModels.ReportsViewModel>()
                .AddTransient<ViewModels.AdminViewModel>()
                .AddTransient<ViewModels.JournalViewModel>()
                .BuildServiceProvider();
            Services = provider;
            Startup.InitializeAsync(provider).GetAwaiter().GetResult();
            if (args is ["--check"])
            {
                Console.WriteLine($"SQLite готова: {Path.GetFullPath(path)}");
                return 0;
            }

            return AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace()
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"BuildFirm: {ex}");
            return 1;
        }
    }
}
