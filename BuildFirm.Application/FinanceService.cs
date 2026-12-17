using BuildFirm.Domain;
using static BuildFirm.Domain.Rules;

namespace BuildFirm.Application;

public sealed record BudgetDto(int ProjectId, string Project, decimal Limit, decimal Used, decimal Remaining, decimal Paid);
public sealed record PaymentDto(string Reference, DateTime Date, decimal Amount, PaymentMethod Method);
public sealed record InvoiceDto(int Id, string Number, string Project, string Customer, string Contract, string Act, string Work,
    DateTime Date, DateTime? Issued, decimal Amount, decimal Debt, InvoiceStatus Status, List<PaymentDto> Payments);
public sealed record DebtDto(string Invoice, string Project, string Contract, decimal Amount, decimal Debt, DateTime? Issued, InvoiceStatus Status);

public sealed class FinanceService(OperationRunner runner)
{
    public Task RequestAsync(Actor actor, int projectId, decimal amount) => runner.WriteAsync(actor, "budget.request", async db =>
    {
        var cents = PositiveCents(amount);
        var project = await db.FindAsync<ConstructionProject>(projectId) ?? throw new RuleException("Выберите объект.");
        var used = (await db.ListAsync<BudgetRequest>(b => b.ProjectId == projectId)).Sum(b => b.Amount);
        Require(cents <= project.Budget - used, "Сумма превышает свободный лимит.");
        db.Add(new BudgetRequest { ProjectId = projectId, Amount = cents, CreatedUtc = runner.Now });
        return true;
    }, Role.Finance);

    public Task<List<BudgetDto>> BudgetsAsync(Actor actor) => runner.ReadAsync(actor, async db =>
    {
        var used = (await db.ListAsync<BudgetRequest>()).ToLookup(r => r.ProjectId);
        var projectsByContract = (await db.ListAsync<Contract>()).ToDictionary(c => c.Id, c => c.ProjectId);
        var projectsByInvoice = (await db.ListAsync<Invoice>()).ToDictionary(i => i.Id, i => projectsByContract[i.ContractId]);
        var paid = (await db.ListAsync<Payment>()).ToLookup(p => projectsByInvoice[p.InvoiceId]);
        return (await db.ListAsync<ConstructionProject>()).OrderBy(p => p.Code).Select(p =>
        {
            var sum = used[p.Id].Sum(r => r.Amount);
            return new BudgetDto(p.Id, $"{p.Code} — {p.Name}", Rubles(p.Budget), Rubles(sum), Rubles(p.Budget - sum), paid[p.Id].Sum(r => Rubles(r.Amount)));
        }).ToList();
    }, Role.Finance);
}

public sealed class AccountingService(OperationRunner runner)
{
    public Task IssueAsync(Actor actor, int invoiceId) => runner.WriteAsync(actor, "invoice.issue", async db =>
    {
        var invoice = await GetInvoiceAsync(db, invoiceId);
        Require(invoice.Status == InvoiceStatus.Draft, "Выставить можно только черновик счёта.");
        var act = await db.FindAsync<AcceptanceAct>(invoice.ActId);
        var work = act is null ? null : await db.FindAsync<WorkOrder>(act.WorkOrderId);
        Require(act?.Status == ActStatus.Transferred && work?.ContractId == invoice.ContractId &&
            act.Amount == invoice.Amount && invoice.Amount > 0, "Реквизиты счёта должны совпадать с переданным актом.");
        invoice.Status = InvoiceStatus.Issued;
        invoice.IssuedUtc = runner.Now;
        return true;
    }, Role.Accounting);

