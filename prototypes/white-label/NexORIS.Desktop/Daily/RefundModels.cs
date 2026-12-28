using System.Windows;
using NexORIS.Demo;

namespace NexORIS.Desktop.Daily;

public enum RefundFilter { All, Open }

/// <param name="Paper">A sale, or a delivered order.</param>
public sealed record RefundRow(object Paper, string Number, string What, string Date, string Total, string Kind, string Status)
{
    public Visibility StatusVisibility => Status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public override string ToString() => $"{Number}, {What}, {Date}, {Total}{(Status.Length > 0 ? ", " + Status : "")}";
}

/// <summary>A line of the sale with the quantity that comes back, as it was typed.</summary>
public sealed class RefundEntry(DailyWork daily, Sale sale, int index, Action changed) : Model
{
    private Line Line => sale.Lines[index];
    private decimal Left => daily.Store.Refunds.Left(sale, index);
    public string Name => Line.Item.Name;
    public string Detail => daily.Format(Left < Line.Quantity ? "ref.soldback" : "ref.sold", Numbers.Quantity(Line.Quantity), Numbers.Money(Line.Total), Numbers.Quantity(Left));
    public string QuantityName => $"{daily["ref.back"]}, {Name}";
    public bool Possible => Left > 0;
    public string Text
    {
        get;
        set
        {
            field = value;
            changed();
        }
    } = "";
    /// <summary>Null when it cannot be read or is more than the customer has; an empty field is zero.</summary>
    public decimal? Quantity => Text.Trim().Length == 0 ? 0 : Numbers.Parse(Text, 0) is { } quantity and >= 0 && quantity <= Left ? quantity : null;
    internal decimal Value => Quantity is { } quantity ? daily.Store.Refunds.Amount(sale, index, quantity) : 0;
    public string Amount => Value > 0 ? Numbers.Money(Value) : "";
    internal string Limit => $"{Name}, {Numbers.Quantity(Left)}";
}

/// <summary>What is being asked for. It stays with its sale while another one is looked at.</summary>
public sealed class RefundForm : Model
{
    private readonly DailyWork _daily;
    private readonly Sale _sale;

    public RefundForm(DailyWork daily, Sale sale)
    {
        (_daily, _sale) = (daily, sale);
        Methods = daily.PaymentMethods;
        Entries = [.. sale.Lines.Select((_, i) => new RefundEntry(daily, sale, i, Edited))];
        Method = Methods.FirstOrDefault(m => m.Value == sale.Payments.OrderByDescending(p => p.Amount).FirstOrDefault()?.Method) ?? Methods[0];
    }

    public IReadOnlyList<RefundEntry> Entries { get; }
    public string Reason
    {
        get;
        set
        {
            field = value;
            Edited();
        }
    } = "";
    public IReadOnlyList<Choice<PaymentMethod>> Methods { get; }
    public Choice<PaymentMethod>? Method
    {
        get;
        set
        {
            // The list reports null whenever it is filled again; that is not a choice of the person.
            if (value is null || value == field)
                return;
            field = value;
            Edited();
        }
    }
    private decimal Sum => Entries.Sum(e => e.Value);
    public string Total => Numbers.Money(Sum);
    public Visibility CashVisibility => ShowWhen(Method!.Value == PaymentMethod.Cash);
    public Visibility OtherwiseVisibility => ShowWhen(_daily.Store.Refunds.Otherwise(_sale, Method!.Value, Sum));
    public Notice? Problem { get; private set; }
    /// <summary>The code of the last refusal, so that the view can put the cursor into the field.</summary>
    public string ProblemCode { get; private set; } = "";
    public Visibility ProblemVisibility => ShowWhen(Problem is not null);
    /// <summary>The first line whose quantity is wrong, otherwise the first that can come back.</summary>
    internal int Wrong => Math.Max(0, Entries.Select((e, i) => (e, i)).FirstOrDefault(x => x.e.Quantity is null, Entries.Select((e, i) => (e, i)).FirstOrDefault(x => x.e.Possible)).i);

    public Refund? Ask()
    {
        try
        {
            if (Entries.FirstOrDefault(e => e.Quantity is null) is { } wrong)
                throw new RefusedException("ref.quantity", wrong.Limit);
            return _daily.Store.Refunds.Ask(_sale, Entries.Select((e, i) => (e, i)).ToDictionary(x => x.i, x => x.e.Quantity!.Value), Reason, Method!.Value);
        }
        catch (RefusedException e)
        {
            (Problem, ProblemCode) = (_daily.Refusal(e), e.Code);
            Changed();
            return null;
        }
    }

