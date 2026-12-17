using BuildFirm.Application;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace BuildFirm.Desktop.ViewModels;

public sealed partial class FormField : ObservableObject
{
    internal FormField(string label, string value, bool secret = false) =>
        (Label, Text, IsSecret, IsText) = (label, value, secret, !secret);

    internal FormField(string label, IEnumerable<IOption> options)
    {
        Label = label;
        Options = options.ToList();
        IsChoice = true;
    }

    public string Label { get; }
    public bool IsText { get; }
    public bool IsSecret { get; }
    public bool IsChoice { get; }
    public List<IOption> Options { get; } = [];
    [ObservableProperty] private string text = "";
    [ObservableProperty] private IOption? selected;

    internal T? Value<T>() where T : struct => Selected is Option<T> option ? option.Value : null;
}

public interface IOption { string Label { get; } }

public sealed record Option<T>(string Label, T Value) : IOption
{
    public override string ToString() => Label;
}

public sealed record RegisterRow(int Id, string Title, string Subtitle, string Document);
public sealed record ScreenAction(string Label, IRelayCommand Command);
public sealed record EntryForm(string Title, List<FormField> Fields, IAsyncRelayCommand Submit);

public abstract partial class RegisterViewModel(ILogger logger) : ScreenViewModel(logger), IWorkspace
{
    protected Actor Actor { get; private set; } = null!;
    protected int Selection => Selected?.Id ?? 0;
    public abstract string Title { get; }
    public virtual string EmptyHint => "Выберите запись.";
    [ObservableProperty] private List<RegisterRow> rows = [];
    [ObservableProperty] private RegisterRow? selected;
    [ObservableProperty] private List<ScreenAction> topActions = [];
    [ObservableProperty] private List<ScreenAction> rowActions = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasForm))]
    private EntryForm? form;
    public bool HasForm => Form is not null;
    [ObservableProperty] private string document = "";
    [ObservableProperty] private string registryLabel = "Реестр";
    [ObservableProperty] private string documentLabel = "Карточка";

    public async Task OpenAsync(Actor actor)
    {
        Actor = actor;
        await ReloadAsync(0);
    }

    protected abstract Task LoadAsync();
    protected virtual void UpdateActions() { }
    protected async Task ReloadAsync(int id)
    {
        await LoadAsync();
        Selected = Rows.FirstOrDefault(row => row.Id == id);
        if (Selected is null)
            Document = EmptyHint;
        UpdateActions();
    }

    partial void OnSelectedChanged(RegisterRow? value)
    {
        Form = null;
        Error = Notice = "";
        Document = value?.Document ?? EmptyHint;
        UpdateActions();
    }

    [RelayCommand]
    private Task RefreshAsync() => PerformAsync(async () =>
    {
        Form = null;
        await ReloadAsync(Selection);
    });

    [RelayCommand]
    private void CancelForm()
    {
        Form = null;
        Error = Notice = "";
    }

    protected ScreenAction Show(string label, Action show) => new(label, new RelayCommand(() =>
    {
        Error = Notice = "";
        show();
    }));

    protected ScreenAction Execute(string label, Func<Task> command, string success) =>
        new(label, new AsyncRelayCommand(() => PerformAsync(command, success)));

    protected static FormField Text(string label, string value = "") => new(label, value);
    protected static FormField Pick(string label, IEnumerable<IOption> values) => new(label, values);
    protected static string DocumentLines(params string[] lines) => string.Join(Environment.NewLine, lines);

    protected void Entry(string title, List<FormField> fields, Func<Task<int>> save, string success)
    {
        Form = new EntryForm(title, fields, new AsyncRelayCommand(() => PerformAsync(async () =>
        {
            var id = await save();
            Form = null;
            await ReloadAsync(id);
        }, success)));
    }
}
