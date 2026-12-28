// What Interlude does at prayer time. No music is touched and no file of the user's is read or written.
//   InterludeTest.exe
using System;
using System.Threading;
using Interlude;

static class InterludeTest
{
    static int bad, done;
    static void True(bool ok, string what) { done++; if (ok) return; bad++; Console.WriteLine("FAIL  " + what); }

    static void Deciding()
    {
        var s = new Settings();
        True(s.AtPrayerTime(3, true, false) == PrayerAnswer.Pause, "music that plays is paused");
        True(s.AtPrayerTime(3, false, false) == PrayerAnswer.Nothing, "without music nothing happens");
        True(s.AtPrayerTime(3, false, true) == PrayerAnswer.KeepPaused, "music paused for another app does not come back");
        s.AtPrayer = PrayerAction.Tell;
        True(s.AtPrayerTime(3, true, false) == PrayerAnswer.Ask, "or the user is only asked");
        s.AtPrayer = PrayerAction.Off;
        True(s.AtPrayerTime(3, true, true) == PrayerAnswer.Nothing, "switched off for prayers");
        s.AtPrayer = PrayerAction.Pause;
        s.Prayers[3] = false;
        True(s.AtPrayerTime(3, true, false) == PrayerAnswer.Nothing && s.AtPrayerTime(4, true, false) == PrayerAnswer.Pause,
            "a prayer that was left out, and the next one");
        s.Enabled = false;
        True(s.AtPrayerTime(4, true, false) == PrayerAnswer.Nothing, "Interlude is off: the music is not touched");
    }

    static void Settings_()
    {
        var s = new Settings { AtPrayer = PrayerAction.Tell };
        s.Prayers[0] = s.Prayers[5] = false;
        var read = new Settings();
        read.Read(s.Lines());
        True(read.AtPrayer == PrayerAction.Tell && string.Join(",", read.Prayers) == string.Join(",", s.Prayers), "written and read again");
        read.Read(new[] { "PrayerFajr=true", "AtPrayer=off" }); // as a hand might write it
        True(read.Prayers[0] && read.AtPrayer == PrayerAction.Off, "also by hand");
        var copy = s.Clone();
        copy.Prayers[0] = true;
        True(!s.Prayers[0], "the engine has its own copy");
    }

    static void Card()
    {
        True(NoticeCard.Solid(0) == 0 && NoticeCard.Solid(NoticeCard.Comes) == 1 && NoticeCard.Solid(NoticeCard.Stays) == 1, "the card comes and stays");
        float half = NoticeCard.Solid(NoticeCard.Stays + NoticeCard.Goes / 2);
        True(half > 0 && half < 1 && NoticeCard.Solid(NoticeCard.Stays + NoticeCard.Goes) == 0, "and fades away by itself");
    }

    static void Telling()
    {
        HubLink.PrayerSign = "Local\\PillHubTest.Prayer." + Guid.NewGuid().ToString("N") + "."; // not the user's Interlude
        HubLink.SayPrayer(2); // nobody listens: nothing happens
        int heard = -1;
        var came = new AutoResetEvent(false);
        HubLink.HearPrayers(delegate(int i) { heard = i; came.Set(); });
        foreach (int i in new[] { 0, 2, 3, 4, 5 })
        {
            HubLink.SayPrayer(i);
            True(came.WaitOne(3000) && heard == i, "the prayer pill is heard: " + i);
        }
    }

    static int Main()
    {
        Deciding();
        Settings_();
        Card();
        Telling();
        Console.WriteLine((bad == 0 ? "PASS" : "FAIL") + "  Interlude at prayer time: " + done + " checks, " + bad + " failed");
        return bad == 0 ? 0 : 1;
    }
}
