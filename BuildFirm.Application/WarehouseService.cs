using System.Text.RegularExpressions;
using BuildFirm.Domain;
using static BuildFirm.Domain.Rules;

namespace BuildFirm.Application;

public sealed record MaterialDto(int Id, string Name, string Unit);
public sealed record BatchDto(int Id, string Code, string Material, string Unit, int OnHand, int Reserved, int Available, DateTime Received);
public sealed record MovementDto(string Reference, string Batch, string? Work, int Quantity, StockKind Kind, DateTime Date);
public sealed record StockDto(List<MaterialDto> Materials, List<BatchDto> Batches, List<MovementDto> Movements);

public sealed partial class WarehouseService(OperationRunner runner)
{
    [GeneratedRegex(@"\AMAT-[0-9]{4}\z", RegexOptions.CultureInvariant)]
    private static partial Regex BatchCode();

    public Task<int> ReceiveAsync(Actor actor, int materialId, string code, int quantity, string reference) =>
        runner.WriteAsync(actor, "stock.receive", async db =>
        {
            code = Required(code, "Код партии").ToUpperInvariant();
            Require(BatchCode().IsMatch(code), "Код партии должен иметь вид MAT-0001.");
            Require(quantity > 0, "Количество должно быть больше нуля.");
            Require(await db.FindAsync<Material>(materialId) is not null, "Выберите материал.");
            Require((await db.ListAsync<MaterialBatch>(b => b.Code == code)).Count == 0, "Партия с таким кодом уже существует.");
            var id = await CheckReferenceAsync(db, reference);
            var batch = new MaterialBatch { Code = code, MaterialId = materialId, OnHand = quantity, ReceivedUtc = runner.Now };
            db.Add(batch);
            await db.SaveAsync();
            AddMovement(db, batch.Id, quantity, id, StockKind.Receipt);
            return batch.Id;
        }, Role.Warehouse);

    public Task ReserveAsync(Actor actor, int batchId, int quantity, string reference) =>
        runner.WriteAsync(actor, "stock.reserve", async db =>
        {
            var batch = await GetBatchAsync(db, batchId, quantity);
            var id = await CheckReferenceAsync(db, reference);
            Require(quantity <= batch.OnHand - batch.Reserved, "Количество превышает доступный остаток.");
            batch.Reserved += quantity;
            AddMovement(db, batch.Id, quantity, id, StockKind.Reserve);
            return true;
        }, Role.Warehouse);

    public Task IssueAsync(Actor actor, int batchId, int workId, int quantity, string reference, bool useReserve = false) =>
        runner.WriteAsync(actor, "stock.issue", async db =>
        {
            var batch = await GetBatchAsync(db, batchId, quantity);
            var id = await CheckReferenceAsync(db, reference);
            Require((await db.FindAsync<WorkOrder>(workId))?.Status == WorkStatus.InProgress, "Выберите наряд в работе.");
            var available = useReserve ? batch.Reserved : batch.OnHand - batch.Reserved;
            Require(quantity <= available, "Количество превышает доступный остаток выбранного источника.");
            if (useReserve)
                batch.Reserved -= quantity;
            batch.OnHand -= quantity;
            AddMovement(db, batch.Id, quantity, id, StockKind.Issue, workId);
            return true;
        }, Role.Warehouse);

    public Task<StockDto> ListAsync(Actor actor) => runner.ReadAsync(actor, async db =>
    {
        var materials = (await db.ListAsync<Material>()).ToDictionary(m => m.Id);
        var batches = (await db.ListAsync<MaterialBatch>()).ToDictionary(b => b.Id);
        var work = (await db.ListAsync<WorkOrder>()).ToDictionary(w => w.Id, w => w.Number);
        var movements = (await db.ListAsync<StockMovement>()).OrderByDescending(m => m.Id)
            .Select(m => new MovementDto(m.Reference, batches[m.BatchId].Code,
                m.WorkOrderId is int w ? work[w] : null, m.Quantity, m.Kind, m.CreatedUtc)).ToList();
        return new StockDto(materials.Values.Select(m => new MaterialDto(m.Id, m.Name, m.Unit)).ToList(),
            batches.Values.OrderBy(b => b.Code).Select(b => new BatchDto(b.Id, b.Code, materials[b.MaterialId].Name, materials[b.MaterialId].Unit,
                b.OnHand, b.Reserved, b.OnHand - b.Reserved, b.ReceivedUtc)).ToList(), movements);
    }, Role.Warehouse);

    private static async Task<MaterialBatch> GetBatchAsync(IDataSession db, int id, int quantity)
    {
        Require(quantity > 0, "Количество должно быть больше нуля.");
        return await db.FindAsync<MaterialBatch>(id) ?? throw new RuleException("Выберите партию.");
    }

    private static async Task<string> CheckReferenceAsync(IDataSession db, string reference)
    {
        var id = Required(reference, "Идентификатор операции").ToUpperInvariant();
        Require((await db.ListAsync<StockMovement>(m => m.Reference == id)).Count == 0, "Идентификатор операции уже использован.");
        return id;
    }

    private void AddMovement(IDataSession db, int batchId, int quantity, string reference, StockKind kind, int? workId = null) =>
        db.Add(new StockMovement { BatchId = batchId, Quantity = quantity, Reference = reference, Kind = kind, WorkOrderId = workId, CreatedUtc = runner.Now });
}
