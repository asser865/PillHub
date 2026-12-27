// For somebody new: a short tour when the window is first opened, and the question a pill needs answered before it can
// show anything right.
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

partial class HubWindow
{
    static readonly string[][] Steps =
    {
        new[] { "Switch on what you want", "Your pills are listed at the left. Turn on a pill's switch and it appears on your taskbar. Choose a pill in the list to change its settings." },
        new[] { "Put it where you like", "Drag a pill left or right along the taskbar. Right-click it for its menu: \u201CLock position\u201D keeps it exactly there." },
        new[] { "Short on room? Pills can share a place", "Drag a pill onto the middle of another and hold until a ring shows. Turn the mouse wheel or click the two dots to change pills. To take one out, double-click it, keep holding and drag. On a full taskbar they share by themselves." },
        new[] { "That is all", "Click a pill to open it. The Pill Hub icon beside the clock opens this window again, and you are told when there is an update. You can see this tour again in Hub settings." }
    };

    bool touring;

    public void ShowTour() { ShowStep(0); }

    void ShowStep(int at)
    {
        var box = new StackPanel();
        box.Children.Add(Text((at + 1) + " of " + Steps.Length, 12, "Muted", false));
        var title = Text(Steps[at][0], 20, "Ink", false);
        title.Margin = new Thickness(0, 2, 0, 0);
        box.Children.Add(title);
        box.Children.Add(Scene(at));
        var words = Text(Steps[at][1], 14, "Muted", false);
        words.LineHeight = 21;
        words.MinHeight = 84; // the buttons stay where they are from step to step
        words.VerticalAlignment = VerticalAlignment.Top;
        words.Margin = new Thickness(0, 0, 0, 16);
        box.Children.Add(words);

        var line = new DockPanel { LastChildFill = false };
        bool last = at == Steps.Length - 1;
        var next = Button(last ? "Done" : "Next", "Main", delegate { if (last) Uncover(); else ShowStep(at + 1); });
        line.Children.Add(To(next, Dock.Right));
        if (at > 0)
        {
            var back = Button("Back", "Plain", delegate { ShowStep(at - 1); });
            back.Margin = new Thickness(0, 0, 8, 0);
            line.Children.Add(To(back, Dock.Right));
        }
        if (!last) line.Children.Add(To(Button("Skip", "Plain", delegate { Uncover(); }), Dock.Left));
        box.Children.Add(line);
        touring = true;
        Cover(box, next);
    }

    // a piece of a taskbar with the real pictures of the pills, showing what the words say
    FrameworkElement Scene(int at)
    {
        var pills = new List<FrameworkElement>();
        foreach (var w in hub.Widgets)
            foreach (var p in w.M.Parts)
            {
                var picture = p.Preview == null ? null : Picture(System.IO.Path.Combine(w.Folder, p.Preview));
                if (picture != null) pills.Add(new Image { Source = picture, Height = 36, Margin = new Thickness(6, 0, 6, 0) });
            }
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var first = pills.Count > 0 ? pills[0] : new Border { Width = 120, Height = 36 };
        if (at == 0)
        {
            var on = new CheckBox { Style = (Style)Resources["Switch"], IsChecked = true, IsHitTestVisible = false, Focusable = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            on.Resources.MergedDictionaries.Add(onDesk); // the colours that can be read on something dark
            AutomationProperties.SetName(on, "A switch that is on");
            row.Children.Add(on);
            row.Children.Add(first);
        }
        else if (at == 1)
        {
            row.Children.Add(Arrow("\uE76B"));
            row.Children.Add(first);
            row.Children.Add(Arrow("\uE76C"));
        }
        else if (at == 2)
        {
            var ring = new Border { Child = first, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(22), Padding = new Thickness(2) };
            ring.SetResourceReference(Border.BorderBrushProperty, "Accent");
            row.Children.Add(ring);
            var dots = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            foreach (double seen in new[] { 1, 0.4 })
            {
                var dot = new Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 2, 0, 2), Opacity = seen };
                dot.SetResourceReference(Shape.FillProperty, "SlotInk");
                dots.Children.Add(dot);
            }
            row.Children.Add(dots);
        }
        else foreach (var pill in pills) { pill.Margin = new Thickness(6, 4, 6, 4); row.Children.Add(pill); }
        var strip = new Border { Child = row, MinHeight = 96, CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Margin = new Thickness(0, 16, 0, 14) };
        strip.SetResourceReference(Border.BackgroundProperty, "Slot");
        return strip;
    }

    TextBlock Arrow(string glyph)
    {
        var sign = Sign(glyph, 16);
        sign.Margin = new Thickness(10, 0, 10, 0);
        sign.SetResourceReference(TextBlock.ForegroundProperty, "SlotInk");
        return sign;
    }

    // ---- what a pill has to be told once ----

    // The settings that are asked for and were never saved: none for a pill that was set up before.
    List<Setting> Asked(Widget w, Part part)
    {
        var all = w.M.Settings.FindAll(delegate(Setting s) { return part.SetupKeys.Contains(s.Key) && (s.Part == null || s.Part == part.Id); });
        return all.Exists(delegate(Setting s) { return !SettingsFile.Has(w.Folder, s); }) ? all : new List<Setting>();
    }

    void AskSetup(Widget w, Part part, List<Setting> asked)
    {
        var values = new Dictionary<Setting, string>();
        var box = new StackPanel();
        box.Children.Add(Text(part.SetupTitle, 20, "Ink", false));
        var words = Text(part.SetupText, 14, "Muted", false);
        words.LineHeight = 21;
        words.Margin = new Thickness(0, 8, 0, 16);
        box.Children.Add(words);
        foreach (var s in asked)
        {
            var setting = s;
            values[s] = ValueOf(w, s);
            var name = Text(s.Label, 13, "Ink", false);
            name.Margin = new Thickness(0, 0, 0, 6);
            box.Children.Add(name);
            var control = Editor(s, values[s], false, delegate(string v) { values[setting] = v; });
            AutomationProperties.SetName(control, s.Label);
            control.Margin = new Thickness(0, 0, 0, 18);
            box.Children.Add(control);
        }
        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        line.Children.Add(Button("Later", "Plain", delegate { Uncover(); }));
        var save = Button("Save", "Main", delegate
        {
            Uncover();
            foreach (var pair in values) QueueValue(w, pair.Key, pair.Value);
            Flush();
        });
        save.Margin = new Thickness(8, 0, 0, 0);
        line.Children.Add(save);
        box.Children.Add(line);
        Cover(box, save);
    }
}
