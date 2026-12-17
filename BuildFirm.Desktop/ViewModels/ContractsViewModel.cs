using BuildFirm.Application;
using BuildFirm.Domain;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace BuildFirm.Desktop.ViewModels;

public sealed partial class ContractsViewModel(ContractsService service, ProjectsService projects, ILogger<ContractsViewModel> logger)
    : ScreenViewModel(logger), IWorkspace
{
    private Actor actor = null!;
    public List<Choice<ContractStatus?>> Filters { get; } =
        [new(null, "Все статусы"), .. Display.Choices<ContractStatus>().Select(c => new Choice<ContractStatus?>(c.Value, c.Label))];
    [ObservableProperty] private Choice<ContractStatus?>? filter;
    [ObservableProperty] private string search = "";
    [ObservableProperty] private List<Choice<ContractDto>> rows = [];
    [ObservableProperty] private Choice<ContractDto>? selected;
    [ObservableProperty] private List<Choice<ProjectDto>> activeProjects = [];
    [ObservableProperty] private Choice<ProjectDto>? project;
    [ObservableProperty] private string number = "";
    [ObservableProperty] private string starts = "";
    [ObservableProperty] private string ends = "";
    [ObservableProperty] private string discount = "0";
    [ObservableProperty] private string advance = "0";
    [ObservableProperty] private string customer = "";
    [ObservableProperty] private string estimate = "—";
    [ObservableProperty] private string extras = "—";
    [ObservableProperty] private string total = "—";
    [ObservableProperty] private string previewError = "";
    [ObservableProperty] private bool creating;
    [ObservableProperty] private bool hasContract;
    [ObservableProperty] private bool canApprove;
    [ObservableProperty] private string document = "";
    public bool CanCreate => actor.Role == Role.Contracts;

    public async Task OpenAsync(Actor user)
    {
        actor = user;
        Filter = Filters[0];
        await RefreshAsync(null);
    }

    [RelayCommand]
    private Task FindAsync() => PerformAsync(() => RefreshAsync(Selected?.Value.Id));

    private async Task RefreshAsync(int? id)
    {
        Rows = (await service.ListAsync(actor, Search, Filter?.Value))
            .Select(c => new Choice<ContractDto>(c, $"{c.Number}   ·   {Display.Label(c.Status)}")).ToList();
        Selected = Rows.FirstOrDefault(c => c.Value.Id == id);
        UpdateDocument();
    }

    partial void OnSelectedChanged(Choice<ContractDto>? value)
    {
        Error = Notice = "";
        UpdateDocument();
    }

    private void UpdateDocument()
    {
        var contract = Selected?.Value;
        HasContract = contract is not null;
        CanApprove = CanCreate && contract?.Status == ContractStatus.Draft;
        Document = contract is null ? "" : string.Join(Environment.NewLine,
            $"Договор № {contract.Number}", contract.Project, contract.Customer,
            $"Сроки     {Display.Date(contract.Start)} — {Display.Date(contract.End)}",
            $"Смета     {Display.Money(contract.Estimate)}",
            $"Допработы     {Display.Money(contract.Extras)}",
            $"Скидка     {Display.Money(contract.Discount)}",
            $"Аванс     {contract.Advance:G29} %",
            $"Итого     {Display.Money(contract.Total)}",
            $"Статус     {Display.Label(contract.Status)}");
    }

    [RelayCommand]
    private Task NewAsync() => PerformAsync(async () =>
    {
        if (!CanCreate)
            return;
        ActiveProjects = (await projects.ListAsync(actor, status: ProjectStatus.Active))
            .Select(p => new Choice<ProjectDto>(p, $"{p.Code} — {p.Name}")).ToList();
        Project = null;
        Number = Starts = Ends = Customer = "";
        Estimate = Extras = "—";
        Discount = Advance = "0";
        Preview();
        Creating = true;
    });

    partial void OnProjectChanged(Choice<ProjectDto>? value)
    {
        if (value is not null)
        {
            var p = value.Value;
            (Customer, Starts, Ends) = (p.Customer, Display.Date(p.Start), Display.Date(p.End));
            (Estimate, Extras) = (Display.Money(p.Estimate), Display.Money(p.Extras));
        }
        else
        {
            Customer = Starts = Ends = "";
            Estimate = Extras = "—";
        }
        Preview();
    }

    partial void OnDiscountChanged(string value) => Preview();

    private void Preview()
    {
        Total = "—";
        PreviewError = "";
        if (Project is not { Value: var p })
            return;
        try { Total = Display.Money(ContractCalculator.Calculate(p.Estimate, p.Extras, Display.ParseAmount(Discount))); }
        catch (RuleException ex) { PreviewError = ex.Message; }
    }

    [RelayCommand]
    private void Cancel()
    {
        Creating = false;
        Error = Notice = "";
    }

    [RelayCommand]
    private Task SaveAsync() => PerformAsync(async () =>
    {
        var p = Project?.Value ?? throw new RuleException("Выберите действующий объект.");
        var id = await service.CreateAsync(actor, new ContractInput(p.Id, Number, Display.ParseDate(Starts), Display.ParseDate(Ends),
            Display.ParseAmount(Discount), Display.ParseAmount(Advance)));
        Search = "";
        Filter = Filters[0];
        Creating = false;
        await RefreshAsync(id);
    }, "Черновик договора сохранён.");

    [RelayCommand]
    private Task ApproveAsync() => PerformAsync(async () =>
    {
        if (Selected is not { Value: var contract })
            return;
        await service.ApproveAsync(actor, contract.Id);
        Filter = Filters[0];
        await RefreshAsync(contract.Id);
    }, "Договор согласован.");
}
