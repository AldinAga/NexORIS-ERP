using NexORIS.Demo;

namespace NexORIS.Prototype.Tests;

/// <summary>Nobody in a shop returns money alone.</summary>
public class RefundTests
{
    private readonly Store _store = DemoCompany.Create(Repo.Permissions);
    private RefundDesk Desk => _store.Refunds;

    private Item Item(string code) => _store.Items.Single(i => i.Code == code);
    private static string Refusal(Action action) => Assert.Throws<RefusedException>(action).Code;
    private void As(string user) => _store.UserId = user;
    private Sale Sold(Dictionary<PaymentMethod, decimal> payments, params Line[] lines)
    {
        _store.Sell(lines, payments);
        return _store.Sales[0];
    }
    private Sale Sold(params Line[] lines) => Sold(new Dictionary<PaymentMethod, decimal> { [PaymentMethod.Card] = _store.Priced(lines).Sum(l => l.Total) }, lines);
    private static Dictionary<int, decimal> Take(params (int Index, decimal Quantity)[] lines) => lines.ToDictionary(l => l.Index, l => l.Quantity);
    private void Finish(Refund refund)
    {
        var user = _store.UserId;
        As("direktor");
        Desk.Answer(refund, true);
        As(user);
        Desk.Pay(refund);
    }

    [Theory]
    [InlineData("direktor")]
    [InlineData("zamenik")]
    public void Money_and_goods_move_only_after_the_director_or_a_deputy_approves(string approver)
    {
        var item = Item("300303");
        var sale = Sold(new Line(item, 2), new Line(Item("900001"), 1));
        var before = _store.Stock(item, _store.Shop).OnHand;
        var refund = Desk.Ask(sale, Take((0, 1), (1, 1)), " Boja ", PaymentMethod.Card);
        Assert.Equal((19_800 + 3_500, "Boja", RefundState.Waiting, false), (refund.Total, refund.Reason, refund.State, refund.Otherwise));
        Assert.Equal("ref.state", Refusal(() => Desk.Pay(refund)));
        foreach (var other in new[] { "prodavac-1", "sef-salona", "menadzer", "superadmin" })
        {
            As(other);
            Assert.Equal("permission", Refusal(() => Desk.Answer(refund, true)));
        }
        As(approver);
        Desk.Answer(refund, true);
        Assert.Equal("ref.state", Refusal(() => Desk.Answer(refund, false)));
        Assert.Equal(before, _store.Stock(item, _store.Shop).OnHand);
        As("prodavac-1");
        Desk.Pay(refund);
        Assert.Equal((before + 1, RefundState.Paid, approver), (_store.Stock(item, _store.Shop).OnHand, refund.State, refund.DecidedBy));
        Assert.Equal(refund.Document, _store.Ledger(item, _store.Shop)[^1].Movement.Document);
        Assert.Equal("ref.state", Refusal(() => Desk.Pay(refund)));
    }

    [Fact]
    public void Director_asks_a_deputy()
    {
        As("direktor");
        var refund = Desk.Ask(Sold(new Line(Item("300303"), 1)), Take((0, 1)), "Boja", PaymentMethod.Card);
        Assert.Equal(["zamenik"], Desk.Approvers.Select(u => u.Id));
        Assert.Equal("own", Refusal(() => Desk.Answer(refund, true)));
        _store.Access.Switch("superadmin", "zamenik", RefundDesk.Approval, false);
        Desk.Withdraw(refund);
        Assert.Equal("nobody", Refusal(() => Desk.Ask(refund.Sale, Take((0, 1)), "Boja", PaymentMethod.Card)));
    }

    [Fact]
    public void One_receipt_has_one_open_request_and_never_gives_more_than_was_sold()
    {
        var sale = Sold(new Line(Item("300302"), 4), new Line(Item("500501"), 1));
        Assert.Equal("ref.empty", Refusal(() => Desk.Ask(sale, Take((0, 0), (1, 0)), "Boja", PaymentMethod.Card)));
        Assert.Equal("ref.quantity", Refusal(() => Desk.Ask(sale, Take((0, 5)), "Boja", PaymentMethod.Card)));
        Assert.Equal("ref.quantity", Refusal(() => Desk.Ask(sale, Take((0, 2), (1, -1)), "Boja", PaymentMethod.Card)));
        Assert.Equal("ref.reason", Refusal(() => Desk.Ask(sale, Take((0, 1)), " ", PaymentMethod.Card)));
        var first = Desk.Ask(sale, Take((0, 3)), "Boja", PaymentMethod.Card);
        Assert.Equal("ref.open", Refusal(() => Desk.Ask(sale, Take((1, 1)), "Boja", PaymentMethod.Card)));
        Finish(first);
        Assert.Equal((1, 1), (Desk.Left(sale, 0), Desk.Left(sale, 1)));
        Assert.Equal("ref.quantity", Refusal(() => Desk.Ask(sale, Take((0, 2)), "Boja", PaymentMethod.Card)));

        var second = Desk.Ask(sale, Take((0, 1)), "Boja", PaymentMethod.Card);
        As("zamenik");
        Desk.Answer(second, false);
        As("prodavac-1");
        Assert.Equal("ref.state", Refusal(() => Desk.Pay(second)));
        var third = Desk.Ask(sale, Take((0, 1), (1, 1)), "Boja", PaymentMethod.Card);
        Finish(third);
        Assert.Equal(sale.Total, first.Total + third.Total);
    }

