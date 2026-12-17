using BuildFirm.Domain;
using static BuildFirm.Domain.Rules;

namespace BuildFirm.Application;

public sealed record WorkInput(int ContractId, string Number, string Description, DateTime StartsUtc, DateTime EndsUtc);
public sealed record MaterialUseDto(string Reference, string Batch, string Material, int Quantity);
public sealed record ActDto(int Id, string Number, DateTime Date, decimal Amount, ActStatus Status);
public sealed record WorkDto(int Id, string Number, string Project, string Contract, string Customer, string Description,
    DateTime StartsUtc, DateTime EndsUtc, DateTime? AcceptedUtc, WorkStatus Status, ActDto? Act, IReadOnlyList<MaterialUseDto> Materials);

public sealed class EngineeringService(OperationRunner runner)
{
    public Task<int> CreateAsync(Actor actor, WorkInput input) => runner.WriteAsync(actor, "work.create", async db =>
    {
        var number = Required(input.Number, "Номер наряда").ToUpperInvariant();
        var description = Required(input.Description, "Работы");
        var contract = await db.FindAsync<Contract>(input.ContractId) ?? throw new RuleException("Выберите согласованный договор.");
        Require(contract.Status is ContractStatus.Approved or ContractStatus.InProgress or ContractStatus.AwaitingPayment,
            "Наряд оформляется по согласованному договору.");
        Require(input.StartsUtc.Kind == DateTimeKind.Utc && input.EndsUtc.Kind == DateTimeKind.Utc &&
            input.StartsUtc > runner.Now && input.EndsUtc > input.StartsUtc,
            "Начало должно быть позже текущего времени, окончание — позже начала.");
        var project = await db.FindAsync<ConstructionProject>(contract.ProjectId);
        Require(project?.Status == ProjectStatus.Active, "Объект должен быть действующим.");
        Require((await db.ListAsync<WorkOrder>(w => w.Number == number)).Count == 0, "Наряд с таким номером уже существует.");
        Require((await db.ListAsync<WorkOrder>(w => w.ProjectId == contract.ProjectId && w.Status == WorkStatus.InProgress &&
            w.StartsUtc < input.EndsUtc && input.StartsUtc < w.EndsUtc)).Count == 0,
            "На объекте уже есть действующий наряд в этом интервале.");

        var accepted = await AcceptedAsync(db, contract.Id);
        Require(accepted < contract.Total, "Работы по договору уже приняты на всю сумму.");
        var order = new WorkOrder
        {
            Number = number, ContractId = contract.Id, ProjectId = contract.ProjectId, Description = description,
            StartsUtc = input.StartsUtc, EndsUtc = input.EndsUtc, Status = WorkStatus.InProgress
        };
        db.Add(order);
        contract.Status = ContractStatus.InProgress;
        await db.SaveAsync();
        return order.Id;
    }, Role.Engineering);

    public Task<int> CreateActAsync(Actor actor, int workId, string number, decimal amount) =>
        runner.WriteAsync(actor, "act.create", async db =>
        {
            var order = await db.FindAsync<WorkOrder>(workId) ?? throw new RuleException("Наряд не найден.");
            var cents = PositiveCents(amount);
            number = Required(number, "Номер акта").ToUpperInvariant();
            Require(order.Status == WorkStatus.InProgress, "Акт оформляется по наряду в работе.");
            Require((await db.ListAsync<AcceptanceAct>(a => a.Number == number && a.WorkOrderId != workId)).Count == 0,
                "Акт с таким номером уже существует.");
            await CheckLimitAsync(db, order, cents);
            var existing = (await db.ListAsync<AcceptanceAct>(a => a.WorkOrderId == workId)).SingleOrDefault();
            var act = existing ?? new AcceptanceAct { WorkOrderId = workId, CreatedUtc = runner.Now, Status = ActStatus.Draft };
            Require(act.Status == ActStatus.Draft, "В наряде уже есть утверждённый акт.");
            act.Number = number;
            act.Amount = cents;
            if (existing is null)
                db.Add(act);
            await db.SaveAsync();
            return act.Id;
        }, Role.Engineering);

    public Task ApproveActAsync(Actor actor, int workId, int actId) => runner.WriteAsync(actor, "act.approve", async db =>
    {
        var (work, act) = await GetActAsync(db, workId, actId);
        Require(act.Status == ActStatus.Draft && work.Status == WorkStatus.InProgress, "Утвердить можно только черновик акта.");
        var remaining = await CheckLimitAsync(db, work, act.Amount);
        if (act.Amount == remaining)
        {
            var others = await db.ListAsync<WorkOrder>(w => w.ContractId == work.ContractId && w.Id != work.Id && w.Status == WorkStatus.InProgress);
            Require(others.Count == 0, "Оставьте часть суммы договора для других незакрытых нарядов.");
        }
        act.Status = ActStatus.Approved;
        work.AcceptedUtc = runner.Now;
        work.Status = WorkStatus.Accepted;
        return true;
    }, Role.Engineering);