    public Task<int> RegisterAsync(Actor actor, int invoiceId, string reference, decimal amount, PaymentMethod? method) =>
        runner.WriteAsync(actor, "payment.register", async db =>
        {
            reference = Required(reference, "Идентификатор платежа").ToUpperInvariant();
            Require(method.HasValue && Enum.IsDefined(method.Value), "Укажите способ оплаты.");
            var cents = PositiveCents(amount);
            Require((await db.ListAsync<Payment>(p => p.Reference == reference)).Count == 0, "Платёж с таким идентификатором уже зарегистрирован.");
            var invoice = await GetInvoiceAsync(db, invoiceId);
            Require(invoice.Status is InvoiceStatus.Issued or InvoiceStatus.PartiallyPaid, "Для оплаты требуется выставленный счёт с задолженностью.");
            var paid = (await db.ListAsync<Payment>(p => p.InvoiceId == invoiceId)).Sum(p => p.Amount);
            Require(cents <= invoice.Amount - paid, "Сумма платежа превышает задолженность.");
            var payment = new Payment { InvoiceId = invoiceId, Reference = reference, Amount = cents, Method = method!.Value, CreatedUtc = runner.Now };
            db.Add(payment);
            invoice.Status = cents == invoice.Amount - paid ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
            await db.SaveAsync();

            if (invoice.Status == InvoiceStatus.Paid)
                await TryCloseAsync(db, invoice.ContractId);
            return payment.Id;
        }, Role.Accounting);

    public Task<List<InvoiceDto>> ListAsync(Actor actor) =>
        runner.ReadAsync(actor, GetDocumentsAsync, Role.Accounting);

    public Task<List<DebtDto>> DebtsAsync(Actor actor) => runner.ReadAsync(actor, async db =>
        (await GetDocumentsAsync(db)).Where(i => i.Issued.HasValue && i.Debt > 0)
            .Select(i => new DebtDto(i.Number, i.Project, i.Contract, i.Amount, i.Debt, i.Issued, i.Status)).ToList(),
        Role.Accounting, Role.Finance);

    private static async Task<Invoice> GetInvoiceAsync(IDataSession db, int id) =>
        await db.FindAsync<Invoice>(id) ?? throw new RuleException("Выберите счёт.");

    private static async Task TryCloseAsync(IDataSession db, int contractId)
    {
        var contract = await db.FindAsync<Contract>(contractId) ?? throw new RuleException("Договор не найден.");
        var invoices = await db.ListAsync<Invoice>(i => i.ContractId == contractId);
        var active = await db.ListAsync<WorkOrder>(w => w.ContractId == contractId && w.Status == WorkStatus.InProgress);
        if (active.Count == 0 && invoices.All(i => i.Status == InvoiceStatus.Paid) && invoices.Sum(i => i.Amount) == contract.Total &&
            await EngineeringService.AcceptedAsync(db, contractId) == contract.Total)
            contract.Status = ContractStatus.Closed;
    }

    private static async Task<List<InvoiceDto>> GetDocumentsAsync(IDataSession db)
    {
        var contracts = (await db.ListAsync<Contract>()).ToDictionary(c => c.Id);
        var acts = (await db.ListAsync<AcceptanceAct>()).ToDictionary(a => a.Id);
        var work = (await db.ListAsync<WorkOrder>()).ToDictionary(w => w.Id);
        var projects = (await db.ListAsync<ConstructionProject>()).ToDictionary(p => p.Id, p => p.Name);
        var customers = (await db.ListAsync<Customer>()).ToDictionary(c => c.Id, c => c.Name);
        var payments = (await db.ListAsync<Payment>()).ToLookup(p => p.InvoiceId);
        return (await db.ListAsync<Invoice>()).OrderByDescending(i => i.Id).Select(i =>
        {
            var contract = contracts[i.ContractId];
            var act = acts[i.ActId];
            var list = payments[i.Id].OrderBy(p => p.Id)
                .Select(p => new PaymentDto(p.Reference, p.CreatedUtc, Rubles(p.Amount), p.Method)).ToList();
            return new InvoiceDto(i.Id, i.Number, projects[contract.ProjectId], customers[contract.CustomerId], contract.Number, act.Number,
                work[act.WorkOrderId].Description, i.CreatedUtc, i.IssuedUtc, Rubles(i.Amount), Rubles(i.Amount - payments[i.Id].Sum(p => p.Amount)), i.Status, list);
        }).ToList();
    }
}
