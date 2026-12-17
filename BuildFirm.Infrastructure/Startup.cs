using BuildFirm.Application;
using BuildFirm.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BuildFirm.Infrastructure;

public static class Startup
{
    public static IServiceCollection AddBuildFirm(this IServiceCollection services, string database, TimeProvider? clock = null)
    {
        var path = Path.GetFullPath(database);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path, ForeignKeys = true, DefaultTimeout = 10, Pooling = false
        }.ToString();
        var journal = new RuntimeJournal(path + ".log");
        services.AddSingleton<IRuntimeJournal>(journal);
        services.AddLogging(builder => builder.AddProvider(journal).SetMinimumLevel(LogLevel.Information));
        services.AddDbContextFactory<FirmContext>((provider, options) => options.UseSqlite(connectionString)
            .UseLoggerFactory(provider.GetRequiredService<ILoggerFactory>())
            .ConfigureWarnings(w => w.Log(RelationalEventId.TransactionRolledBack, RelationalEventId.TransactionCommitted)));
        services.AddSingleton<IFirmStore, SqliteFirmStore>();
        services.AddSingleton(clock ?? TimeProvider.System);
        services.AddSingleton<OperationRunner>();
        services.AddSingleton<AuthService>();
        services.AddSingleton<DiagnosticsService>();
        services.AddSingleton<ProjectsService>();
        services.AddSingleton<ContractsService>();
        services.AddSingleton<EngineeringService>();
        services.AddSingleton<WarehouseService>();
        services.AddSingleton<FinanceService>();
        services.AddSingleton<AccountingService>();
        return services;
    }

    public static async Task InitializeAsync(IServiceProvider provider)
    {
        await using (var db = await provider.GetRequiredService<IDbContextFactory<FirmContext>>().CreateDbContextAsync())
            await db.Database.EnsureCreatedAsync();

        var clock = provider.GetRequiredService<TimeProvider>();
        await provider.GetRequiredService<IFirmStore>().WriteAsync(async db =>
        {
            if ((await db.ListAsync<ConstructionProject>(p => p.Code == "ОС-024")).Count > 0 ||
                (await db.ListAsync<UserAccount>()).Count > 0)
                return false;

            var customer = new Customer { Name = "ООО «Северный проект»" };
            var material = new Material { Name = "Цемент М500", Unit = "меш." };
            db.Add(customer);
            db.Add(material);
            foreach (var (login, role) in new (string, Role)[]
            {
                ("admin", Role.Administrator), ("contracts", Role.Contracts), ("pto", Role.Engineering),
                ("warehouse", Role.Warehouse), ("finance", Role.Finance), ("accounting", Role.Accounting)
            })
                db.Add(new UserAccount { Login = login, PasswordHash = Passwords.Hash("BuildFirm2026!"), Role = role });
            await db.SaveAsync();

            var date = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var project = new ConstructionProject
            {
                Code = "ОС-031", Name = "Складской комплекс «Маяк»", CustomerId = customer.Id,
                Address = "г. Примерск, Промышленная улица, 8", Start = date.AddDays(-30), End = date.AddYears(2),
                Status = ProjectStatus.Active, Estimate = 10_000_000, Budget = 15_000_000
            };
            db.Add(project);
            db.Add(new ConstructionProject
            {
                Code = "ОС-024", Name = "Бизнес-центр «Северный»", CustomerId = customer.Id,
                Address = "г. Примерск, Северный проспект, 24", Start = date.AddDays(-30), End = date.AddYears(2),
                Status = ProjectStatus.Active, Estimate = 130_000_000, Extras = 12_000_000, Budget = 160_000_000
            });
            var now = clock.GetUtcNow().UtcDateTime;
            var batch = new MaterialBatch { Code = "MAT-0001", MaterialId = material.Id, OnHand = 100, ReceivedUtc = now };
            db.Add(batch);
            await db.SaveAsync();
            db.Add(new StockMovement { Reference = "ПРИХОД-0001", BatchId = batch.Id, Quantity = 100, Kind = StockKind.Receipt, CreatedUtc = now });
            return true;
        });
        provider.GetRequiredService<ILoggerFactory>().CreateLogger("BuildFirm.Startup")
            .LogInformation("Database ready; startup {CorrelationId}", Guid.NewGuid().ToString("N"));
    }
}
