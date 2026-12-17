using System.Globalization;
using BuildFirm.Domain;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace BuildFirm.Desktop.ViewModels;

public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

internal static class Display
{
    internal static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public static string Money(decimal value) => value.ToString("C2", Russian);
    public static string Date(DateOnly value) => value.ToString("dd.MM.yyyy", Russian);
    public static string Local(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy HH:mm", Russian);

    public static DateOnly ParseDate(string? value) =>
        DateOnly.TryParseExact(value, "dd.MM.yyyy", Russian, DateTimeStyles.None, out var date)
            ? date : throw new RuleException("Введите дату в формате ДД.ММ.ГГГГ.");

    public static DateTime ParseLocal(string? value)
    {
        if (!DateTime.TryParseExact(value, "dd.MM.yyyy HH:mm", Russian, DateTimeStyles.None, out var time) ||
            TimeZoneInfo.Local.IsInvalidTime(time))
            throw new RuleException("Введите дату и местное время в формате ДД.ММ.ГГГГ ЧЧ:ММ.");
        return time.ToUniversalTime();
    }

    public static decimal ParseAmount(string? value)
    {
        var normalized = (value ?? "").Trim().Replace(" ", "").Replace("\u00a0", "").Replace("\u202f", "").Replace('.', ',');
        return decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Russian, out var amount)
            ? amount : throw new RuleException("Введите число, например 50000 или 50000,25.");
    }

    public static int ParseQuantity(string? value) =>
        int.TryParse(value, out var quantity) ? quantity : throw new RuleException("Введите целое количество.");

    public static string Label(Enum value) => value switch
    {
        Role.Administrator => "Администратор", Role.Contracts => "Договорной отдел", Role.Engineering => "ПТО",
        Role.Warehouse => "Склад", Role.Finance => "Финансы", Role.Accounting => "Бухгалтерия",
        ProjectStatus.Active => "Действующий", ProjectStatus.Completed => "Завершён",
        ContractStatus.Draft => "Черновик", ContractStatus.Approved => "Согласован",
        ContractStatus.InProgress => "В работе", ContractStatus.AwaitingPayment => "Ожидает оплаты", ContractStatus.Closed => "Закрыт",
        WorkStatus.InProgress => "В работе", WorkStatus.Accepted => "Принят",
        ActStatus.Draft => "Черновик", ActStatus.Approved => "Утверждён", ActStatus.Transferred => "Передан",
        InvoiceStatus.Draft => "Черновик", InvoiceStatus.Issued => "Выставлен",
        InvoiceStatus.PartiallyPaid => "Оплачен частично", InvoiceStatus.Paid => "Оплачен",
        PaymentMethod.BankTransfer => "Банковский перевод", PaymentMethod.Cash => "Наличные", PaymentMethod.Card => "Карта",
        StockKind.Receipt => "Приёмка", StockKind.Reserve => "Резерв", StockKind.Issue => "Списание",
        _ => value.ToString()
    };

    public static List<Choice<T>> Choices<T>() where T : struct, Enum =>
        Enum.GetValues<T>().Select(value => new Choice<T>(value, Label(value))).ToList();
}

public abstract partial class ScreenViewModel(ILogger logger) : ObservableObject
{
    [ObservableProperty] private string error = "";
    [ObservableProperty] private string notice = "";
    [ObservableProperty] private bool busy;

    protected async Task PerformAsync(Func<Task> action, string? success = null)
    {
        if (Busy)
            return;
        Busy = true;
        Error = Notice = "";
        try
        {
            await action();
            Notice = success ?? "";
        }
        catch (RuleException ex) { Error = ex.Message; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Screen operation failed [{CorrelationId}]", Guid.NewGuid().ToString("N"));
            Error = "Операция не выполнена. Подробности записаны в журнал запуска.";
        }
        finally { Busy = false; }
    }
}

public interface IWorkspace
{
    Task OpenAsync(BuildFirm.Application.Actor actor);
}
