using BuildFirm.Application;
using BuildFirm.Domain;
using Microsoft.Extensions.Logging;
using static BuildFirm.Desktop.ViewModels.Display;

namespace BuildFirm.Desktop.ViewModels;

public sealed class EngineeringViewModel(EngineeringService engineering, ContractsService contracts,
    TimeProvider clock, ILogger<EngineeringViewModel> logger) : RegisterViewModel(logger)
{
    private List<WorkDto> orders = [];
    private List<ContractDto> eligible = [];
    public override string Title => "Наряды ПТО";
    public override string EmptyHint => "Выберите наряд. В карточке доступны план, факт, материалы и акт.";

    protected override async Task LoadAsync()
    {
        orders = await engineering.ListAsync(Actor);
        if (Actor.Role == Role.Engineering)
            eligible = (await contracts.ListAsync(Actor)).Where(c =>
                c.Status is ContractStatus.Approved or ContractStatus.InProgress or ContractStatus.AwaitingPayment).ToList();
        Rows = orders.Select(w => new RegisterRow(w.Id, w.Number, $"{Label(w.Status)} · {w.Project}", WorkDocument(w))).ToList();
        TopActions = Actor.Role == Role.Engineering ? [Show("Новый наряд", OpenWorkForm)] : [];
        RegistryLabel = "Наряды";
        DocumentLabel = "Карточка наряда";
    }

    protected override void UpdateActions()
    {
        RowActions = [];
        var work = orders.FirstOrDefault(w => w.Id == Selection);
        if (Actor.Role != Role.Engineering || work is null)
            return;

        if (work.Status == WorkStatus.InProgress)
            RowActions = [Show(work.Act is null ? "Оформить акт" : "Редактировать акт", () => OpenActForm(work))];
        if (work.Act is { Status: ActStatus.Draft } draft)
            RowActions = [.. RowActions, Execute("Утвердить акт", async () =>
            {
                await engineering.ApproveActAsync(Actor, work.Id, draft.Id);
                await ReloadAsync(work.Id);
            }, "Акт утверждён.")];
        if (work.Act is { Status: ActStatus.Approved or ActStatus.Transferred } act)
            RowActions = [Execute("Передать в бухгалтерию", async () =>
            {
                await engineering.TransferAsync(Actor, work.Id, act.Id);
                await ReloadAsync(work.Id);
            }, "Передача подтверждена. Счёт доступен в бухгалтерии.")];
    }

    private void OpenWorkForm()
    {
        var time = clock.GetUtcNow().UtcDateTime.AddDays(1);
        var contract = Pick("Договор *", eligible.Select(c => new Option<int>($"{c.Number} — {c.Project}", c.Id)));
        var number = Text("Номер наряда *");
        var description = Text("Работы *");
        var starts = Text("Начало, местное время *", Local(time));
        var ends = Text("Окончание, местное время *", Local(time.AddHours(2)));
        Entry("Новый наряд", [contract, number, description, starts, ends], () => engineering.CreateAsync(Actor,
            new WorkInput(contract.Value<int>() ?? 0, number.Text, description.Text, ParseLocal(starts.Text), ParseLocal(ends.Text))),
            "Наряд создан.");
    }

    private void OpenActForm(WorkDto work)
    {
        var number = Text("Номер акта *", work.Act?.Number ?? "");
        var amount = Text("Принятая сумма, ₽ *", work.Act?.Amount.ToString("0.##", Russian) ?? "");
        Entry("Акт приёмки", [number, amount], async () =>
        {
            await engineering.CreateActAsync(Actor, work.Id, number.Text, ParseAmount(amount.Text));
            return work.Id;
        }, "Черновик акта сохранён.");
    }

    private static string WorkDocument(WorkDto w)
    {
        var materials = w.Materials.Count == 0 ? "Списаний пока нет." :
            DocumentLines(w.Materials.Select(m => $"{m.Material} · {m.Batch} · {m.Quantity} · {m.Reference}").ToArray());
        var act = w.Act is null ? "Акт ещё не оформлен." : DocumentLines(
            $"Акт № {w.Act.Number} от {Local(w.Act.Date)}",
            $"Договор № {w.Contract}", $"Объект   {w.Project}", $"Заказчик   {w.Customer}", $"Работы   {w.Description}",
            $"Принятая сумма   {Money(w.Act.Amount)}", $"Статус акта   {Label(w.Act.Status)}");
        return DocumentLines($"Наряд № {w.Number}  ·  {Label(w.Status)}", $"Объект   {w.Project}", $"Договор № {w.Contract}",
            $"Работы   {w.Description}", $"План   {Local(w.StartsUtc)} — {Local(w.EndsUtc)}",
            $"Факт приёмки   {(w.AcceptedUtc is DateTime date ? Local(date) : "—")}", "", "МАТЕРИАЛЫ", materials, "", "АКТ ПРИЁМКИ", act);
    }
}