    /// <summary>The price does not divide: parts are rounded, the sum is not lost.</summary>
    [Fact]
    public void Parts_add_up_to_what_was_charged()
    {
        As("sef-salona");
        var odd = Item("500501") with { Price = 333.33m };
        var sale = Sold(new Line(odd, 3, 4.99m));
        var sum = 0m;
        for (var i = 0; i < 3; i++)
        {
            var refund = Desk.Ask(sale, Take((0, 1)), "Boja", PaymentMethod.Card);
            Finish(refund);
            sum += refund.Total;
        }
        Assert.Equal(sale.Total, sum);
        Assert.NotEqual(sale.Total, 3 * (sale.Lines[0] with { Quantity = 1 }).Total);
    }

    [Fact]
    public void Customer_gets_back_the_price_after_the_quantity_discount()
    {
        var sale = Sold(new Line(Item("100101"), 3)); // 356.700, so 4 % is off.
        Assert.Equal(114_144, Desk.Ask(sale, Take((0, 1)), "Boja", PaymentMethod.Card).Total);
    }

    [Fact]
    public void Another_way_of_returning_the_money_is_marked_for_the_approver()
    {
        // 23.550 are due: 20.000 on the card, and 5.000 in cash with 1.450 of change.
        var sale = Sold(new Dictionary<PaymentMethod, decimal> { [PaymentMethod.Cash] = 5_000, [PaymentMethod.Card] = 20_000 }, new Line(Item("300303"), 1), new Line(Item("500501"), 3, 0));
        Assert.Equal(23_550, sale.Payments.Sum(p => p.Amount));
        Assert.True(Desk.Otherwise(sale, PaymentMethod.Cash, 3_550.01m));
        Assert.False(Desk.Otherwise(sale, PaymentMethod.Cash, 3_550));
        Assert.True(Desk.Otherwise(sale, PaymentMethod.Transfer, 1));
        Assert.True(Desk.Ask(sale, Take((0, 1)), "Boja", PaymentMethod.Cash).Otherwise);
    }

    [Fact]
    public void Only_the_shop_that_sold_returns_the_money_and_colleagues_can_finish()
    {
        var refund = Desk.Ask(Sold(new Line(Item("300303"), 1)), Take((0, 1)), "Boja", PaymentMethod.Card);
        As("direktor");
        Desk.Answer(refund, true);
        As("prodavac-2");
        Assert.Equal("ref.shop", Refusal(() => Desk.Pay(refund)));
        Assert.Equal("ref.shop", Refusal(() => Desk.Withdraw(refund)));
        As("obracun");
        Assert.Equal("permission", Refusal(() => Desk.Pay(refund)));
        As("sef-salona");
        Desk.Pay(refund);
    }

    [Fact]
    public void Withdrawn_approval_does_not_hold_any_more()
    {
        var refund = Desk.Ask(Sold(new Line(Item("300303"), 1)), Take((0, 1)), "Boja", PaymentMethod.Card);
        As("direktor");
        Desk.Answer(refund, true);
        As("prodavac-1");
        Desk.Withdraw(refund);
        Assert.Equal("ref.state", Refusal(() => Desk.Pay(refund)));
        Assert.Equal(1, Desk.Left(refund.Sale, 0));
    }

    [Fact]
    public void Discounts_and_refunds_share_one_row_of_numbers()
    {
        var discount = _store.AskForDiscount([new(Item("300303"), 1, 10)]);
        var refund = Desk.Ask(_store.Sales[0], Take((0, 1)), "Boja", PaymentMethod.Card);
        Assert.NotEqual(discount.Number, refund.Number);
        Assert.True(string.CompareOrdinal(discount.Number, refund.Number) < 0);
    }
}
