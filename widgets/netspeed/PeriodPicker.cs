// The short list that drops down beside a data limit: by day, week or month. It opens inside the panel, so that no window of
// its own takes the keyboard away and closes the panel.
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

sealed class PeriodPicker
{
    public readonly Border Button;                       // shows the choice; goes into the line of the limit
    public readonly Border List;                         // the three, under that line
    public readonly StackPanel Choices = new StackPanel();
    Period current;

    // "turned": told when the list opens or closes, so that a panel that draws itself again can keep it as it was
    public PeriodPicker(Period chosen, string name, bool open, Action<Period> picked, Action<bool> turned)
    {
        current = chosen;
        var label = Ui.Text(Periods.Names[(int)current], 12, Ui.Ink);
        var sign = Ui.Glyph("\uE70D", 8, Ui.Muted);
        sign.Margin = new Thickness(7, 2, 0, 0);
        var face = new StackPanel { Orientation = Orientation.Horizontal };
        face.Children.Add(label);
        face.Children.Add(sign);

        List = new Border { Child = Choices, Background = Ui.Raised, CornerRadius = new CornerRadius(8), Padding = new Thickness(3), Margin = new Thickness(0, 4, 0, 0),
            Width = 112, HorizontalAlignment = HorizontalAlignment.Left, Visibility = open ? Visibility.Visible : Visibility.Collapsed };

        Action<bool> turn = null;
        Action fill = delegate
        {
            Choices.Children.Clear();
            foreach (Period each in new[] { Period.Day, Period.Week, Period.Month })
            {
                var period = each;
                var choice = Ui.Button(Ui.Text(Periods.Names[(int)period], 12, Ui.Ink), delegate
                {
                    turn(false);
                    if (period == current) return;
                    current = period;
                    label.Text = Periods.Names[(int)current];
                    picked(current);
                }, period == current ? Ui.Selected : Brushes.Transparent);
                Keys(choice, Periods.Names[(int)period]);
                Choices.Children.Add(choice);
            }
        };
        turn = delegate(bool down)
        {
            if (down) fill();
            List.Visibility = down ? Visibility.Visible : Visibility.Collapsed;
            turned(down);
        };
        if (open) fill();

        Button = Ui.Button(face, delegate { turn(List.Visibility != Visibility.Visible); }, Ui.Raised);
        Button.Padding = new Thickness(9, 3, 9, 4);
        Keys(Button, name);
    }

    // reached with Tab, and pressed with Enter or the space bar
    static void Keys(Border button, string name)
    {
        AutomationProperties.SetName(button, name);
        button.Focusable = true;
        button.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Space) return;
            e.Handled = true;
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        };
    }
}
