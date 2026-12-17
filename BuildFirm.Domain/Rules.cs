namespace BuildFirm.Domain;

public sealed class RuleException(string message) : Exception(message);

public static class Rules
{
    public static void Require(bool condition, string message)
    {
        if (!condition)
            throw new RuleException(message);
    }

    public static string Required(string? value, string label)
    {
        var trimmed = value?.Trim() ?? "";
        Require(trimmed.Length > 0, $"Заполните поле «{label}».");
        Require(trimmed.Length <= 250, $"Поле «{label}» должно содержать до 250 символов.");
        return trimmed;
    }

    public static long Cents(decimal rubles)
    {
        Require(rubles >= 0 && rubles <= long.MaxValue / 100m, "Сумма вне допустимого диапазона.");
        var cents = rubles * 100m;
        Require(cents == decimal.Truncate(cents), "Введите сумму с точностью до копеек.");
        return (long)cents;
    }

    public static decimal Rubles(long cents) => cents / 100m;

    public static long PositiveCents(decimal rubles)
    {
        var cents = Cents(rubles);
        Require(cents > 0, "Минимальная сумма — 0,01 ₽.");
        return cents;
    }
}
