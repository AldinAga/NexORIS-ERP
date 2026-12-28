using System.Windows;
using NexORIS.Core;
using NexORIS.Demo;

namespace NexORIS.Desktop.Daily;

/// <summary>Stands under the total of a basket or an order whose discount somebody else has to approve.</summary>
public sealed class DiscountGate(DailyWork daily, Func<IReadOnlyList<Line>> lines) : Model
{
    private bool Needed => daily.Store.NeedsApproval(lines());
    private DiscountRequest? Request => Needed ? daily.Store.Request(lines()) : null;

    public Visibility NoticeVisibility => ShowWhen(Needed);
    public Visibility AskVisibility => ShowWhen(Needed && Request is null or { State: RequestState.Refused });
    public string AskName => daily["gate.ask"];
    private string Names => daily.Whom("discount.approve", daily.Store.UserId);
    private string Need => Names.Length == 0 ? daily["e.nobody"] : daily.Format("gate.need", Names);
    public Notice? Notice => !Needed ? null : Request is not { } request ? new("Warning", daily.Store.OwnDiscount > 0 ? $"{daily.Format("gate.over", Numbers.Quantity(daily.Store.OwnDiscount))} {Need}" : Need)
        : new(request.State switch { RequestState.Approved => "Success", RequestState.Refused => "Danger", _ => "Neutral" },
            daily.Format("gate." + request.State, request.Number, request.DecidedBy is { } by ? daily.Store.Access[by].Name : ""));

    public void Ask()
    {
        try
        {
            var request = daily.Store.AskForDiscount(lines());
            daily.Notify("Success", daily.Format("gate.sent", request.Number, Names));
        }
        catch (RefusedException e)
        {
            daily.Notify("Danger", daily.Refusal(e).Text);
        }
        daily.Refresh();
    }
}

/// <param name="Own">Who answers the request of the present user; empty when it is somebody else's.</param>
/// <param name="Reply">Takes the answer and returns the text of the notification.</param>
public sealed record RequestRow(string Number, string Title, IReadOnlyList<string> Lines, string Remark, IReadOnlyList<Fact> Facts, bool Waiting, string Own, string Kind, string Status, string YesName, string NoName, Func<bool, string> Reply)
{
    public Visibility RemarkVisibility => Remark.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility OwnVisibility => Own.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AnswerVisibility => Own.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
    public override string ToString() => Title;
}

/// <summary>What sellers ask of the director and the deputies. Each kind is shown to those who may answer it.</summary>
public sealed class RequestsModel(DailyWork daily) : Model
{
    /// <summary>Oldest first. Both kinds share one row of numbers.</summary>
    private IEnumerable<RequestRow> All => (daily.Store.May("discount.approve") ? daily.Store.Requests.Select(Row) : [])
        .Concat(daily.Store.May(RefundDesk.Approval) ? daily.Store.Refunds.All.Select(Row) : []).OrderBy(r => r.Number, StringComparer.Ordinal);
    public IReadOnlyList<RequestRow> Waiting => [.. All.Where(r => r.Waiting)];
    public IReadOnlyList<RequestRow> Answered => [.. All.Where(r => !r.Waiting).Reverse()];
    public Visibility NothingVisibility => ShowWhen(Waiting.Count == 0);
    public Visibility AnsweredVisibility => ShowWhen(Answered.Count > 0);

    public void Answer(RequestRow row, bool approve)
    {
        try
        {
            daily.Notify("Success", row.Reply(approve));
        }
        catch (RefusedException e)
        {
            daily.Notify("Danger", daily.Refusal(e).Text);
        }
        daily.Refresh();
    }

    private RequestRow Row(DiscountRequest r)
    {
        var (before, after) = (r.Basket.Sum(l => (l with { Discount = 0 }).Total), r.Basket.Sum(l => l.Total));
        var title = $"{daily["req.discount"]} · {daily.Store.Access[r.By].Name} · {r.Number} · {Numbers.Date(r.Date)}";
        IEnumerable<string> lines = r.Basket.Select(l => daily.Format(l.Discount > 0 ? "req.line" : "req.line.full", Numbers.Quantity(l.Quantity), l.Item.Name, Numbers.Quantity(l.Discount)));
        if (daily.Quantitative(r.QuantityPercent) is { Length: > 0 } quantity)
            lines = lines.Append(quantity);
        var kind = r.State switch { RequestState.Refused => "Danger", RequestState.Used => "Neutral", _ => "Success" };
        return Row(r.Number, r.By, "discount.approve", title, [.. lines], "", [new(daily["req.before"], Numbers.Money(before)), new(daily["req.after"], Numbers.Money(after)), new(daily["req.less"], Numbers.Money(before - after))],
            r.State == RequestState.Waiting, kind, "rs." + r.State, approve =>
            {
                daily.Store.Answer(r, approve);
                return daily.Format(approve ? "req.approved" : "req.refused", r.Number);
            });
    }

    private RequestRow Row(Refund r)
    {
        IEnumerable<string> lines = [daily.Format("ref.of", r.Sale.Number, Numbers.Date(r.Sale.Date), r.Sale.Shop.Name), .. r.Lines.Select(l => $"{Numbers.Quantity(l.Quantity)} × {l.Item.Name}, {Numbers.Money(l.Amount)}"), $"{daily["ref.reason"]}: {r.Reason}"];
        return Row(r.Number, r.By, RefundDesk.Approval, $"{daily["nav.refunds"]} · {daily.Store.Access[r.By].Name} · {r.Number} · {Numbers.Date(r.Date)}", [.. lines], r.Otherwise ? daily["ref.otherwise"] : "",
            [new(daily["ref.total"], Numbers.Money(r.Total)), new(daily["ref.method"], daily["pm." + r.Method]), new(daily["ref.sale"], Numbers.Money(r.Sale.Total)), new(daily["ref.paidby"], daily.PaidBy(r.Sale))],
            r.State == RefundState.Waiting, r.State switch { RefundState.Refused => "Danger", RefundState.Approved or RefundState.Paid => "Success", _ => "Neutral" }, "rfs." + r.State, approve =>
            {
                daily.Store.Refunds.Answer(r, approve);
                return daily.Format(approve ? "ref.approved" : "ref.refused", r.Number);
            });
    }

