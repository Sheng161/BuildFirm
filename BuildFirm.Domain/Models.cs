namespace BuildFirm.Domain;

public enum Role { Administrator, Contracts, Engineering, Warehouse, Finance, Accounting }
public enum ProjectStatus { Active, Completed }
public enum ContractStatus { Draft, Approved, InProgress, AwaitingPayment, Closed }
public enum WorkStatus { InProgress, Accepted }
public enum ActStatus { Draft, Approved, Transferred }
public enum InvoiceStatus { Draft, Issued, PartiallyPaid, Paid }
public enum StockKind { Receipt, Reserve, Issue }
public enum PaymentMethod { BankTransfer, Cash, Card }

public abstract class Entity { public int Id { get; set; } }

public sealed class Customer : Entity
{
    public string Name { get; set; } = "";
}

public sealed class ConstructionProject : Entity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int CustomerId { get; set; }
    public string Address { get; set; } = "";
    public DateOnly Start { get; set; }
    public DateOnly End { get; set; }
    public ProjectStatus Status { get; set; }
    public long Estimate { get; set; }
    public long Extras { get; set; }
    public long Budget { get; set; }
}

public sealed class Contract : Entity
{
    public string Number { get; set; } = "";
    public int ProjectId { get; set; }
    public int CustomerId { get; set; }
    public DateOnly Start { get; set; }
    public DateOnly End { get; set; }
    public long Estimate { get; set; }
    public long Extras { get; set; }
    public long Discount { get; set; }
    public int AdvanceBasisPoints { get; set; }
    public long Total { get; set; }
    public ContractStatus Status { get; set; }
}

public sealed class WorkOrder : Entity
{
    public string Number { get; set; } = "";
    public int ContractId { get; set; }
    public int ProjectId { get; set; }
    public string Description { get; set; } = "";
    public DateTime StartsUtc { get; set; }
    public DateTime EndsUtc { get; set; }
    public DateTime? AcceptedUtc { get; set; }
    public WorkStatus Status { get; set; }
}

public sealed class AcceptanceAct : Entity
{
    public string Number { get; set; } = "";
    public int WorkOrderId { get; set; }
    public long Amount { get; set; }
    public DateTime CreatedUtc { get; set; }
    public ActStatus Status { get; set; }
}

public sealed class Invoice : Entity
{
    public string Number { get; set; } = "";
    public int ActId { get; set; }
    public int ContractId { get; set; }
    public long Amount { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? IssuedUtc { get; set; }
    public InvoiceStatus Status { get; set; }
}

public sealed class Payment : Entity
{
    public string Reference { get; set; } = "";
    public int InvoiceId { get; set; }
    public long Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public DateTime CreatedUtc { get; set; }
}

public sealed class Material : Entity
{
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
}

public sealed class MaterialBatch : Entity
{
    public string Code { get; set; } = "";
    public int MaterialId { get; set; }
    public int OnHand { get; set; }
    public int Reserved { get; set; }
    public DateTime ReceivedUtc { get; set; }
}

public sealed class StockMovement : Entity
{
    public string Reference { get; set; } = "";
    public int BatchId { get; set; }
    public int? WorkOrderId { get; set; }
    public int Quantity { get; set; }
    public StockKind Kind { get; set; }
    public DateTime CreatedUtc { get; set; }
}

public sealed class BudgetRequest : Entity
{
    public int ProjectId { get; set; }
    public long Amount { get; set; }
    public DateTime CreatedUtc { get; set; }
}

public sealed class UserAccount : Entity
{
    public string Login { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public Role Role { get; set; }
    public bool Active { get; set; } = true;
}

public sealed class LoginAttempt : Entity
{
    public string LoginKey { get; set; } = "";
    public int Failures { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
}

public sealed class AuditEntry : Entity
{
    public int? UserId { get; set; }
    public string Operation { get; set; } = "";
    public string CorrelationId { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}
