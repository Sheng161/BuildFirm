using BuildFirm.Application;
using BuildFirm.Domain;
using BuildFirm.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildFirm.Tests;

public sealed class FirmTests : IAsyncLifetime
{
    private readonly string directory = Directory.CreateTempSubdirectory("buildfirm-tests-").FullName;
    private readonly TestClock clock = new();
    private ServiceProvider services = null!;
    private IFirmStore Store => Get<IFirmStore>();
    private ContractsService Contracts => Get<ContractsService>();
    private EngineeringService Engineering => Get<EngineeringService>();
    private WarehouseService Warehouse => Get<WarehouseService>();
    private AccountingService Accounting => Get<AccountingService>();
    private FinanceService Finance => Get<FinanceService>();

    public async Task InitializeAsync()
    {
        services = new ServiceCollection().AddBuildFirm(Path.Combine(directory, "test.db"), clock).BuildServiceProvider();
        await Startup.InitializeAsync(services);
    }

    public async Task DisposeAsync()
    {
        await services.DisposeAsync();
        Directory.Delete(directory, recursive: true);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    public async Task Lr10_recalculates_using_stored_estimate_and_accepts_advance_boundaries(int advance)
    {
        var actor = await Login("contracts");
        var project = (await Get<ProjectsService>().ListAsync(actor, "ОС-024", ProjectStatus.Active)).Single();
        var id = await Contracts.CreateAsync(actor, new ContractInput(project.Id, "ЛР10-024", project.Start, project.End, 50_000, advance));
        var stored = await Store.ReadAsync(db => db.FindAsync<Contract>(id));
        Assert.NotNull(stored);
        Assert.Equal(137_000_000L, stored.Total);
        Assert.Equal(130_000_000L, stored.Estimate);
        Assert.Equal(12_000_000L, stored.Extras);
        Assert.Equal(project.CustomerId, stored.CustomerId);
        Assert.Equal(advance * 100, stored.AdvanceBasisPoints);
        Assert.Equal(ContractStatus.Draft, stored.Status);
    }

    [Fact]
    public async Task Contract_validates_amount_advance_and_unique_number_and_checks_role()
    {
        var actor = await Login("contracts");
        var accountant = await Login("accounting");
        var input = await Input("Д-УНИК");
        await Assert.ThrowsAsync<RuleException>(() => Contracts.CreateAsync(actor, input with { Advance = -0.01m }));
        await Assert.ThrowsAsync<RuleException>(() => Contracts.CreateAsync(actor, input with { Advance = 30.01m }));
        await Assert.ThrowsAsync<RuleException>(() => Contracts.CreateAsync(actor, input with { Discount = 100_000.01m }));
        await Assert.ThrowsAsync<RuleException>(() => Contracts.CreateAsync(actor, input with { Discount = 100_000m }));
        await Assert.ThrowsAsync<RuleException>(() => Contracts.CreateAsync(actor, input with { Discount = -0.01m }));
        await Assert.ThrowsAsync<RuleException>(() => Contracts.CreateAsync(accountant, input));
        await Contracts.CreateAsync(actor, input);
        await Assert.ThrowsAsync<RuleException>(() => Contracts.CreateAsync(actor, input with { Number = " д-уник " }));
        await Assert.ThrowsAsync<DbUpdateException>(() => Store.WriteAsync(async db =>
        {
            var original = Assert.Single(await db.ListAsync<Contract>());
            db.Add(new Contract { Number = original.Number, ProjectId = original.ProjectId, CustomerId = original.CustomerId });
            return true;
        }));
        Assert.Single(await Store.ReadAsync(db => db.ListAsync<Contract>()));
    }

    [Fact]
    public async Task Project_required_field_remains_unchanged_after_rejection()
    {
        var actor = await Login("contracts");
        var projects = Get<ProjectsService>();
        var item = Assert.Single(await projects.ListAsync(actor, "ОС-024"));
        var edit = new ProjectEdit(item.Code, "", item.CustomerId, item.Address, item.Start, item.End, item.Status);
        var error = await Assert.ThrowsAsync<RuleException>(() => projects.UpdateAsync(actor, item.Id, edit));
        Assert.Contains("Название", error.Message);
        Assert.Equal(item.Name, Assert.Single(await projects.ListAsync(actor, "ОС-024")).Name);
    }

    [Fact]
    public async Task Login_lockout_survives_correct_password_until_fifteen_minutes()
    {
        var auth = Get<AuthService>();
        var first = await Assert.ThrowsAsync<RuleException>(() => auth.LoginAsync("contracts", "invalid"));
        for (var index = 0; index < 4; index++)
            Assert.Equal(first.Message, (await Assert.ThrowsAsync<RuleException>(() => auth.LoginAsync("CONTRACTS", "invalid"))).Message);
        clock.UtcNow += TimeSpan.FromMinutes(14);
        Assert.Equal(first.Message, (await Assert.ThrowsAsync<RuleException>(() => Login("contracts"))).Message);
        clock.UtcNow += TimeSpan.FromMinutes(1);
        Assert.Equal(Role.Contracts, (await Login("contracts")).Role);
        var log = await Get<IRuntimeJournal>().ReadAsync();
        Assert.Contains("auth.locked", log);
        Assert.DoesNotContain("invalid", log);
        Assert.DoesNotContain("BuildFirm2026!", log);
    }

    [Fact]
    public async Task Budget_accepts_one_kopeck_and_exact_remaining_limit()
    {
        var actor = await Login("finance");
        var budget = (await Finance.BudgetsAsync(actor)).Single(b => b.Project.StartsWith("ОС-031"));
        await Assert.ThrowsAsync<RuleException>(() => Finance.RequestAsync(actor, budget.ProjectId, 0));
        await Assert.ThrowsAsync<RuleException>(() => Finance.RequestAsync(actor, budget.ProjectId, 0.001m));
        await Assert.ThrowsAsync<RuleException>(() => Finance.RequestAsync(actor, budget.ProjectId, budget.Limit + 0.01m));
        await Finance.RequestAsync(actor, budget.ProjectId, 0.01m);
        await Finance.RequestAsync(actor, budget.ProjectId, budget.Limit - 0.01m);
        Assert.Equal(0m, (await Finance.BudgetsAsync(actor)).Single(b => b.ProjectId == budget.ProjectId).Remaining);
        await Assert.ThrowsAsync<RuleException>(() => Finance.RequestAsync(actor, budget.ProjectId, 0.01m));
    }

    [Fact]
    public async Task Slots_reject_overlap_and_equal_now_but_allow_touching_boundaries()
    {
        var contract = await Approved();
        var actor = await Login("pto");
        var starts = clock.UtcNow.UtcDateTime.AddHours(1);
        var ends = starts.AddHours(1);
        var order = new WorkInput(contract, "Н-01", "Фундамент", starts, ends);
        await Assert.ThrowsAsync<RuleException>(() => Engineering.CreateAsync(actor, order with { StartsUtc = clock.UtcNow.UtcDateTime }));
        await Engineering.CreateAsync(actor, order);
        await Assert.ThrowsAsync<RuleException>(() => Engineering.CreateAsync(actor, order with { Number = "Н-02", StartsUtc = starts.AddMinutes(1) }));
        await Engineering.CreateAsync(actor, order with { Number = "Н-02", StartsUtc = ends, EndsUtc = ends.AddHours(1) });
        Assert.Equal(2, (await Engineering.ListAsync(actor)).Count);
    }

    [Fact]
    public async Task Stock_keeps_movements_and_balance_consistent_under_concurrent_last_unit()
    {
        var (_, order, _) = await NewWork();
        var actor = await Login("warehouse");
        var stock = await Warehouse.ListAsync(actor);
        var batch = Assert.Single(stock.Batches);
        await Assert.ThrowsAsync<RuleException>(() => Warehouse.IssueAsync(actor, batch.Id, order, 0, "X"));
        await Assert.ThrowsAsync<RuleException>(() => Warehouse.IssueAsync(actor, batch.Id, order, -1, "X"));
        await Assert.ThrowsAsync<RuleException>(() => Warehouse.IssueAsync(actor, batch.Id, order, 101, "X"));
        await Assert.ThrowsAsync<RuleException>(() => Warehouse.ReserveAsync(actor, batch.Id, 101, "X"));
        await Warehouse.IssueAsync(actor, batch.Id, order, 20, "СП-020");
        await Assert.ThrowsAsync<RuleException>(() => Warehouse.IssueAsync(actor, batch.Id, order, 20, "СП-020"));
        Assert.Equal(80, Assert.Single((await Warehouse.ListAsync(actor)).Batches).OnHand);
        var material = Assert.Single(stock.Materials);
        var single = await Warehouse.ReceiveAsync(actor, material.Id, "MAT-0002", 1, "ПР-2");
        var results = await Task.WhenAll(TryIssue("СП-1"), TryIssue("СП-2"));
        Assert.Single(results, r => r);
        var final = await Warehouse.ListAsync(actor);
        Assert.Equal(0, final.Batches.Single(b => b.Id == single).OnHand);
        Assert.Single(final.Movements, m => m.Batch == "MAT-0002" && m.Kind == StockKind.Issue);
        await Warehouse.ReserveAsync(actor, batch.Id, 80, "Р-080");
        await Assert.ThrowsAsync<RuleException>(() => Warehouse.ReserveAsync(actor, batch.Id, 1, "Р-001"));
        await Warehouse.IssueAsync(actor, batch.Id, order, 2, "СП-Р", useReserve: true);
        var remaining = (await Warehouse.ListAsync(actor)).Batches.Single(b => b.Id == batch.Id);
        Assert.Equal((78, 78, 0), (remaining.OnHand, remaining.Reserved, remaining.Available));

        async Task<bool> TryIssue(string reference)
        {
            try { await Warehouse.IssueAsync(actor, single, order, 1, reference); return true; }
            catch (RuleException) { return false; }
        }
    }

    [Fact]
    public async Task Failed_audit_insert_rolls_back_transfer_even_after_invoice_save()
    {
        var (contract, work, actor) = await NewWork();
        var act = await Engineering.CreateActAsync(actor, work, "А-01", 100_000);
        await Engineering.ApproveActAsync(actor, work, act);
        var factory = Get<IDbContextFactory<FirmContext>>();
        await using var context = await factory.CreateDbContextAsync();
        await context.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_transfer BEFORE INSERT ON AuditEntry
            WHEN NEW.Operation = 'act.transfer'
            BEGIN SELECT RAISE(ABORT, 'integration test failure'); END;
            """);

        await Assert.ThrowsAsync<DbUpdateException>(() => Engineering.TransferAsync(actor, work, act));
        Assert.Empty(await Store.ReadAsync(db => db.ListAsync<Invoice>()));
        Assert.Equal(ActStatus.Approved, (await Store.ReadAsync(db => db.FindAsync<AcceptanceAct>(act)))!.Status);
        Assert.Equal(ContractStatus.InProgress, (await Store.ReadAsync(db => db.FindAsync<Contract>(contract)))!.Status);
        Assert.Contains("Failed and rolled back act.transfer", await Get<IRuntimeJournal>().ReadAsync());
    }

    [Fact]
    public async Task End_to_end_persists_links_and_closes_only_after_full_payment()
    {
        var (contract, work, engineer) = await NewWork();
        var accountant = await Login("accounting");
        await Assert.ThrowsAsync<RuleException>(() => Engineering.CreateActAsync(engineer, work, "А-01", 100_000.01m));
        var act = await Engineering.CreateActAsync(engineer, work, "А-01", 100_000);
        await Assert.ThrowsAsync<RuleException>(() => Engineering.ApproveActAsync(accountant, work, act));
        await Assert.ThrowsAsync<RuleException>(() => Engineering.ApproveActAsync(engineer, work, act + 1));
        await Engineering.ApproveActAsync(engineer, work, act);
        await Assert.ThrowsAsync<RuleException>(() => Engineering.ApproveActAsync(engineer, work, act));
        var invoice = await Engineering.TransferAsync(engineer, work, act);
        Assert.Equal(invoice, await Engineering.TransferAsync(engineer, work, act));
        var draft = Assert.Single(await Accounting.ListAsync(accountant));
        Assert.Equal(("Д-031", "А-01", "Фундамент", 100_000m, InvoiceStatus.Draft),
            (draft.Contract, draft.Act, draft.Work, draft.Amount, draft.Status));
        await Accounting.IssueAsync(accountant, invoice);
        await Assert.ThrowsAsync<RuleException>(() => Accounting.RegisterAsync(accountant, invoice, "П-1", 40_000, null));
        await Accounting.RegisterAsync(accountant, invoice, "П-1", 40_000, PaymentMethod.BankTransfer);
        Assert.Equal(60_000m, Assert.Single(await Accounting.DebtsAsync(accountant)).Debt);
        Assert.Equal(ContractStatus.AwaitingPayment, (await Store.ReadAsync(db => db.FindAsync<Contract>(contract)))!.Status);
        await Assert.ThrowsAsync<RuleException>(() => Accounting.RegisterAsync(accountant, invoice, "П-1", 40_000, PaymentMethod.Cash));
        await Assert.ThrowsAsync<RuleException>(() => Accounting.RegisterAsync(accountant, invoice, "П-2", 60_000.01m, PaymentMethod.Cash));
        await Accounting.RegisterAsync(accountant, invoice, "П-2", 60_000, PaymentMethod.BankTransfer);
        await Startup.InitializeAsync(services);

        await Store.ReadAsync(async db =>
        {
            var c = (await db.FindAsync<Contract>(contract))!;
            var w = (await db.FindAsync<WorkOrder>(work))!;
            var a = (await db.FindAsync<AcceptanceAct>(act))!;
            var i = Assert.Single(await db.ListAsync<Invoice>());
            var payments = await db.ListAsync<Payment>();
            Assert.Equal(ContractStatus.Closed, c.Status);
            Assert.Equal((c.Id, c.ProjectId, WorkStatus.Accepted), (w.ContractId, w.ProjectId, w.Status));
            Assert.Equal((w.Id, c.Total, ActStatus.Transferred), (a.WorkOrderId, a.Amount, a.Status));
            Assert.Equal((invoice, a.Id, c.Id, a.Amount, InvoiceStatus.Paid), (i.Id, i.ActId, i.ContractId, i.Amount, i.Status));
            Assert.Equal(2, payments.Count);
            Assert.All(payments, p => Assert.Equal(i.Id, p.InvoiceId));
            Assert.Equal(i.Amount, payments.Sum(p => p.Amount));
            Assert.Equal(2, (await db.ListAsync<ConstructionProject>()).Count);
            return true;
        });
        Assert.Empty(await Accounting.DebtsAsync(accountant));
        var finance = await Login("finance");
        Assert.Equal(100_000m, (await Finance.BudgetsAsync(finance)).Single(b => b.Project.StartsWith("ОС-031")).Paid);
    }

    [Fact]
    public async Task Paying_one_accepted_act_cannot_close_a_partially_accepted_contract()
    {
        var (contract, work, engineer) = await NewWork();
        var accountant = await Login("accounting");
        var act = await Engineering.CreateActAsync(engineer, work, "А-01", 65_000);
        await Engineering.ApproveActAsync(engineer, work, act);
        var invoice = await Engineering.TransferAsync(engineer, work, act);
        await Accounting.IssueAsync(accountant, invoice);
        await Accounting.RegisterAsync(accountant, invoice, "П-1", 65_000, PaymentMethod.Cash);
        Assert.Equal(ContractStatus.AwaitingPayment, (await Store.ReadAsync(db => db.FindAsync<Contract>(contract)))!.Status);

        var start = clock.UtcNow.UtcDateTime.AddDays(1);
        var next = await Engineering.CreateAsync(engineer, new WorkInput(contract, "Н-02", "Кровля", start, start.AddHours(1)));
        await Assert.ThrowsAsync<RuleException>(() => Engineering.CreateActAsync(engineer, next, "А-02", 35_000.01m));
        var finalAct = await Engineering.CreateActAsync(engineer, next, "А-02", 35_000);
        await Engineering.ApproveActAsync(engineer, next, finalAct);
        var finalInvoice = await Engineering.TransferAsync(engineer, next, finalAct);
        await Accounting.IssueAsync(accountant, finalInvoice);
        await Accounting.RegisterAsync(accountant, finalInvoice, "П-2", 35_000, PaymentMethod.Cash);
        Assert.Equal(ContractStatus.Closed, (await Store.ReadAsync(db => db.FindAsync<Contract>(contract)))!.Status);
    }

    private T Get<T>() where T : notnull => services.GetRequiredService<T>();
    private Task<Actor> Login(string login) => Get<AuthService>().LoginAsync(login, "BuildFirm2026!");

    private async Task<ContractInput> Input(string number)
    {
        var project = await Store.ReadAsync(async db => Assert.Single(await db.ListAsync<ConstructionProject>(p => p.Code == "ОС-031")));
        return new ContractInput(project.Id, number, project.Start, project.End, 0, 0);
    }

    private async Task<int> Approved()
    {
        var actor = await Login("contracts");
        var id = await Contracts.CreateAsync(actor, await Input("Д-031"));
        await Contracts.ApproveAsync(actor, id);
        return id;
    }

    private async Task<(int Contract, int Work, Actor Actor)> NewWork()
    {
        var contract = await Approved();
        var actor = await Login("pto");
        var start = clock.UtcNow.UtcDateTime.AddHours(1);
        return (contract, await Engineering.CreateAsync(actor, new WorkInput(contract, "Н-01", "Фундамент", start, start.AddHours(1))), actor);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
