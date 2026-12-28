namespace NexORIS.Demo;

/// <summary>A finished sale in a shop, as it was charged. Refunds refer to it.</summary>
/// <param name="Payments">What stayed in the till, so without the change.</param>
public sealed record Sale(string Number, DateOnly Date, Location Shop, string Seller, IReadOnlyList<Line> Lines, IReadOnlyList<Payment> Payments)
{
    public decimal Total => Lines.Sum(l => l.Total);
}

public enum RefundState { Waiting, Approved, Refused, Withdrawn, Paid }

/// <param name="Index">Place of the line in the sale; the same item can stand there twice.</param>
public sealed record RefundLine(int Index, Item Item, decimal Quantity, decimal Amount);

/// <summary>Goods that a customer brings back. The answer holds for exactly this content, and once.</summary>
/// <param name="By">Id of the user who asks.</param>
/// <param name="Otherwise">The money goes back by a way in which less than this was paid. Whether that is allowed is an open question, so the approver sees it.</param>
public sealed class Refund(string number, DateOnly date, string by, Sale sale, IReadOnlyList<RefundLine> lines, string reason, PaymentMethod method, bool otherwise)
{
    public string Number => number;
    public DateOnly Date => date;
    public string By => by;
    public Sale Sale => sale;
    public IReadOnlyList<RefundLine> Lines => lines;
    public string Reason => reason;
    public PaymentMethod Method => method;
    public bool Otherwise => otherwise;
    public decimal Total => Lines.Sum(l => l.Amount);
    public RefundState State { get; internal set; }
    /// <summary>It stands between the question and the money.</summary>
    public bool Open => State is RefundState.Waiting or RefundState.Approved;
    /// <summary>Id of the user who answered.</summary>
    public string? DecidedBy { get; internal set; }
    /// <summary>Number under which the goods came back; empty until then.</summary>
    public string Document { get; internal set; } = "";
    public DateOnly? Paid { get; internal set; }
}

/// <summary>
/// Refunds of the demo company. In memory only: no money moves and no fiscal receipt is made.
/// Nobody returns money alone: one person asks, and another one with the permission answers.
/// </summary>
public sealed class RefundDesk(Store store)
{
    public const string Approval = "refund.approve";

    private readonly List<Refund> _refunds = [];
    private int _document = 18;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Refund> All => [.. _refunds.AsEnumerable().Reverse()];
    /// <summary>Newest first.</summary>
    public IReadOnlyList<Refund> Of(Sale sale) => [.. All.Where(r => r.Sale == sale)];
    /// <summary>The one that waits for an answer or for the money. There is never a second one, so an approved amount cannot change.</summary>
    public Refund? Open(Sale sale) => _refunds.FirstOrDefault(r => r.Sale == sale && r.Open);
    /// <summary>Who can answer a request of this person now.</summary>
    public IReadOnlyList<Core.UserAccount> Approvers => store.Others(Approval, store.UserId);

    /// <summary>What the customer still has of this line.</summary>
    public decimal Left(Sale sale, int index) => sale.Lines[index].Quantity - Returned(sale, index);

    /// <summary>As it was charged. The part that stays and all parts that come back always add up to the line, also after rounding.</summary>
    public decimal Amount(Sale sale, int index, decimal quantity)
    {
        var (line, before) = (sale.Lines[index], Returned(sale, index));
        return (line with { Quantity = before + quantity }).Total - (line with { Quantity = before }).Total;
    }

    /// <summary>More than was paid in this way and not yet returned in it.</summary>
    public bool Otherwise(Sale sale, PaymentMethod method, decimal amount) =>
        amount > sale.Payments.Where(p => p.Method == method).Sum(p => p.Amount) - _refunds.Where(r => r.Sale == sale && r.State == RefundState.Paid && r.Method == method).Sum(r => r.Total);

    /// <param name="quantities">By the place of the line in the sale.</param>
    public Refund Ask(Sale sale, IReadOnlyDictionary<int, decimal> quantities, string reason, PaymentMethod method)
    {
        Here(sale);
        if (Open(sale) is { } open)
            throw new RefusedException("ref.open", open.Number);
        if (quantities.Values.All(q => q == 0))
            throw new RefusedException("ref.empty");
        foreach (var (index, quantity) in quantities)
            if (quantity < 0 || quantity > Left(sale, index))
                throw new RefusedException("ref.quantity", $"{sale.Lines[index].Item.Name}, {Numbers.Quantity(Left(sale, index))}");
        if (string.IsNullOrWhiteSpace(reason))
            throw new RefusedException("ref.reason");
        if (Approvers.Count == 0)
            throw new RefusedException("nobody");
        RefundLine[] lines = [.. quantities.Where(q => q.Value > 0).OrderBy(q => q.Key).Select(q => new RefundLine(q.Key, sale.Lines[q.Key].Item, q.Value, Amount(sale, q.Key, q.Value)))];
        var refund = new Refund(store.NextRequest(), store.Today, store.UserId, sale, lines, reason.Trim(), method, Otherwise(sale, method, lines.Sum(l => l.Amount)));
        _refunds.Add(refund);
        return refund;
    }

    public void Answer(Refund refund, bool approve)
    {
        store.Demand(Approval);
        if (refund.By == store.UserId)
            throw new RefusedException("own");
        Need(refund.State == RefundState.Waiting);
        (refund.State, refund.DecidedBy) = (approve ? RefundState.Approved : RefundState.Refused, store.UserId);
    }

    /// <summary>The customer changed their mind, or the request was wrong. Also by a colleague in the same shop.</summary>
    public void Withdraw(Refund refund)
    {
        Here(refund.Sale);
        Need(refund.Open);
        refund.State = RefundState.Withdrawn;
    }

    /// <summary>The money goes back and the goods stand in the shop again.</summary>
    public void Pay(Refund refund)
    {
        Here(refund.Sale);
        Need(refund.State == RefundState.Approved);
        refund.Document = $"PV-{++_document:0000}/{store.Today:yy}";
        foreach (var line in refund.Lines.Where(l => !l.Item.Service))
            store.Move(line.Item, refund.Sale.Shop, MovementKind.Return, refund.Document, line.Quantity);
        (refund.State, refund.Paid) = (RefundState.Paid, store.Today);
    }

    private decimal Returned(Sale sale, int index) => _refunds.Where(r => r.Sale == sale && r.State == RefundState.Paid).SelectMany(r => r.Lines).Where(l => l.Index == index).Sum(l => l.Quantity);

    /// <summary>Two shops could return the same goods while they have no link, so only the shop that sold them may do it.</summary>
    private void Here(Sale sale)
    {
        store.Demand("sale.create");
        if (sale.Shop != store.Shop)
            throw new RefusedException("ref.shop", sale.Shop.Name);
    }

    private static void Need(bool possible)
    {
        if (!possible)
            throw new RefusedException("ref.state");
    }
}
