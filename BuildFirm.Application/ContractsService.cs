using BuildFirm.Domain;
using static BuildFirm.Domain.Rules;

namespace BuildFirm.Application;

public sealed record ProjectDto(int Id, string Code, string Name, int CustomerId, string Customer, string Address,
    DateOnly Start, DateOnly End, ProjectStatus Status, decimal Estimate, decimal Extras);
public sealed record ProjectEdit(string Code, string Name, int CustomerId, string Address, DateOnly Start, DateOnly End, ProjectStatus Status);
public sealed record CustomerDto(int Id, string Name);
public sealed record ContractInput(int ProjectId, string Number, DateOnly Start, DateOnly End, decimal Discount, decimal Advance);
public sealed record ContractDto(int Id, string Number, int ProjectId, string Project, string Customer,
    DateOnly Start, DateOnly End, decimal Estimate, decimal Extras, decimal Discount, decimal Advance, decimal Total, ContractStatus Status);

public static class ContractCalculator
{
    public static decimal Calculate(decimal estimate, decimal extras, decimal discount)
    {
        PositiveCents(estimate);
        Cents(extras);
        Cents(discount);
        Require(discount <= estimate, "Скидка не может превышать базовую смету.");
        var total = estimate + extras - discount;
        PositiveCents(total);
        return total;
    }
}

public sealed class ProjectsService(OperationRunner runner)
{
    public Task<List<ProjectDto>> ListAsync(Actor actor, string? search = null, ProjectStatus? status = null) =>
        runner.ReadAsync(actor, async db =>
        {
            var customers = (await db.ListAsync<Customer>()).ToDictionary(c => c.Id, c => c.Name);
            var projects = await db.ListAsync<ConstructionProject>(p => !status.HasValue || p.Status == status);
            return projects.OrderBy(p => p.Code)
                .Where(p => string.IsNullOrWhiteSpace(search) ||
                    $"{p.Code} {p.Name} {customers[p.CustomerId]}".Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(p => new ProjectDto(p.Id, p.Code, p.Name, p.CustomerId, customers[p.CustomerId],
                    p.Address, p.Start, p.End, p.Status, Rubles(p.Estimate), Rubles(p.Extras))).ToList();
        });

    public Task<List<CustomerDto>> CustomersAsync(Actor actor) => runner.ReadAsync(actor, async db =>
        (await db.ListAsync<Customer>()).OrderBy(c => c.Name).Select(c => new CustomerDto(c.Id, c.Name)).ToList(), Role.Contracts);

    public Task UpdateAsync(Actor actor, int id, ProjectEdit edit) =>
        runner.WriteAsync(actor, "project.update", async db =>
        {
            var project = await db.FindAsync<ConstructionProject>(id) ?? throw new RuleException("Объект не найден.");
            var name = Required(edit.Name, "Название");
            var code = Required(edit.Code, "Код").ToUpperInvariant();
            var address = Required(edit.Address, "Адрес");
            Require(edit.Start <= edit.End, "Дата окончания должна быть не раньше начала.");
            Require(Enum.IsDefined(edit.Status), "Выберите статус объекта.");
            Require(await db.FindAsync<Customer>(edit.CustomerId) is not null, "Выберите заказчика.");
            Require((await db.ListAsync<ConstructionProject>(p => p.Code == code && p.Id != id)).Count == 0, "Код объекта уже используется.");
            (project.Code, project.Name, project.CustomerId, project.Address, project.Start, project.End, project.Status) =
                (code, name, edit.CustomerId, address, edit.Start, edit.End, edit.Status);
            return true;
        }, Role.Contracts);
}

public sealed class ContractsService(OperationRunner runner)
{
    public Task<int> CreateAsync(Actor actor, ContractInput input) =>
        runner.WriteAsync(actor, "contract.create", async db =>
        {
            var number = Required(input.Number, "Номер договора").ToUpperInvariant();
            var project = await db.FindAsync<ConstructionProject>(input.ProjectId);
            if (project is not { Status: ProjectStatus.Active })
                throw new RuleException("Выберите действующий объект.");
            Require(input.Start >= project.Start && input.End <= project.End && input.Start <= input.End,
                "Укажите сроки в пределах дат объекта.");
            Require(input.Advance is >= 0 and <= 30 && input.Advance * 100 == decimal.Truncate(input.Advance * 100),
                "Аванс должен быть от 0 до 30% с точностью до сотых.");
            var total = ContractCalculator.Calculate(Rubles(project.Estimate), Rubles(project.Extras), input.Discount);
            Require((await db.ListAsync<Contract>(c => c.Number == number)).Count == 0, "Договор с таким номером уже существует.");
            var contract = new Contract
            {
                Number = number, ProjectId = project.Id, CustomerId = project.CustomerId, Start = input.Start, End = input.End,
                Estimate = project.Estimate, Extras = project.Extras, Discount = Cents(input.Discount), Total = Cents(total),
                AdvanceBasisPoints = (int)(input.Advance * 100), Status = ContractStatus.Draft
            };
            db.Add(contract);
            await db.SaveAsync();
            return contract.Id;
        }, Role.Contracts);

    public Task ApproveAsync(Actor actor, int id) => runner.WriteAsync(actor, "contract.approve", async db =>
    {
        var contract = await db.FindAsync<Contract>(id) ?? throw new RuleException("Договор не найден.");
        Require(contract.Status == ContractStatus.Draft, "Согласовать можно только черновик.");
        Require((await db.FindAsync<ConstructionProject>(contract.ProjectId))?.Status == ProjectStatus.Active, "Объект должен быть действующим.");
        contract.Status = ContractStatus.Approved;
        return true;
    }, Role.Contracts);

    public Task<List<ContractDto>> ListAsync(Actor actor, string? search = null, ContractStatus? status = null) =>
        runner.ReadAsync(actor, async db =>
        {
            var projects = (await db.ListAsync<ConstructionProject>()).ToDictionary(p => p.Id, p => p.Name);
            var customers = (await db.ListAsync<Customer>()).ToDictionary(c => c.Id, c => c.Name);
            var contracts = await db.ListAsync<Contract>(c => !status.HasValue || c.Status == status);
            return contracts.OrderByDescending(c => c.Id)
                .Where(c => string.IsNullOrWhiteSpace(search) ||
                    $"{c.Number} {projects[c.ProjectId]} {customers[c.CustomerId]}".Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(c => new ContractDto(c.Id, c.Number, c.ProjectId, projects[c.ProjectId], customers[c.CustomerId],
                    c.Start, c.End, Rubles(c.Estimate), Rubles(c.Extras), Rubles(c.Discount), c.AdvanceBasisPoints / 100m,
                    Rubles(c.Total), c.Status)).ToList();
        });
}