    private RequestRow Row(string number, string by, string permission, string title, IReadOnlyList<string> lines, string remark, IReadOnlyList<Fact> facts, bool waiting, string kind, string status, Func<bool, string> reply) =>
        new(number, title, lines, remark, facts, waiting, by != daily.Store.UserId ? "" : daily.Whom(permission, by) is { Length: > 0 } names ? daily.Format("req.own", names) : daily["e.nobody"], kind, waiting ? "" : daily[status], $"{daily["req.yes"]}, {number}", $"{daily["req.no"]}, {number}", reply);
}

public sealed record UserRow(UserAccount User, string Name, string Title, Visibility BlockedVisibility)
{
    public override string ToString() => $"{Name}, {Title}";
}

/// <summary>A switch asks the rules first; when they refuse, it goes back to where it was.</summary>
/// <param name="spoken">For a screen reader, which does not see what the switch stands next to.</param>
public sealed class SwitchRow(string name, string text, string spoken, Func<bool> on, Action<bool> turn) : Model
{
    public string Name => name;
    public string Text => text;
    public string Spoken => spoken;
    public bool On
    {
        get => on();
        set => turn(value);
    }
}

public sealed class PackageCard(string name, Func<string> count, SwitchRow all, IReadOnlyList<SwitchRow> permissions) : Model
{
    public string Name => name;
    public string Count => count();
    public SwitchRow All => all;
    /// <summary>For a package of one, it would be the same switch twice.</summary>
    public Visibility AllVisibility => ShowWhen(permissions.Count > 1);
    public IReadOnlyList<SwitchRow> Permissions => permissions;

    internal void Refresh()
    {
        Changed();
        foreach (var row in permissions.Append(all))
            row.Changed();
    }
}

/// <summary>The SuperAdministrator decides here who may do what.</summary>
public sealed class UsersModel : Model
{
    private const int Latest = 6;
    private readonly DailyWork _daily;
    private string _selected;

    public UsersModel(DailyWork daily)
    {
        (_daily, _selected) = (daily, daily.Store.Access.Users[0].Id);
        (Active, Packages) = Switches();
    }

    private AccessBook Access => _daily.Store.Access;
    private UserAccount Chosen => Access[_selected];

    public IReadOnlyList<UserRow> Users => [.. Access.Users.Select(Row)];
    public UserRow? SelectedUser
    {
        get => Row(Chosen);
        set
        {
            // The list reports null whenever it is filled again; that is not a choice of the person.
            if (value is null || value.User.Id == _selected)
                return;
            _selected = value.User.Id;
            (Active, Packages) = Switches();
            Changed();
        }
    }
    public string Name => Chosen.Name;
    public string Facts => $"{Chosen.Title} · {Chosen.Email}";
    /// <summary>The same objects stay while a person is shown, so that the keyboard stays on the switch that was pressed.</summary>
    public SwitchRow Active { get; private set; }
    public IReadOnlyList<PackageCard> Packages { get; private set; }

    public IReadOnlyList<string> History => [.. Access.Changes.Reverse().Take(Latest).Select(c =>
        $"{c.At.ToLocalTime():HH:mm} · {Access[c.By].Name} · {Access[c.User].Name}: {_daily[c.Subject == AccessBook.ActiveSubject ? "usr.activeword" : "perm." + c.Subject]}, {_daily[c.On ? "usr.on" : "usr.off"]}")];
    public Visibility NoHistoryVisibility => ShowWhen(Access.Changes.Count == 0);

    internal void Refresh()
    {
        Active.Changed();
        foreach (var package in Packages)
            package.Refresh();
        Changed();
    }

    private (SwitchRow, IReadOnlyList<PackageCard>) Switches()
    {
        var user = _selected;
        PackageCard Card(PermissionPackage package)
        {
            int On() => package.Permissions.Count(Access[user].Permissions.Contains);
            var name = _daily["pkg." + package.Id];
            return new(name, () => _daily.Format("usr.count", On(), package.Permissions.Count),
                new(_daily["usr.package"], "", $"{_daily["usr.package"]}, {name}, {Name}", () => On() == package.Permissions.Count, on => Turn(() => Access.SwitchPackage(_daily.Store.UserId, user, package.Id, on))),
                [.. package.Permissions.Select(p => new SwitchRow(_daily["perm." + p], _daily.Format($"perm.{p}.t", Numbers.Quantity(_daily.Store.DiscountLimit)), $"{_daily["perm." + p]}, {Name}", () => Access[user].Permissions.Contains(p),
                    on => Turn(() => Access.Switch(_daily.Store.UserId, user, p, on))))]);
        }
        return (new(_daily["usr.active"], "", $"{_daily["usr.active"]}, {Name}", () => Access[user].Active, on => Turn(() => Access.SetActive(_daily.Store.UserId, user, on))), [.. Access.Catalog.Packages.Select(Card)]);
    }

    private static UserRow Row(UserAccount user) => new(user, user.Name, user.Title, ShowWhen(!user.Active));

    private void Turn(Action change)
    {
        try
        {
            change();
        }
        catch (AccessRefusedException e)
        {
            _daily.Notify("Danger", _daily["e." + e.Code]);
        }
        _daily.Refresh();
    }
}