public sealed class WarehouseViewModel(WarehouseService warehouse, EngineeringService engineering, ILogger<WarehouseViewModel> logger)
    : RegisterViewModel(logger)
{
    private StockDto stock = null!;
    private List<WorkDto> work = [];
    public override string Title => "Склад";
    public override string EmptyHint => "Выберите партию для просмотра остатка, резерва и движений.";

    protected override async Task LoadAsync()
    {
        stock = await warehouse.ListAsync(Actor);
        work = (await engineering.ListAsync(Actor)).Where(w => w.Status == WorkStatus.InProgress).ToList();
        TopActions = [Show("Принять партию", OpenReceipt)];
        Rows = stock.Batches.Select(b => new RegisterRow(b.Id, $"{b.Code}  ·  {b.Material}",
            $"Остаток {b.OnHand} · резерв {b.Reserved} · свободно {b.Available}", BatchDocument(b))).ToList();
        RegistryLabel = "Партии";
        DocumentLabel = "Остатки и движения";
    }

    protected override void UpdateActions() => RowActions = Selection == 0 ? [] :
        [Show("Зарезервировать", () => OpenStockAction(false)), Show("Списать", () => OpenStockAction(true))];

    private void OpenReceipt()
    {
        var material = Pick("Материал *", stock.Materials.Select(m => new Option<int>($"{m.Name} ({m.Unit})", m.Id)));
        var code = Text("Код партии MAT-0000 *");
        var count = Text("Количество *");
        var reference = Text("Идентификатор операции *");
        Entry("Приёмка партии", [material, code, count, reference],
            () => warehouse.ReceiveAsync(Actor, material.Value<int>() ?? 0, code.Text, ParseQuantity(count.Text), reference.Text), "Партия принята.");
    }

    private void OpenStockAction(bool issue)
    {
        var batch = Selection;
        var count = Text("Количество *");
        var reference = Text("Идентификатор операции *");
        var order = Pick("Наряд в работе *", work.Select(w => new Option<int>($"{w.Number} — {w.Project}", w.Id)));
        var source = Pick("Источник списания", [new Option<bool>("Свободный остаток", false), new Option<bool>("Резерв", true)]);
        source.Selected = source.Options[0];
        Entry(issue ? "Списание партии" : "Резерв партии", issue ? [order, source, count, reference] : [count, reference],
            async () =>
            {
                var quantity = ParseQuantity(count.Text);
                if (issue)
                    await warehouse.IssueAsync(Actor, batch, order.Value<int>() ?? 0, quantity, reference.Text, source.Value<bool>() ?? false);
                else
                    await warehouse.ReserveAsync(Actor, batch, quantity, reference.Text);
                return batch;
            }, issue ? "Материал списан на наряд." : "Резерв сохранён.");
    }

    private string BatchDocument(BatchDto batch)
    {
        var moves = stock.Movements.Where(m => m.Batch == batch.Code)
            .Select(m => $"{Local(m.Date)}  ·  {Label(m.Kind)}  ·  {m.Quantity}  ·  {m.Reference}{(m.Work is null ? "" : $"  ·  {m.Work}")}");
        return DocumentLines($"{batch.Code} — {batch.Material}", $"Поступление   {Local(batch.Received)}",
            $"Остаток   {batch.OnHand} {batch.Unit}", $"Резерв   {batch.Reserved} {batch.Unit}",
            $"Доступно   {batch.Available} {batch.Unit}", "", "ЖУРНАЛ ДВИЖЕНИЙ", DocumentLines(moves.ToArray()));
    }

}
