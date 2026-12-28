// "Report a problem": three questions, what goes along, and the whole text before it leaves this PC.
using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

partial class HubWindow
{
    readonly string[] told = { "", "", "" }; // kept while the window is open, also when another page is looked at
    bool withFacts = true;
    string number, facts;

    public void ShowReport() { Go(Place.Report); }

    void ReportPage()
    {
        if (shown == "report") return; // nothing on it changes by itself, and what is being typed stays
        Clear("report");
        number = number ?? Report.NewNumber();
        facts = Report.Facts(hub);
        var back = Button("", "Plain", delegate { Go(Place.Hub, "Help"); });
        back.Content = Signed("\uE72B", "Help", 13);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Margin = new Thickness(0, 0, 0, 16);
        AutomationProperties.SetName(back, "Back to Help");
        head.Children.Add(back);

        var whole = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 260, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 12 };
        AutomationProperties.SetName(whole, "The whole report");
        Action again = delegate { whole.Text = Report.Write(number, told[0], told[1], told[2], withFacts ? facts : null); };

        var ask = Group("Report a problem", "Say what went wrong, in your own words. Nothing is sent from here by itself: you read the whole text, then you decide where it goes.");
        var names = new[] { "What happened?", "What did you expect?", "What did you do before it happened?" };
        for (int i = 0; i < names.Length; i++)
        {
            int n = i;
            var box = new TextBox { Text = told[i], AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 58, MaxHeight = 160, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
            AutomationProperties.SetName(box, names[i]);
            box.TextChanged += delegate { told[n] = box.Text; again(); };
            var name = Text(names[i], 14, "Ink", false);
            name.Margin = new Thickness(0, 0, 0, 7);
            var both = new StackPanel();
            both.Children.Add(name);
            both.Children.Add(box);
            Put(ask, both);
        }

        var along = Group("What goes along", "It helps to find the fault.");
        var facts2 = new CheckBox { Style = (Style)Resources["Switch"], IsChecked = withFacts };
        OnTurn(facts2, delegate(bool on) { withFacts = on; again(); });
        Put(along, Line("Facts about this PC", "The versions of Windows, Pill Hub and your pills, and the last lines of Pill Hub's log. Your name, folders, mail addresses and keys are taken out.", facts2, false));

        var text = Group("The whole report", "This is all of it. Read it before you give it to anybody. Its number is " + number + ".");
        Put(text, whole);
        var buttons = new WrapPanel();
        var copy = Button("Copy", "Main", null);
        copy.Click += delegate
        {
            try { Clipboard.SetDataObject(whole.Text, true); copy.Content = "Copied"; }
            catch (System.Runtime.InteropServices.ExternalException) { Say("It was not copied", "Another program is using the clipboard. Try again."); }
        };
        var save = Button("Save as a file", "Plain", delegate { SaveReport(whole.Text); });
        var open = Button("Open the page for reports", "Plain", delegate { Open(Report.Page); });
        save.Margin = open.Margin = new Thickness(8, 0, 0, 0);
        foreach (var b in new[] { copy, save, open }) buttons.Children.Add(b);
        Put(text, buttons);
        var note = Text("Copy the report, open the page and paste it there. That page is public, so everybody can read what you paste, with your GitHub name beside it. It asks you to sign in to GitHub first.", 12, "Muted", false);
        Put(text, note);
        again();
    }

    void SaveReport(string text)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = number + ".txt", Filter = "Text|*.txt" };
        if (dialog.ShowDialog(this) != true) return;
        try { File.WriteAllText(dialog.FileName, text, Encoding.UTF8); }
        catch (IOException e) { Say("The report was not saved", e.Message); }
        catch (UnauthorizedAccessException e) { Say("The report was not saved", e.Message); }
    }
}
