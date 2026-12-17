using BuildFirm.Application;
using BuildFirm.Domain;
using Microsoft.Extensions.Logging;
using static BuildFirm.Desktop.ViewModels.Display;

namespace BuildFirm.Desktop.ViewModels;

public sealed class FinanceViewModel(FinanceService finance, ILogger<FinanceViewModel> logger) : RegisterViewModel(logger)
{
    public override string Title => "Финансы";
    public override string EmptyHint => "Выберите объект, чтобы открыть бюджет.";
    protected override async Task LoadAsync()
    {
        Rows = (await finance.BudgetsAsync(Actor)).Select(b => new RegisterRow(b.ProjectId, b.Project, $"Доступно {Money(b.Remaining)}",
            DocumentLines(b.Project, $"Лимит   {Money(b.Limit)}", $"Занято заявками   {Money(b.Used)}",
                $"Доступный остаток   {Money(b.Remaining)}", $"Оплачено по счетам   {Money(b.Paid)}"))).ToList();
        RegistryLabel = "Бюджеты объектов";
        DocumentLabel = "Бюджет";
    }

    protected override void UpdateActions() => RowActions = Selection == 0 ? [] : [Show("Создать заявку", () =>
    {
        var id = Selection;
        var amount = Text("Сумма заявки, ₽ *");
        Entry("Бюджетная заявка", [amount], async () =>
        {
            await finance.RequestAsync(Actor, id, ParseAmount(amount.Text));
            return id;
        }, "Заявка сохранена.");
    })];
}

public sealed class AccountingViewModel(AccountingService accounting, ILogger<AccountingViewModel> logger) : RegisterViewModel(logger)
{
    private List<InvoiceDto> invoices = [];
    public override string Title => "Бухгалтерия";
    public override string EmptyHint => "Выберите счёт для просмотра реквизитов и журнала оплат.";

    protected override async Task LoadAsync()
    {
        invoices = await accounting.ListAsync(Actor);
        Rows = invoices.Select(i => new RegisterRow(i.Id, $"Счёт № {i.Number}", $"{Label(i.Status)} · {Money(i.Amount)}",
            InvoiceDocument(i))).ToList();
        RegistryLabel = "Счета";
        DocumentLabel = "Карточка счёта";
    }

    protected override void UpdateActions()
    {
        var invoice = invoices.FirstOrDefault(i => i.Id == Selection);
        RowActions = invoice?.Status switch
        {
            InvoiceStatus.Draft => [Execute("Выставить счёт", async () =>
            {
                await accounting.IssueAsync(Actor, invoice.Id);
                await ReloadAsync(invoice.Id);
            }, "Счёт выставлен.")],
            InvoiceStatus.Issued or InvoiceStatus.PartiallyPaid => [Show("Зарегистрировать платёж", () => OpenPayment(invoice))],
            _ => []
        };
    }

    private void OpenPayment(InvoiceDto invoice)
    {
        var reference = Text("Идентификатор платежа *");
        var amount = Text("Сумма, ₽ *", invoice.Debt.ToString("0.##", Russian));
        var method = Pick("Способ оплаты *", Choices<PaymentMethod>().Select(m => new Option<PaymentMethod>(m.Label, m.Value)));
        Entry($"Платёж по счёту {invoice.Number}", [reference, amount, method], async () =>
        {
            await accounting.RegisterAsync(Actor, invoice.Id, reference.Text, ParseAmount(amount.Text), method.Value<PaymentMethod>());
            return invoice.Id;
        }, "Платёж зарегистрирован.");
    }

    private static string InvoiceDocument(InvoiceDto i)
    {
        var payments = i.Payments.Count == 0 ? "Платежей пока нет." : DocumentLines(i.Payments.Select(p =>
            $"{p.Reference}  ·  {Local(p.Date)}  ·  {Money(p.Amount)}  ·  {Label(p.Method)}").ToArray());
        return DocumentLines($"Счёт № {i.Number}  ·  {Label(i.Status)}", $"Создан   {Local(i.Date)}",
            $"Выставлен   {(i.Issued is DateTime date ? Local(date) : "—")}", $"Объект   {i.Project}", $"Заказчик   {i.Customer}",
            $"Договор № {i.Contract}   ·   Акт № {i.Act}", $"Работы   {i.Work}", $"К оплате   {Money(i.Amount)}",
            $"Остаток долга   {Money(i.Debt)}", "", "ЖУРНАЛ ОПЛАТ", payments);
    }
}

public sealed class ReportsViewModel(FinanceService finance, AccountingService accounting, ILogger<ReportsViewModel> logger)
    : RegisterViewModel(logger)
{
    public override string Title => "Отчёты";
    protected override async Task LoadAsync()
    {
        var rows = new List<RegisterRow>();
        if (Actor.Role == Role.Finance)
        {
            var budgets = await finance.BudgetsAsync(Actor);
            rows.Add(new RegisterRow(1, "Расходы против бюджета", $"{budgets.Count} объекта",
                DocumentLines(budgets.Select(b => DocumentLines(b.Project,
                    $"Лимит {Money(b.Limit)}  ·  занято {Money(b.Used)}  ·  свободно {Money(b.Remaining)}",
                    $"Оплачено по счетам {Money(b.Paid)}", "")).ToArray())));
        }
        var debts = await accounting.DebtsAsync(Actor);
        var detail = debts.Count == 0 ? "Неоплаченных выставленных счетов нет." :
            DocumentLines(debts.Select(d => DocumentLines($"Счёт № {d.Invoice}  ·  договор № {d.Contract}", d.Project,
                $"Сумма {Money(d.Amount)}  ·  долг {Money(d.Debt)}  ·  {Label(d.Status)}", "")).ToArray());
        rows.Add(new RegisterRow(2, "Неоплаченные счета", $"Задолженность {Money(debts.Sum(d => d.Debt))}", detail));
        Rows = rows;
        RegistryLabel = "Сводки";
        DocumentLabel = "Предпросмотр отчёта";
    }
}
