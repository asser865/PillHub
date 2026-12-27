// Net speed's data limits, by the day, the week or the month: when a card comes, how seldom Windows is asked, and pictures of the new parts of the panels.
// Windows is not asked about any app here: the figures are given. Built together with the files of the pill.
//   LimitTest.exe [folder for the pictures]
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class LimitTest
{
    const long MB = 1024 * 1024, GB = 1024 * MB;
    const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    static int bad, done;

    static void True(bool ok, string what)
    {
        done++;
        if (ok) return;
        bad++;
        Console.WriteLine("FAIL  " + what);
    }

    static int asked;
    static bool broken;
    static readonly Dictionary<string, long> used = new Dictionary<string, long>();

    static readonly List<Period> stretches = new List<Period>(); // what was asked for

    static LimitWatch Watch()
    {
        return new LimitWatch(delegate(Period period)
        {
            asked++;
            stretches.Add(period);
            if (broken) throw new InvalidOperationException("Windows does not answer");
            return new Dictionary<string, long>(used);
        }, delegate(Action work) { work(); });
    }

    static readonly DateTime July = new DateTime(2030, 7, 10), August = new DateTime(2030, 8, 1);
    static SortedDictionary<string, long[]> usage = Store.Empty();

    static void Clean()
    {
        foreach (var file in new[] { Limits.AppsFile, Limits.ToldFile, Limits.PeriodFile, UseMeter.KeptFile(Period.Day), UseMeter.KeptFile(Period.Week), UseMeter.KeptFile(Period.Month), Path.Combine(Store.Folder, "limit.txt") }) File.Delete(file);
    }

    static void Numbers()
    {
        True(Limits.Megabytes("") == 0 && Limits.Megabytes("0") == 0, "empty and nought are no limit");
        True(Limits.Megabytes("5") == 5120 && Limits.Megabytes(" 0.5 ") == 512 && Limits.Megabytes("0,5") == 512, "gigabytes, with a point or a comma");
        True(Limits.Megabytes("0.0001") == 1, "a very small one is still a limit");
        foreach (var wrong in new[] { "abc", "-1", "1e3", "200000", "1.000,5" }) True(Limits.Megabytes(wrong) == -1, "not a number: " + wrong);
        True(Limits.Gigabytes(512) == "0.5" && Limits.Gigabytes(5120) == "5", "and back again");
    }

    static void Files()
    {
        Clean();
        True(Limits.Apps().Count == 0, "no file, no limits");
        True(Limits.SetApp("Browser", 1024) && Limits.SetApp("Player of films", 2048), "saved");
        True(Limits.Apps().Count == 2 && Limits.Apps()["browser"].Megabytes == 1024 && Limits.Apps()["browser"].Period == Period.Month, "read back, however the name is written");
        True(Limits.SetApp("Browser", 0) && Limits.Apps().Count == 1, "nought takes one away");
        File.AppendAllText(Limits.AppsFile, "nonsense\r\nNo number\tx\r\nBelow\t-5\r\n");
        True(Limits.Apps().Count == 1, "a damaged line is left out");
        True(Limits.SetApp("Browser", 500, Period.Week) && Limits.SetApp("Updater", 100, Period.Day), "saved by the week and by the day");
        var kept = Limits.Apps();
        True(kept["Browser"].Period == Period.Week && kept["Browser"].Megabytes == 500 && kept["Updater"].Period == Period.Day && kept["Player of films"].Period == Period.Month, "each keeps its own");
        True(File.ReadAllText(Limits.AppsFile).Contains("Player of films\t2048\r\n"), "a monthly one is written as before");
        True(Limits.AllPeriod() == Period.Month, "no file: the month");
        Limits.SetAllPeriod(Period.Day);
        True(Limits.AllPeriod() == Period.Day, "the choice for all apps is kept");
        File.WriteAllText(Limits.PeriodFile, "fortnight");
        True(Limits.AllPeriod() == Period.Month, "a word that means nothing: the month");
        Clean();
    }

    // where a day, a week and a month begin, and what names them
    static void Stretches()
    {
        var before = Periods.WeekStarts;
        var wednesday = new DateTime(2030, 7, 10, 15, 0, 0);
        Periods.WeekStarts = DayOfWeek.Saturday;
        True(Periods.First(Period.Day, wednesday) == new DateTime(2030, 7, 10), "a day begins at midnight");
        True(Periods.First(Period.Week, wednesday) == new DateTime(2030, 7, 6), "a week on the Saturday before");
        True(Periods.First(Period.Week, new DateTime(2030, 7, 6)) == new DateTime(2030, 7, 6), "or on that very day");
        Periods.WeekStarts = DayOfWeek.Monday;
        True(Periods.First(Period.Week, wednesday) == new DateTime(2030, 7, 8), "or on the Monday, where weeks start so");
        True(Periods.First(Period.Week, new DateTime(2030, 8, 2)) == new DateTime(2030, 7, 29), "also over the end of a month");
        True(Periods.First(Period.Month, wednesday) == new DateTime(2030, 7, 1), "a month on its first");
        True(Periods.Key(Period.Month, wednesday) == "2030-07" && Periods.Key(Period.Day, wednesday) == "2030-07-10" && Periods.Key(Period.Week, wednesday) == "w2030-07-08", "their names");
        Periods.WeekStarts = before;
    }

    // limits by the day and by the week: asked for their own stretch, and told once in each
    static void Shorter()
    {
        Clean();
        asked = 0;
        stretches.Clear();
        used.Clear();
        var before = Periods.WeekStarts;
        Periods.WeekStarts = DayOfWeek.Monday;
        Limits.SetApp("Browser", 100, Period.Day);
        Limits.SetApp("Player", 100, Period.Week);
        used["Browser"] = used["Player"] = 200 * MB;
        var watch = Watch();
        watch.Tick(0, July, 0, usage);
        watch.Tick(31, July, 0, usage);
        stretches.Sort();
        True(string.Join(",", stretches.ConvertAll(delegate(Period p) { return p.ToString(); }).ToArray()) == "Day,Week", "one question for each stretch");
        var first = watch.Next();
        var second = watch.Next();
        True(first != null && second != null && first.Body == "200 MB today, of 0.098 GB" && second.Body == "200 MB this week, of 0.098 GB", "the cards: " + (first == null ? "none" : first.Body) + " / " + (second == null ? "none" : second.Body));
        watch = Watch();
        watch.Tick(0, July, 0, usage);
        watch.Tick(31, July, 0, usage);
        True(!watch.Waiting, "once");
        var next = July.AddDays(1); // a Thursday: a new day, the same week
        watch.Tick(200, next, 0, usage);
        var again = watch.Next();
        True(again != null && again.Title == "Browser passed its data limit" && !watch.Waiting, "the next day only the daily one comes again");
        watch.Tick(400, new DateTime(2030, 7, 15), 0, usage);
        True(watch.Next() != null && watch.Next() != null, "and the next week both");

        // all apps together, by the day and by the week
        Clean();
        usage.Clear();
        usage["2030-07-07|Wi-Fi"] = new[] { 5 * GB, 0L }; // the Sunday before
        usage["2030-07-08|Wi-Fi"] = new[] { 700 * MB, 0L };
        usage["2030-07-10|Wi-Fi"] = new[] { 500 * MB, 0L };
        Store.WriteLimit(1);
        Limits.SetAllPeriod(Period.Day);
        watch = Watch();
        watch.Tick(0, July, 0, usage);
        True(!watch.Waiting, "today alone is under it");
        Limits.SetAllPeriod(Period.Week);
        watch.Tick(20, July, 0, usage);
        var notice = watch.Next();
        True(notice != null && notice.Title == "Weekly data limit passed" && notice.Body == "1.17 GB used this week, of 1 GB", "the week, without the Sunday before: " + (notice == null ? "none" : notice.Title + " / " + notice.Body));
        usage.Clear();
        Periods.WeekStarts = before;
        Clean();
    }

    static void Apps()
    {
        Clean();
        asked = 0;
        used.Clear();
        var watch = Watch();
        for (double t = 0; t < 4000; t += 100) watch.Tick(t, July, 100 * MB, usage);
        True(asked == 0, "without a limit for an app Windows is never asked");

        Limits.SetApp("Browser", 1024);
        watch = Watch();
        used["Browser"] = 500 * MB;
        watch.Tick(0, July, 0, usage);
        True(asked == 0, "not in the first moment after the start");
        watch.Tick(31, July, 0, usage);
        True(asked == 1 && !watch.Waiting, "asked once, and nothing is passed");
        watch.Tick(120, July, 400 * MB, usage);
        True(asked == 1, "not while the limit cannot have been reached: " + asked);
        used["Browser"] = 1100 * MB;
        watch.Tick(130, July, 200 * MB, usage);
        True(asked == 2, "asked when as much has moved as was left");
        var notice = watch.Next();
        True(notice != null && notice.Title == "Browser passed its data limit" && notice.Body == "1.07 GB this month, of 1 GB", "the card: " + (notice == null ? "none" : notice.Title + " / " + notice.Body));
        for (double t = 200; t < 6000; t += 100) watch.Tick(t, July, 500 * MB, usage);
        True(!watch.Waiting && asked == 2, "once, and then there is nothing left to ask about: " + asked);

        watch = Watch();
        watch.Tick(0, July, 0, usage);
        watch.Tick(100, July, 5 * GB, usage);
        True(!watch.Waiting && asked == 2, "not again after a new start");

        Limits.SetApp("Browser", 2048);
        File.SetLastWriteTimeUtc(Limits.AppsFile, DateTime.UtcNow.AddSeconds(5));
        used["Browser"] = 3000 * MB;
        watch.Tick(200, July, 0, usage);
        True(asked == 3 && watch.Waiting && watch.Next() != null, "a new number is looked at at once, and has its own card");

        watch.Tick(300, August, 0, usage);
        True(asked == 4, "a new month counts anew");
        True(watch.Next() != null, "and has its own card");

        // every half hour while data moves, also when the limit is far
        Clean();
        asked = 0;
        Limits.SetApp("Browser", 100 * 1024);
        watch = Watch();
        used["Browser"] = 1 * MB;
        watch.Tick(0, July, 0, usage);
        watch.Tick(31, July, 0, usage);
        watch.Tick(1000, July, 2 * MB, usage);
        True(asked == 1, "not after a quarter of an hour");
        watch.Tick(1900, July, 0, usage);
        True(asked == 2, "but after half an hour: " + asked);
        watch.Tick(5000, July, 0, usage);
        True(asked == 2, "and not while nothing moves");

        // a very long name does not make a card as wide as the screen
        Clean();
        string longName = "Example Browser with a very long name that does not fit on one line";
        Limits.SetApp(longName, 1);
        used[longName] = 10 * MB;
        watch = Watch();
        watch.Tick(0, July, 0, usage);
        watch.Tick(31, July, 0, usage);
        notice = watch.Next();
        True(notice != null && notice.Title == "Example Browser with a very long name\u2026 passed its data limit", "the long name is cut: " + (notice == null ? "none" : notice.Title));

        // Windows that does not answer is left in peace for a while
        Clean();
        asked = 0;
        Limits.SetApp("Browser", 1);
        broken = true;
        watch = Watch();
        watch.Tick(0, July, 0, usage);
        for (double t = 31; t < 620; t += 10) watch.Tick(t, July, 100 * MB, usage);
        True(asked == 1, "not again for ten minutes: " + asked);
        watch.Tick(640, July, 0, usage);
        True(asked == 2, "then once more");
        broken = false;
    }

    // the pill can look just as the panel saves the file: then it looks again, and no limit gets lost
    static void Busy()
    {
        Clean();
        asked = 0;
        used.Clear();
        Limits.SetApp("Browser", 1);
        var watch = Watch();
        using (new FileStream(Limits.AppsFile, FileMode.Open, FileAccess.Read, FileShare.None)) watch.Tick(0, July, 0, usage);
        watch.Tick(10, July, 0, usage);
        watch.Tick(31, July, 0, usage);
        True(asked == 1, "a file that was busy is read at the next look: " + asked);
    }

    // what each app used this month: asked in as few and as short questions as can be, with made-up networks
    static void Months()
    {
        Clean();
        var questions = new List<string>();
        string inUse = "Home";
        var now = new DateTime(2030, 7, 10, 9, 0, 0);
        Func<List<UseMeter.Network>> networks = delegate
        {
            var list = new List<UseMeter.Network>();
            foreach (var each in new[] { "Home", "Work", "Cafe" })
            {
                string name = each;
                list.Add(new UseMeter.Network { Name = name, InUse = name == inUse, Ask = delegate(DateTimeOffset from, DateTimeOffset to)
                {
                    questions.Add(name + " " + from.Day + "-" + to.Day);
                    return new Dictionary<string, long[]> { { "C:\\Apps\\player.exe", new[] { 100 * MB, 0L } } };
                } });
            }
            return list;
        };
        var meter = new UseMeter(Period.Month, networks, delegate { return now; });
        var month = meter.Read();
        True(string.Join(",", questions.ToArray()) == "Home 1-9,Work 1-10,Cafe 1-10,Home 10-10", "the first time: " + string.Join(",", questions.ToArray()));
        long all = 0;
        foreach (var bytes in month.Values) all += bytes;
        True(month.Count == 1 && all == 400 * MB, "all of them added up: " + all);
        questions.Clear();
        now = now.AddHours(1);
        meter.Read();
        True(string.Join(",", questions.ToArray()) == "Home 10-10", "then only today, where the PC is: " + string.Join(",", questions.ToArray()));
        questions.Clear();
        new UseMeter(Period.Month, networks, delegate { return now; }).Read();
        True(questions.Count == 1, "a panel that opens later reads what was kept: " + questions.Count);
        questions.Clear();
        inUse = "Work";
        meter.Read();
        True(questions.Count == 4, "on another network all is asked anew: " + questions.Count);
        questions.Clear();
        now = now.AddHours(7);
        new UseMeter(Period.Month, networks, delegate { return now; }).Read();
        True(questions.Count == 4, "and after six hours: " + questions.Count);
        questions.Clear();
        now = new DateTime(2030, 8, 1, 9, 0, 0);
        meter.Read();
        True(string.Join(",", questions.ToArray()) == "Home 1-1,Cafe 1-1,Work 1-1", "on the first of a month only today of the one in use: " + string.Join(",", questions.ToArray()));
        File.WriteAllText(UseMeter.KeptFile(Period.Month), "not what it was");
        questions.Clear();
        new UseMeter(Period.Month, networks, delegate { return now; }).Read();
        True(questions.Count == 3, "a damaged file counts as none: " + questions.Count);
        questions.Clear();
        now = new DateTime(2030, 7, 10, 9, 0, 0);
        inUse = "Home";
        new UseMeter(Period.Day, networks, delegate { return now; }).Read();
        True(string.Join(",", questions.ToArray()) == "Work 10-10,Cafe 10-10,Home 10-10", "for a day only today: " + string.Join(",", questions.ToArray()));
        True(File.Exists(UseMeter.KeptFile(Period.Day)), "kept in a file of its own");
        Clean();
    }

    static void AllApps()
    {
        Clean();
        asked = 0;
        usage.Clear();
        usage["2030-06-30|Wi-Fi"] = new[] { 9 * GB, 0L };
        usage["2030-07-01|Wi-Fi"] = new[] { 400 * MB, 100 * MB };
        var watch = Watch();
        Store.WriteLimit(1);
        watch.Tick(0, July, 0, usage);
        True(!watch.Waiting, "half of the limit, and last month does not count");
        usage["2030-07-02|Ethernet"] = new[] { 600 * MB, 0L };
        watch.Tick(5, July, 0, usage);
        True(!watch.Waiting, "it looks every ten seconds");
        watch.Tick(11, July, 0, usage);
        var notice = watch.Next();
        True(notice != null && notice.Title == "Monthly data limit passed" && notice.Body == "1.07 GB used this month, of 1 GB", "the card: " + (notice == null ? "none" : notice.Title + " / " + notice.Body));
        watch.Tick(100, July, 0, usage);
        True(!watch.Waiting && asked == 0, "once, and Windows is not asked for it");
        usage.Clear();
        Clean();
    }

    // ---- pictures, with made-up apps ----

    static void Save(FrameworkElement element, double width, string file)
    {
        element.Measure(new Size(width, double.PositiveInfinity));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        element.Measure(new Size(width, double.PositiveInfinity)); // again, for what came with the layout
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        var picture = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * 1.25), (int)Math.Ceiling(element.ActualHeight * 1.25), 120, 120, PixelFormats.Pbgra32);
        picture.Render(element);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using (var stream = File.Create(file)) png.Save(stream);
        True(element.ActualHeight > 40, "something was drawn into " + Path.GetFileName(file));
    }

    // the figures of the month as they would have come from Windows
    static void Given(Dictionary<string, long> month)
    {
        var type = typeof(AppsPanel).Assembly.GetType("AppFigures");
        var last = (Dictionary<string, long>[])type.GetField("last", All).GetValue(null);
        var read = (DateTime[])type.GetField("read", All).GetValue(null);
        for (int i = 0; i < 3; i++) { last[i] = month; read[i] = DateTime.UtcNow; }
    }

    static void Pictures(string folder)
    {
        AppContext.SetSwitch("Switch.System.Windows.Media.ShouldRenderEvenWhenNoDisplayDevicesAreAvailable", true); // also while the PC is locked
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        Clean();
        Store.WriteLimit(20);
        Limits.SetApp("Example Player", 5 * 1024);
        Limits.SetApp("Example Browser with a very long name that does not fit on one line", 2048);
        Given(new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase) { { "Example Player", 6 * GB }, { "Example Browser with a very long name that does not fit on one line", 700 * MB } });

        var month = DateTime.Today.ToString("yyyy-MM", Store.En);
        var sample = Store.Empty();
        for (int d = 1; d <= DateTime.Today.Day; d++) sample[month + "-" + d.ToString("00") + "|Wi-Fi"] = new[] { 300 * MB + d * 7 * MB, 40 * MB };
        var panel = new UsagePanel(IntPtr.Zero, sample, delegate { return 20; }, delegate { });
        var page = (FrameworkElement)panel.Content;
        panel.Content = null;
        Save(page, 402, Path.Combine(folder, "limits-month.png"));

        var app = new AppInfo { Name = "Example Player", About = "Plays films and music" };
        var details = (FrameworkElement)typeof(AppsPanel).GetMethod("Details", All).Invoke(null, new object[] { new AppUse { App = app } });
        var backed = new System.Windows.Controls.Border { Background = Ui.Raised, Padding = new Thickness(8), Child = details };
        Save(backed, 388, Path.Combine(folder, "limits-app.png"));
        Card("Example Player passed its data limit", "6.00 GB this month, of 5 GB", Path.Combine(folder, "limits-card.png"));

        // by the week, with the list down
        Limits.SetAllPeriod(Period.Week);
        Limits.SetApp("Example Player", 5 * 1024, Period.Day);
        panel = new UsagePanel(IntPtr.Zero, sample, delegate { return 20; }, delegate { });
        typeof(UsagePanel).GetField("choosing", All).SetValue(panel, true);
        typeof(UsagePanel).GetMethod("Build", All).Invoke(panel, null);
        page = (FrameworkElement)panel.Content;
        panel.Content = null;
        Save(page, 402, Path.Combine(folder, "limits-week.png"));
        Clean();
    }

    // the card as the pill draws it, into a picture instead of a window
    static void Card(string title, string body, string file)
    {
        Paint.Scale = 1.25f;
        System.Drawing.Size size;
        using (var one = new System.Drawing.Bitmap(1, 1))
        using (var g = System.Drawing.Graphics.FromImage(one)) size = Toast.Size(g, title, body);
        using (var picture = new System.Drawing.Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
        using (var g = System.Drawing.Graphics.FromImage(picture))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Toast.Draw(g, size, title, body);
            picture.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        }
        True(size.Width >= 250 && size.Width < 500 && size.Height > 40, "the card: " + size.Width + " x " + size.Height);
    }

    // With the environment variable PILL_ASK it also asks Windows what the apps used this month, which changes nothing,
    // and says how many there are and how long that took. No name is printed.
    static void Real()
    {
        var meter = new UseMeter(Period.Month);
        for (int i = 1; i <= 2; i++)
        {
            var time = System.Diagnostics.Stopwatch.StartNew();
            var month = meter.Read();
            long all = 0;
            foreach (var bytes in month.Values) all += bytes;
            Console.WriteLine("      Windows, question {0}: {1} apps, {2} this month, {3} ms", i, month.Count, Store.Size(all), time.ElapsedMilliseconds);
            True(month.Count > 0 && all > 0, "Windows answers for this month");
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        Numbers();
        Files();
        Stretches();
        Apps();
        Shorter();
        Busy();
        Months();
        AllApps();
        Pictures(args.Length > 0 ? args[0] : Store.Folder);
        if (Environment.GetEnvironmentVariable("PILL_ASK") != null) Real();
        Console.WriteLine(bad == 0 ? "Limits: " + done + " checks passed" : "Limits: " + bad + " of " + done + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
