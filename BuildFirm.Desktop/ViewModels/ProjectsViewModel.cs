using BuildFirm.Application;
using BuildFirm.Domain;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace BuildFirm.Desktop.ViewModels;

public sealed partial class ProjectsViewModel(ProjectsService service, ILogger<ProjectsViewModel> logger)
    : ScreenViewModel(logger), IWorkspace
{
    private Actor actor = null!;
    private ProjectDto? current;
    public List<Choice<ProjectStatus?>> Filters { get; } =
        [new(null, "Все статусы"), .. Display.Choices<ProjectStatus>().Select(c => new Choice<ProjectStatus?>(c.Value, c.Label))];
    public List<Choice<ProjectStatus>> StatusOptions { get; } = Display.Choices<ProjectStatus>();
    [ObservableProperty] private Choice<ProjectStatus?>? filter;
    [ObservableProperty] private string search = "";
    [ObservableProperty] private List<Choice<ProjectDto>> rows = [];
    [ObservableProperty] private Choice<ProjectDto>? selected;
    [ObservableProperty] private List<Choice<int>> customers = [];
    [ObservableProperty] private Choice<int>? customer;
    [ObservableProperty] private Choice<ProjectStatus>? status;
    [ObservableProperty] private string code = "";
    [ObservableProperty] private string name = "";
    [ObservableProperty] private string address = "";
    [ObservableProperty] private string starts = "";
    [ObservableProperty] private string ends = "";
    [ObservableProperty] private bool hasProject;
    [ObservableProperty] private bool editing;
    public bool CanEdit => actor.Role == Role.Contracts;

    public async Task OpenAsync(Actor user)
    {
        actor = user;
        Filter = Filters[0];
        if (CanEdit)
            Customers = (await service.CustomersAsync(actor)).Select(c => new Choice<int>(c.Id, c.Name)).ToList();
        await RefreshAsync(null);
    }

    [RelayCommand]
    private Task FindAsync() => PerformAsync(() => RefreshAsync(current?.Id));

    private async Task RefreshAsync(int? id)
    {
        Rows = (await service.ListAsync(actor, Search, Filter?.Value))
            .Select(p => new Choice<ProjectDto>(p, $"{p.Code}   {p.Name}")).ToList();
        Selected = Rows.FirstOrDefault(p => p.Value.Id == id);
    }

    partial void OnSelectedChanged(Choice<ProjectDto>? value)
    {
        Error = Notice = "";
        Editing = false;
        current = value?.Value;
        HasProject = current is not null;
        if (current is not { } project)
            return;
        Customer = Customers.FirstOrDefault(c => c.Value == project.CustomerId) ?? new(project.CustomerId, project.Customer);
        Status = StatusOptions.Single(s => s.Value == project.Status);
        (Code, Name, Address, Starts, Ends) = (project.Code, project.Name, project.Address, Display.Date(project.Start), Display.Date(project.End));
    }

    [RelayCommand]
    private void Edit()
    {
        if (HasProject && CanEdit)
            Editing = true;
    }

    [RelayCommand]
    private void Cancel() => OnSelectedChanged(Selected);

    [RelayCommand]
    private Task SaveAsync() => PerformAsync(async () =>
    {
        if (current is not { } project)
            return;
        await service.UpdateAsync(actor, project.Id, new ProjectEdit(Code, Name, Customer?.Value ?? 0, Address,
            Display.ParseDate(Starts), Display.ParseDate(Ends), Status?.Value ?? (ProjectStatus)(-1)));
        await RefreshAsync(project.Id);
        Editing = false;
    }, "Карточка сохранена.");
}
