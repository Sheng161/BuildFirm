using BuildFirm.Application;
using BuildFirm.Domain;
using Microsoft.Extensions.Logging;
using static BuildFirm.Desktop.ViewModels.Display;

namespace BuildFirm.Desktop.ViewModels;

public sealed class AdminViewModel(AuthService auth, ILogger<AdminViewModel> logger) : RegisterViewModel(logger)
{
    private List<AccountDto> accounts = [];
    public override string Title => "Администрирование";
    protected override async Task LoadAsync()
    {
        accounts = await auth.AccountsAsync(Actor);
        var audit = await auth.AuditAsync(Actor);
        Rows = [.. accounts.Select(a => new RegisterRow(a.Id, a.Login,
            $"{Label(a.Role)} · {(a.Active ? "Активна" : "Отключена")}",
            DocumentLines(a.Login, $"Роль   {Label(a.Role)}", $"Учётная запись   {(a.Active ? "Активна" : "Отключена")}"))),
            new RegisterRow(-1, "Журнал аудита", $"{audit.Count} последних событий", DocumentLines(audit.Select(a =>
                $"{Local(a.Date)}  ·  {a.Operation}  ·  пользователь {a.UserId?.ToString() ?? "—"}  ·  {a.CorrelationId}").ToArray()))];
        TopActions = [Show("Добавить учётную запись", OpenAdd)];
        RegistryLabel = "Учётные записи и аудит";
    }

    protected override void UpdateActions()
    {
        var account = accounts.FirstOrDefault(a => a.Id == Selection && a.Id != Actor.Id);
        RowActions = account is null ? [] : [Execute(account.Active ? "Отключить" : "Включить", async () =>
        {
            await auth.SetActiveAsync(Actor, account.Id, !account.Active);
            await ReloadAsync(account.Id);
        }, "Состояние учётной записи обновлено.")];
    }

    private void OpenAdd()
    {
        var login = Text("Логин *");
        var password = new FormField("Пароль *", "", secret: true);
        var role = Pick("Роль *", Choices<Role>().Select(r => new Option<Role>(r.Label, r.Value)));
        Entry("Новая учётная запись", [login, role, password], async () =>
        {
            try
            {
                await auth.AddAccountAsync(Actor, login.Text, password.Text, role.Value<Role>() ?? (Role)(-1));
                return 0;
            }
            finally { password.Text = ""; }
        }, "Учётная запись создана.");
    }
}

public sealed class JournalViewModel(DiagnosticsService journal, ILogger<JournalViewModel> logger) : RegisterViewModel(logger)
{
    public override string Title => "Журнал запуска";

    protected override async Task LoadAsync()
    {
        var log = await journal.ReadAsync(Actor);
        Rows = [new RegisterRow(1, "Лог приложения и EF Core", log.Path, log.Content)];
        RegistryLabel = "Источник";
        DocumentLabel = "Последние строки журнала";
    }
}