    private void Edited()
    {
        (Problem, ProblemCode) = (null, "");
        Refresh();
    }

    internal void Refresh()
    {
        foreach (var entry in Entries ?? [])
            entry.Changed();
        Changed();
    }
}

/// <summary>Goods that customers bring back to this shop.</summary>
public sealed class RefundsModel(DailyWork daily) : Model
{
    private readonly Dictionary<Sale, RefundForm> _forms = [];
    private RefundFilter _filter;
    private object? _selected;

    private RefundDesk Desk => daily.Store.Refunds;

    public IReadOnlyList<Choice<RefundFilter>> Filters { get; } = [.. Enum.GetValues<RefundFilter>().Select(f => new Choice<RefundFilter>(f, daily["ref.filter." + f]))];
    public Choice<RefundFilter>? Filter
    {
        get => Filters.Single(f => f.Value == _filter);
        set
        {
            if (value is null)
                return;
            _filter = value.Value;
            Changed();
        }
    }
    public string Query
    {
        get;
        set
        {
            field = value;
            Changed();
        }
    } = "";

    public IReadOnlyList<RefundRow> Rows => [.. Found.Select(Row)];
    /// <summary>Only what the list shows can be chosen; otherwise the buttons would act on a sale that nobody sees.</summary>
    private object? Chosen => _selected is not null && Found.Contains(_selected) ? _selected : Found.FirstOrDefault();
    public RefundRow? SelectedRow
    {
        get => Chosen is { } paper ? Row(paper) : null;
        set
        {
            // The list reports null whenever it is filled again; that is not a choice of the person.
            if (value is null || value.Paper == Chosen)
                return;
            _selected = value.Paper;
            Changed();
        }
    }
    public Visibility NothingVisibility => ShowWhen(Rows.Count == 0);
    public Visibility DetailVisibility => ShowWhen(Chosen is not null);
    private Sale? Sale => Chosen as Sale;
    private Refund? Open => Sale is { } sale ? Desk.Open(sale) : null;

    public IReadOnlyList<Fact> Facts => Chosen switch
    {
        Sale s => [new(daily["ref.date"], Numbers.Date(s.Date)), new(daily["ord.seller"], s.Seller), new(daily["ord.total"], Numbers.Money(s.Total)), new(daily["ref.paidby"], daily.PaidBy(s))],
        Order o => [new(daily["ref.date"], Numbers.Date(o.Delivered!.Value)), new(daily["draft.customer"], o.Customer), new(daily["ord.total"], Numbers.Money(o.Total))],
        _ => [],
    };

    /// <summary>What stands in the way, or what was answered.</summary>
    public Notice? State
    {
        get
        {
            if (Chosen is Order)
                return new("Warning", daily["ref.order"]);
            if (Sale is not { } sale)
                return null;
            if (Open is { } open)
                return open.State == RefundState.Approved ? new("Success", daily.Format("ref.approvedby", daily.Store.Access[open.DecidedBy!].Name))
                    : daily.Whom(RefundDesk.Approval, open.By) is { Length: > 0 } names ? new("Neutral", daily.Format("ref.waiting", open.Number, names))
                    : new("Warning", daily["e.nobody"]);
            if (AllBack(sale))
                return new("Neutral", daily["ref.allback"]);
            return Desk.Of(sale).FirstOrDefault() is { State: RefundState.Refused } refused ? new("Danger", daily.Format("ref.refusedby", daily.Store.Access[refused.DecidedBy!].Name, refused.Number)) : null;
        }
    }
    public Visibility StateVisibility => ShowWhen(State is not null);

    // The request that waits
    public Visibility OpenVisibility => ShowWhen(Open is not null);
    public IReadOnlyList<AmountRow> OpenLines => Open is { } open ? [.. open.Lines.Select(l => new AmountRow($"{Numbers.Quantity(l.Quantity)} × {l.Item.Name}", "", Numbers.Money(l.Amount)))] : [];
    public string OpenReason => Open?.Reason ?? "";
    public string OpenTotal => Open is { } open ? Numbers.Money(open.Total) : "";
    public string OpenMethod => Open is { } open ? daily["pm." + open.Method] : "";
    public Visibility PayVisibility => ShowWhen(Open?.State == RefundState.Approved);
    public Visibility OpenCashVisibility => ShowWhen(Open is { State: RefundState.Approved, Method: PaymentMethod.Cash });