    public Task<int> TransferAsync(Actor actor, int workId, int actId) => runner.WriteAsync(actor, "act.transfer", async db =>
    {
        var (work, act) = await GetActAsync(db, workId, actId);
        var existing = (await db.ListAsync<Invoice>(i => i.ActId == act.Id)).SingleOrDefault();
        if (existing is not null)
            return existing.Id;
        Require(act.Status == ActStatus.Approved && work.Status == WorkStatus.Accepted, "Сначала утвердите акт.");
        var contract = await db.FindAsync<Contract>(work.ContractId) ?? throw new RuleException("Договор не найден.");
        Require(act.Amount > 0 && await AcceptedAsync(db, contract.Id) <= contract.Total,
            "Сумма принятых работ выходит за лимит договора.");
        var invoice = new Invoice
        {
            Number = $"СЧ-{act.Id:D4}", ActId = act.Id, ContractId = contract.Id,
            Amount = act.Amount, CreatedUtc = runner.Now, Status = InvoiceStatus.Draft
        };
        act.Status = ActStatus.Transferred;
        contract.Status = ContractStatus.AwaitingPayment;
        db.Add(invoice);
        await db.SaveAsync();
        return invoice.Id;
    }, Role.Engineering);

    public Task<List<WorkDto>> ListAsync(Actor actor) => runner.ReadAsync(actor, async db =>
    {
        var contracts = (await db.ListAsync<Contract>()).ToDictionary(c => c.Id);
        var customers = (await db.ListAsync<Customer>()).ToDictionary(c => c.Id, c => c.Name);
        var projects = (await db.ListAsync<ConstructionProject>()).ToDictionary(p => p.Id, p => p.Name);
        var acts = (await db.ListAsync<AcceptanceAct>()).ToDictionary(a => a.WorkOrderId);
        var batches = (await db.ListAsync<MaterialBatch>()).ToDictionary(b => b.Id);
        var materials = (await db.ListAsync<Material>()).ToDictionary(m => m.Id, m => m.Name);
        var uses = (await db.ListAsync<StockMovement>(m => m.WorkOrderId.HasValue && m.Kind == StockKind.Issue))
            .ToLookup(m => m.WorkOrderId!.Value);
        return (await db.ListAsync<WorkOrder>()).OrderByDescending(w => w.Id).Select(w =>
        {
            var c = contracts[w.ContractId];
            var act = acts.GetValueOrDefault(w.Id);
            return new WorkDto(w.Id, w.Number, projects[w.ProjectId], c.Number, customers[c.CustomerId], w.Description, w.StartsUtc, w.EndsUtc,
                w.AcceptedUtc, w.Status, act is null ? null : new ActDto(act.Id, act.Number, act.CreatedUtc, Rubles(act.Amount), act.Status),
                uses[w.Id].Select(m => new MaterialUseDto(m.Reference, batches[m.BatchId].Code, materials[batches[m.BatchId].MaterialId], m.Quantity)).ToList());
        }).ToList();
    }, Role.Engineering, Role.Warehouse, Role.Contracts);

    private static async Task<(WorkOrder, AcceptanceAct)> GetActAsync(IDataSession db, int workId, int actId)
    {
        var work = await db.FindAsync<WorkOrder>(workId) ?? throw new RuleException("Наряд не найден.");
        var act = await db.FindAsync<AcceptanceAct>(actId);
        if (act is null || act.WorkOrderId != work.Id)
            throw new RuleException("Акт не относится к выбранному наряду.");
        return (work, act);
    }

    private static async Task<long> CheckLimitAsync(IDataSession db, WorkOrder order, long amount)
    {
        var contract = await db.FindAsync<Contract>(order.ContractId) ?? throw new RuleException("Договор не найден.");
        var remaining = contract.Total - await AcceptedAsync(db, contract.Id);
        Require(amount > 0 && amount <= remaining, "Сумма акта должна быть положительной и укладываться в остаток договора.");
        return remaining;
    }

    internal static async Task<long> AcceptedAsync(IDataSession db, int contractId)
    {
        var orders = (await db.ListAsync<WorkOrder>(w => w.ContractId == contractId)).Select(w => w.Id).ToArray();
        return (await db.ListAsync<AcceptanceAct>(a => orders.Contains(a.WorkOrderId) && a.Status != ActStatus.Draft)).Sum(a => a.Amount);
    }
}
