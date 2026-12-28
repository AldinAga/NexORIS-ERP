using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NexORIS.Desktop.Daily;

public partial class RefundsView : UserControl
{
    public RefundsView() => InitializeComponent();

    private RefundsModel Model => ((Shell)DataContext).Daily.Refunds;

    internal bool Handle(Key key)
    {
        if (key == Key.F2)
            Query.Focus();
        return key == Key.F2;
    }

    private void Ask(object sender, RoutedEventArgs e)
    {
        if (Model.Ask())
            List.Focus();
        else if (Model.Form is { } form)
            (form.ProblemCode == "ref.reason" ? Reason : Entries.ItemContainerGenerator.ContainerFromIndex(form.Wrong).FindField())?.Focus();
    }

    private void Pay(object sender, RoutedEventArgs e) => Step(Model.Pay);
    private void Withdraw(object sender, RoutedEventArgs e) => Step(Model.Withdraw);

    /// <summary>The button of a finished step disappears, so the cursor goes back to the list.</summary>
    private void Step(Action step)
    {
        step();
        if (((UIElement)Keyboard.FocusedElement ?? this) is { IsVisible: false } or RefundsView)
            List.Focus();
    }

    private void SelectText(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();
}
