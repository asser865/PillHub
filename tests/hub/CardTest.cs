// The card for new updates: what it says, when it says it, where it can be pressed, and a picture of it. The card is drawn
// into the picture; no window is opened, and nothing is downloaded.
//   CardTest.exe <folder with "widgets"> [folder for the pictures]
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;

static class CardTest
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static int bad, done;
    static void True(bool ok, string what) { done++; if (ok) return; bad++; Console.WriteLine("FAIL  " + what); }

    static readonly string Sum = new string('a', 64);

    static string Entry(string id, string name, string version, string notes)
    {
        return "{\"id\":\"" + id + "\",\"name\":\"" + name + "\",\"version\":\"" + version + "\",\"sha256\":\"" + Sum + "\",\"url\":\"" + id + ".pill\",\"notes\":\"" + notes + "\"}";
    }

    static void Saying(string root)
    {
        File.Delete(Path.Combine(root, "hub.json"));
        var hub = new Hub(root, Path.Combine(root, "PillHub.exe")) { CatalogUrl = "http://localhost:1/none", RunKey = @"Software\PillHubCardTest", StartupFolder = Path.Combine(root, "none") };
        typeof(Hub).GetMethod("ReadWidgets", All).Invoke(hub, null);
        var take = typeof(Hub).GetMethod("Take", All);
        var say = typeof(Hub).GetMethod("NewsOf", All);
        Func<List<NewsItem>, bool, News> news = delegate(List<NewsItem> installed, bool asked)
        {
            return (News)say.Invoke(hub, new object[] { hub.Updates(), installed, asked });
        };

        take.Invoke(hub, new object[] { "{\"widgets\":[]}" });
        True(news(new List<NewsItem>(), false) == null, "nothing new, no card");

        take.Invoke(hub, new object[] { "{\"widgets\":[" + Entry("pulse", "PulsePill", "99.0.0", "Better cleaning") + "],\"hub\":" + Entry("hub", "Pill Hub", "99.1.0", "A new look") + "}" });
        True(news(new List<NewsItem>(), true) == null, "asked for by the user: the window shows it, no card");
        var first = news(new List<NewsItem>(), false);
        True(first != null && first.Title == "2 updates are ready", "both wait: " + (first == null ? "none" : first.Title));
        True(first.Ready[0].Name == "Pill Hub 99.1.0" && first.Ready[0].Notes == "A new look" && first.Ready[1].Name.StartsWith("PulsePill 99") && first.Ready[1].Notes == "Better cleaning", "with their names, versions and what is new");
        True(news(new List<NewsItem>(), false) != null, "until the card is closed it is said again, also after a new start");

        hub.Seen(first.Told);
        typeof(Hub).GetMethod("OnWorker", All).Invoke(hub, new object[] { (Action)delegate { } });
        True(hub.Config.Told == first.Told && File.ReadAllText(Path.Combine(root, "hub.json")).Contains("hub99.1.0"), "closing it is remembered");
        True(news(new List<NewsItem>(), false) == null, "and it is not said again");

        take.Invoke(hub, new object[] { "{\"widgets\":[],\"hub\":" + Entry("hub", "Pill Hub", "99.2.0", "Faster") + "}" });
        var next = news(new List<NewsItem>(), false);
        True(next != null && next.Title == "An update is ready", "the next release has its own card");

        var by = news(new List<NewsItem> { new NewsItem { Name = "Net speed 1.6.0", Notes = "Limits by the week" } }, true);
        True(by != null && by.Ready.Count == 0 && by.Title == "An update was installed", "what was installed by itself is said, also after a check the user asked for");
        hub.End(false);
    }

    static News Sample(int ready, int installed)
    {
        var news = new News { Told = "x" };
        var names = new[] { "Pill Hub 1.4.0", "Net speed 1.6.0", "PulsePill 1.7.0", "PhoneSend 2.4.0", "Interlude 1.4.0", "A pill with a very long name that does not fit on one line of the card 10.20.30" };
        var notes = new[] { "A card for new updates, and pills that share one place when the taskbar is full", "Data limits by the day, the week or the month",
            "Automatic cleaning can be set on the pill itself", "", "Changes count at once", "A very long list of what is new, so long that it needs more than three lines and has to be cut off somewhere, which the card does at the end of the third line with dots, however much more there is to say about it" };
        var fresh = new List<string> { "A guide in five short steps that you do with your own pills", "Drag the pills on the bar at the top of the window, and they move on your taskbar too", "Dark or light", "Preview versions", "Report a problem" };
        var right = new List<string> { "It could stay stuck in its stack when you dragged it out", "It disappeared on Windows 11 while Search or Start was open", "Damaged settings come back" };
        for (int i = 0; i < ready; i++) news.Ready.Add(new NewsItem { Name = names[i], Notes = notes[i], New = ready < 3 ? fresh : new List<string>(), Fixed = i == 0 ? right : new List<string>() });
        for (int i = 0; i < installed; i++) news.Installed.Add(new NewsItem { Name = names[(i + 1) % names.Length], Notes = notes[(i + 1) % names.Length], New = fresh, Fixed = right });
        return news;
    }

    static void Pictures(string folder)
    {
        var icon = SystemIcons.Application;
        foreach (var scale in new[] { 1f, 1.25f, 2f })
        {
            foreach (var each in new[] { new[] { 2, 0 }, new[] { 6, 0 }, new[] { 0, 2 }, new[] { 1, 1 }, new[] { 1, 0 }, new[] { 0, 1 } })
            {
                var areas = new RectangleF[4];
                var news = Sample(each[0], each[1]);
                using (var picture = UpdateCard.Picture(news, scale, icon, each[0] == 2 ? UpdateCard.Main : -1, areas))
                {
                    var box = new RectangleF(0, 0, picture.Width, picture.Height);
                    True(picture.Width == (int)Math.Round(344 * scale) && picture.Height < 620 * scale, "size " + picture.Width + " x " + picture.Height);
                    True(box.Contains(areas[UpdateCard.Cross]) && box.Contains(areas[UpdateCard.Quiet]), "the places to press are on the card");
                    True(box.Contains(areas[UpdateCard.More]) && !areas[UpdateCard.More].IntersectsWith(areas[UpdateCard.Quiet]) && !areas[UpdateCard.More].IntersectsWith(areas[UpdateCard.Main]), "\"What is new\" has its own place");
                    True(each[1] == 0 ? box.Contains(areas[UpdateCard.Main]) && !areas[UpdateCard.Main].IntersectsWith(areas[UpdateCard.Quiet]) : areas[UpdateCard.Main].IsEmpty, "\"Update now\" only when something waits");
                    True(picture.GetPixel(picture.Width / 2, picture.Height / 2).A == 255 && picture.GetPixel(0, 0).A == 0, "solid, with round corners");
                    if (scale == 1.25f) picture.Save(Path.Combine(folder, "card-" + each[0] + "-" + each[1] + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }
    }

    static void Pressing()
    {
        int updated = 0, closed = 0, more = 0;
        News seen = null;
        var card = new UpdateCard(SystemIcons.Application, delegate { updated++; }, delegate(News n) { closed++; seen = n; }, delegate { more++; });
        var news = typeof(UpdateCard).GetField("news", All);
        card.Press(UpdateCard.Main);
        True(updated == 0 && closed == 0, "nothing to press without news");
        news.SetValue(card, Sample(2, 0));
        card.Press(UpdateCard.Main);
        True(updated == 1 && closed == 1 && card.Now == null, "\"Update now\" installs and closes");
        news.SetValue(card, Sample(2, 0));
        card.Press(UpdateCard.Quiet);
        True(updated == 1 && closed == 2 && seen.Told == "x", "\"Later\" only closes, and that is told on");
        news.SetValue(card, Sample(1, 0));
        card.Press(UpdateCard.Cross);
        True(updated == 1 && closed == 3, "so does the cross");
        news.SetValue(card, Sample(1, 0));
        card.Press(-1);
        True(closed == 3 && card.Now != null, "a click beside them does nothing");
        card.Press(UpdateCard.More);
        True(closed == 4 && more == 1 && card.Now == null && seen.Told == "x", "\"What is new\" opens the page and closes the card");
        news.SetValue(card, Sample(1, 1));
        True(card.Now.Title == "An update was installed" && !card.Now.Waits, "what is here already is said first");
        True(card.Now.Next != null && card.Now.Next.Waits && card.Now.Next.Told == "x" && card.Now.Next.Next == null && Sample(0, 1).Next == null, "and then what waits");
        news.SetValue(card, Sample(1, 0));
        card.Drop();
        True(closed == 4 && card.Now == null, "when the hub ends nothing counts as seen");
    }

    [STAThread]
    static int Main(string[] args)
    {
        Saying(args[0]);
        Pictures(args.Length > 1 ? args[1] : args[0]);
        Pressing();
        Console.WriteLine(bad == 0 ? "Card: " + done + " checks passed" : "Card: " + bad + " of " + done + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