    // The new request
    public RefundForm? Form
    {
        get
        {
            if (Sale is not { } sale || Open is not null || AllBack(sale))
                return null;
            if (!_forms.TryGetValue(sale, out var form))
                _forms[sale] = form = new(daily, sale);
            return form;
        }
    }
    public Visibility FormVisibility => ShowWhen(Form is not null);
    private string Names => daily.Whom(RefundDesk.Approval, daily.Store.UserId);
    public string Need => Names.Length == 0 ? daily["e.nobody"] : daily.Format("ref.need", Names);

    public IReadOnlyList<AmountRow> Before => Sale is not { } sale ? [] : [.. Desk.Of(sale).Where(r => r.State == RefundState.Paid)
        .Select(r => new AmountRow($"{r.Document} · {Numbers.Date(r.Paid!.Value)}", $"{string.Join(", ", r.Lines.Select(l => $"{Numbers.Quantity(l.Quantity)} × {l.Item.Name}"))}. {r.Reason}", Numbers.Money(r.Total)))];
    public Visibility BeforeVisibility => ShowWhen(Before.Count > 0);

    public Notice? Problem { get; private set; }
    public Visibility ProblemVisibility => ShowWhen(Problem is not null);

    /// <returns>False when the request was refused and the form is still open.</returns>
    public bool Ask()
    {
        if (Form?.Ask() is not { } refund)
            return false;
        daily.Notify("Success", daily.Format("ref.sent", refund.Number, Names));
        daily.Refresh();
        return true;
    }

    public void Pay() => Do(refund =>
    {
        Desk.Pay(refund);
        daily.Returned(refund.Sale);
        daily.Notify("Success", daily.Format("ref.paid", refund.Document));
    }, "ref.pay");

    public void Withdraw() => Do(refund =>
    {
        Desk.Withdraw(refund);
        daily.Notify("Success", daily.Format("ref.withdrawn", refund.Number));
    }, "ref.withdraw");

    /// <summary>Neither step can be taken back, so it is asked about first.</summary>
    private void Do(Action<Refund> step, string question)
    {
        if (Open is not { } refund || !daily.Ask(new(daily[question], daily.Format(question + ".t", Numbers.Money(refund.Total), daily["pm." + refund.Method], refund.Number), daily[question], daily["cancel"])))
            return;
        try
        {
            step(refund);
        }
        catch (RefusedException e)
        {
            daily.Notify("Danger", daily.Refusal(e).Text);
        }
        daily.Refresh();
    }

    /// <summary>What was typed before the goods came back does not hold any more.</summary>
    internal void Forget(Sale sale) => _forms.Remove(sale);

    internal void Refresh()
    {
        foreach (var form in _forms.Values)
            form.Refresh();
        Changed();
    }

    private bool AllBack(Sale sale) => Enumerable.Range(0, sale.Lines.Count).All(i => Desk.Left(sale, i) == 0);

    /// <summary>Sales of this shop, and delivered orders, because a customer can come back with those goods too.</summary>
    private IEnumerable<object> Found => daily.Store.Sales.Where(s => s.Shop == daily.Store.Shop).Select(s => (Paper: (object)s, s.Date, Text: $"{s.Number} {string.Join(' ', s.Lines.Select(l => l.Item.Name))}", Open: Desk.Open(s) is not null))
        .Concat(daily.Store.Orders.Where(o => o.State == OrderState.Delivered).Select(o => (Paper: (object)o, Date: o.Delivered!.Value, Text: $"{o.Number} {o.Customer} {string.Join(' ', o.Lines.Select(l => l.Line.Item.Name))}", Open: false)))
        .Where(p => (_filter == RefundFilter.All || p.Open) && p.Text.Contains(Query.Trim(), StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(p => p.Date).Select(p => p.Paper);

    private RefundRow Row(object paper) => paper switch
    {
        Sale s => Row(s, s.Number, s.Lines, s.Date, s.Total, Desk.Open(s) is { } open ? (open.State == RefundState.Approved ? "Success" : "Warning", "rfs." + open.State)
            : AllBack(s) ? ("Success", "rfs.All") : Desk.Of(s).Any(r => r.State == RefundState.Paid) ? ("Neutral", "rfs.Part") : ("Neutral", "")),
        Order o => Row(o, o.Number, [.. o.Lines.Select(l => l.Line)], o.Delivered!.Value, o.Total, ("Neutral", "rfs.Order")),
        _ => throw new InvalidOperationException(),
    };

    private RefundRow Row(object paper, string number, IReadOnlyList<Line> lines, DateOnly date, decimal total, (string Kind, string Status) state) =>
        new(paper, number, string.Join(", ", lines.Select(l => l.Item.Name)), Numbers.Date(date), Numbers.Money(total), state.Kind, state.Status.Length > 0 ? daily[state.Status] : "");
}
