using BuildFirm.Application;
using BuildFirm.Domain;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BuildFirm.Desktop.ViewModels;

public sealed partial class NavigationItem(string title, Type viewModel) : ObservableObject
{
    public string Title { get; } = title;
    public Type ViewModel { get; } = viewModel;
    [ObservableProperty] private bool active;
}

public sealed partial class ShellViewModel(IServiceProvider services, AuthService auth, ILogger<ShellViewModel> logger)
    : ScreenViewModel(logger)
{
    private Actor? actor;
    [ObservableProperty] private string login = "";
    [ObservableProperty] private string password = "";
    [ObservableProperty] private bool signedIn;
    [ObservableProperty] private string identity = "";
    [ObservableProperty] private List<NavigationItem> navigation = [];
    [ObservableProperty] private object? workspace;

    [RelayCommand]
    private Task SignInAsync() => PerformAsync(async () =>
    {
        try { actor = await auth.LoginAsync(Login, Password); }
        finally { Password = ""; }
        Identity = $"{actor.Login}  ·  {Display.Label(actor.Role)}";
        Navigation = BuildNavigation(actor.Role);
        SignedIn = true;
        await ShowAsync(Navigation[0]);
    });

    private static List<NavigationItem> BuildNavigation(Role role)
    {
        var items = new List<NavigationItem>
        {
            new("Объекты", typeof(ProjectsViewModel)),
            new("Договоры", typeof(ContractsViewModel))
        };
        if (role is Role.Engineering or Role.Contracts or Role.Warehouse)
            items.Add(new("Наряды ПТО", typeof(EngineeringViewModel)));
        if (role == Role.Warehouse)
            items.Add(new("Склад", typeof(WarehouseViewModel)));
        if (role == Role.Finance)
            items.Add(new("Финансы", typeof(FinanceViewModel)));
        if (role == Role.Accounting)
            items.Add(new("Бухгалтерия", typeof(AccountingViewModel)));
        if (role is Role.Finance or Role.Accounting)
            items.Add(new("Отчёты", typeof(ReportsViewModel)));
        if (role == Role.Administrator)
        {
            items.Add(new("Администрирование", typeof(AdminViewModel)));
            items.Add(new("Журнал запуска", typeof(JournalViewModel)));
        }
        return items;
    }

    [RelayCommand]
    private Task NavigateAsync(NavigationItem? item) => PerformAsync(async () =>
    {
        if (item is not null)
            await ShowAsync(item);
    });

    private async Task ShowAsync(NavigationItem item)
    {
        if (actor is null || item.Active)
            return;
        var viewModel = services.GetRequiredService(item.ViewModel);
        await ((IWorkspace)viewModel).OpenAsync(actor);
        foreach (var link in Navigation)
            link.Active = link == item;
        Workspace = viewModel;
    }

    [RelayCommand]
    private void SignOut()
    {
        actor = null;
        Workspace = null;
        Navigation = [];
        Identity = Login = Password = Error = Notice = "";
        SignedIn = false;
    }
}
