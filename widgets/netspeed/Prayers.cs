// Prayer-times calculation engine. Offline astronomical calculation (PrayTimes algorithm). C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

class City
{
    public string Name, Country, TimeZoneId, Method; // TimeZoneId is a Windows time zone id, Method a key of PrayerTimes.Methods
    public double Latitude, Longitude;
}

class PrayerSettings
{
    public string City = "Cairo";              // a built-in city name, or "Custom"
    public double Latitude, Longitude;         // used when City == "Custom"
    public string TimeZoneId;                  // used when City == "Custom"; null = this PC's zone
    public string Method = "Egypt";
    public bool HanafiAsr;
    public int[] Adjust = new int[6];          // minutes, per entry of PrayerTimes.Names
    public bool Use24Hour;
    public bool Notify = true;                 // notification when a prayer time arrives
    public int RemindMinutes = 5;              // extra heads-up this many minutes before; 0 = off
    public int HijriOffset;                    // -2..+2 days
    // prayer.txt (key=value lines) in AppDomain.CurrentDomain.BaseDirectory

    static string FilePath()
    {
        return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "prayer.txt");
    }

    public static PrayerSettings Load()
    {
        var s = new PrayerSettings();
        string[] lines;
        try
        {
            string path = FilePath();
            if (!File.Exists(path)) return s;
            lines = File.ReadAllLines(path, Encoding.UTF8);
        }
        catch (Exception) { return s; }

        bool methodSeen = false;
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            int eq = line.IndexOf('=');
            if (eq <= 0 || line[0] == '#') continue;
            string key = line.Substring(0, eq).Trim().ToLowerInvariant();
            string val = line.Substring(eq + 1).Trim();
            double x;
            int n;
            bool b;
            switch (key)
            {
                case "city":
                    if (val.Length > 0) s.City = val;
                    break;
                case "latitude":
                    if (TryNumber(val, 90, out x)) s.Latitude = x;
                    break;
                case "longitude":
                    if (TryNumber(val, 180, out x)) s.Longitude = x;
                    break;
                case "timezoneid":
                    s.TimeZoneId = val.Length == 0 ? null : val;
                    break;
                case "method":
                    foreach (var m in PrayerTimes.Methods)
                        if (string.Equals(m.Key, val, StringComparison.OrdinalIgnoreCase)) { s.Method = m.Key; methodSeen = true; }
                    break;
                case "hanafiasr":
                    if (TryBool(val, out b)) s.HanafiAsr = b;
                    break;
                case "adjust":
                    string[] parts = val.Split(',');
                    for (int i = 0; i < parts.Length && i < 6; i++)
                        if (TryInt(parts[i], out n)) s.Adjust[i] = Clamp(n, -120, 120);
                    break;
                case "use24hour":
                    if (TryBool(val, out b)) s.Use24Hour = b;
                    break;
                case "notify":
                    if (TryBool(val, out b)) s.Notify = b;
                    break;
                case "remindminutes":
                    if (TryInt(val, out n)) s.RemindMinutes = Clamp(n, 0, 180);
                    break;
                case "hijrioffset":
                    if (TryInt(val, out n)) s.HijriOffset = Clamp(n, -2, 2);
                    break;
            }
        }

        // Normalise the city name; without a usable method line, take the city's own default.
        if (string.Equals(s.City, "Custom", StringComparison.OrdinalIgnoreCase)) s.City = "Custom";
        else
        {
            City c = PrayerTimes.Resolve(s);
            s.City = c.Name;
            if (!methodSeen) s.Method = c.Method;
        }
        return s;
    }

    public void Save()
    {
        try
        {
            var inv = CultureInfo.InvariantCulture;
            var adj = new string[6];
            for (int i = 0; i < 6; i++)
                adj[i] = (Adjust != null && i < Adjust.Length ? Adjust[i] : 0).ToString(inv);
            var lines = new string[] {
                "City=" + City,
                "Latitude=" + Latitude.ToString("R", inv),
                "Longitude=" + Longitude.ToString("R", inv),
                "TimeZoneId=" + (TimeZoneId ?? ""),
                "Method=" + Method,
                "HanafiAsr=" + (HanafiAsr ? "true" : "false"),
                "Adjust=" + string.Join(",", adj),
                "Use24Hour=" + (Use24Hour ? "true" : "false"),
                "Notify=" + (Notify ? "true" : "false"),
                "RemindMinutes=" + RemindMinutes.ToString(inv),
                "HijriOffset=" + HijriOffset.ToString(inv)
            };
            File.WriteAllLines(FilePath(), lines, new UTF8Encoding(false));
        }
        catch (Exception) { /* read-only folder, locked file, full disk: keep running with in-memory settings */ }
    }

    static bool TryNumber(string v, double limit, out double x)
    {
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out x) && x >= -limit && x <= limit;
    }

    static bool TryInt(string v, out int n)
    {
        return int.TryParse(v.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n);
    }

    static bool TryBool(string v, out bool b)
    {
        string t = v.ToLowerInvariant();
        b = t == "true" || t == "1" || t == "yes";
        return b || t == "false" || t == "0" || t == "no";
    }

    static int Clamp(int n, int lo, int hi)
    {
        return Math.Max(lo, Math.Min(hi, n));
    }
}

class DayTimes
{
    public DateTime Date;
    public DateTime[] Times = new DateTime[6]; // wall-clock time at the location
}

class NextPrayer
{
    public int Index;          // into PrayerTimes.Names (Sunrise is included in the sequence)
    public DateTime Time;      // wall-clock at the location; may be tomorrow's Fajr
    public TimeSpan Left;      // real elapsed time until then (correct across DST changes)
    public int Current;        // index of the period we are in (Isha = 5 also before Fajr)
}

static class PrayerTimes
{
    public static readonly string[] Names = { "Fajr", "Sunrise", "Dhuhr", "Asr", "Maghrib", "Isha" };
    public static IList<City> Cities = BuildCities();
    // key -> display name
    public static IList<KeyValuePair<string, string>> Methods = BuildMethods();

    // ---------------------------------------------------------------- data

    class Params
    {
        public double FajrAngle, IshaAngle;
        public int IshaInterval;           // minutes after Maghrib; 0 = use IshaAngle
        public int RamadanIshaInterval;
        public int[] Offsets = new int[6]; // the authority's fixed precautionary minutes
    }

    static Params MethodParams(string key)
    {
        var p = new Params();
        switch (key)
        {
            case "MWL": p.FajrAngle = 18; p.IshaAngle = 17; break;
            case "UmmAlQura": p.FajrAngle = 18.5; p.IshaInterval = 90; p.RamadanIshaInterval = 120; break;
            case "ISNA": p.FajrAngle = 15; p.IshaAngle = 15; break;
            case "Karachi": p.FajrAngle = 18; p.IshaAngle = 18; break;
            case "Dubai": p.FajrAngle = 18.2; p.IshaAngle = 18.2; p.Offsets = new[] { 0, -3, 3, 3, 3, 0 }; break;
            case "Kuwait": p.FajrAngle = 18; p.IshaAngle = 17.5; break;
            case "Qatar": p.FajrAngle = 18; p.IshaInterval = 90; p.RamadanIshaInterval = 90; break;
            case "Turkey": p.FajrAngle = 18; p.IshaAngle = 17; p.Offsets = new[] { 0, -7, 5, 4, 7, 0 }; break;
            default: p.FajrAngle = 19.5; p.IshaAngle = 17.5; break; // Egypt
        }
        return p;
    }

    static IList<KeyValuePair<string, string>> BuildMethods()
    {
        var list = new List<KeyValuePair<string, string>>();
        string[] d = {
            "Egypt", "Egyptian General Authority of Survey",
            "MWL", "Muslim World League",
            "UmmAlQura", "Umm al-Qura University, Makkah",
            "ISNA", "Islamic Society of North America",
            "Karachi", "University of Islamic Sciences, Karachi",
            "Dubai", "Dubai (IACAD)",
            "Kuwait", "Kuwait",
            "Qatar", "Qatar",
            "Turkey", "Turkey (Diyanet)"
        };
        for (int i = 0; i < d.Length; i += 2) list.Add(new KeyValuePair<string, string>(d[i], d[i + 1]));
        return list;
    }

    static IList<City> BuildCities()
    {
        var list = new List<City>();
        const string EG = "Egypt Standard Time", AR = "Arab Standard Time", WE = "W. Europe Standard Time",
            RO = "Romance Standard Time", EA = "Eastern Standard Time", CE = "Central Standard Time",
            WA = "W. Central Africa Standard Time";

        // Egypt: all 27 governorate capitals, plus Sharm El Sheikh
        Add(list, "Cairo", "Egypt", EG, "Egypt", 30.0444, 31.2357);
        Add(list, "Alexandria", "Egypt", EG, "Egypt", 31.2001, 29.9187);
        Add(list, "Giza", "Egypt", EG, "Egypt", 30.0131, 31.2089);
        Add(list, "Port Said", "Egypt", EG, "Egypt", 31.2653, 32.3019);
        Add(list, "Suez", "Egypt", EG, "Egypt", 29.9668, 32.5498);
        Add(list, "Ismailia", "Egypt", EG, "Egypt", 30.6043, 32.2723);
        Add(list, "Damietta", "Egypt", EG, "Egypt", 31.4165, 31.8133);
        Add(list, "Mansoura", "Egypt", EG, "Egypt", 31.0409, 31.3785);
        Add(list, "Zagazig", "Egypt", EG, "Egypt", 30.5877, 31.5020);
        Add(list, "Banha", "Egypt", EG, "Egypt", 30.4660, 31.1848);
        Add(list, "Kafr El Sheikh", "Egypt", EG, "Egypt", 31.1107, 30.9388);
        Add(list, "Tanta", "Egypt", EG, "Egypt", 30.7865, 31.0004);
        Add(list, "Shibin El Kom", "Egypt", EG, "Egypt", 30.5582, 31.0094);
        Add(list, "Damanhur", "Egypt", EG, "Egypt", 31.0341, 30.4682);
        Add(list, "Beni Suef", "Egypt", EG, "Egypt", 29.0661, 31.0994);
        Add(list, "Faiyum", "Egypt", EG, "Egypt", 29.3084, 30.8428);
        Add(list, "Minya", "Egypt", EG, "Egypt", 28.1099, 30.7503);
        Add(list, "Asyut", "Egypt", EG, "Egypt", 27.1809, 31.1837);
        Add(list, "Sohag", "Egypt", EG, "Egypt", 26.5569, 31.6948);
        Add(list, "Qena", "Egypt", EG, "Egypt", 26.1551, 32.7160);
        Add(list, "Luxor", "Egypt", EG, "Egypt", 25.6872, 32.6396);
        Add(list, "Aswan", "Egypt", EG, "Egypt", 24.0889, 32.8998);
        Add(list, "Hurghada", "Egypt", EG, "Egypt", 27.2579, 33.8116);
        Add(list, "Kharga", "Egypt", EG, "Egypt", 25.4390, 30.5586);
        Add(list, "Marsa Matruh", "Egypt", EG, "Egypt", 31.3543, 27.2373);
        Add(list, "Arish", "Egypt", EG, "Egypt", 31.1316, 33.8033);
        Add(list, "El Tor", "Egypt", EG, "Egypt", 28.2364, 33.6254);
        Add(list, "Sharm El Sheikh", "Egypt", EG, "Egypt", 27.9158, 34.3300);

        // Arabian peninsula
        Add(list, "Mecca", "Saudi Arabia", AR, "UmmAlQura", 21.4225, 39.8262);
        Add(list, "Medina", "Saudi Arabia", AR, "UmmAlQura", 24.4686, 39.6142);
        Add(list, "Riyadh", "Saudi Arabia", AR, "UmmAlQura", 24.7136, 46.6753);
        Add(list, "Jeddah", "Saudi Arabia", AR, "UmmAlQura", 21.4858, 39.1925);
        Add(list, "Dammam", "Saudi Arabia", AR, "UmmAlQura", 26.4207, 50.0888);
        Add(list, "Dubai", "United Arab Emirates", "Arabian Standard Time", "Dubai", 25.2048, 55.2708);
        Add(list, "Abu Dhabi", "United Arab Emirates", "Arabian Standard Time", "Dubai", 24.4539, 54.3773);
        Add(list, "Doha", "Qatar", AR, "Qatar", 25.2854, 51.5310);
        Add(list, "Kuwait City", "Kuwait", AR, "Kuwait", 29.3759, 47.9774);
        Add(list, "Manama", "Bahrain", AR, "UmmAlQura", 26.2285, 50.5860);
        Add(list, "Muscat", "Oman", "Arabian Standard Time", "MWL", 23.5880, 58.3829);
        Add(list, "Sanaa", "Yemen", AR, "UmmAlQura", 15.3694, 44.1910);

        // Levant, Iraq, Iran, Turkey
        Add(list, "Amman", "Jordan", "Jordan Standard Time", "MWL", 31.9539, 35.9106);
        Add(list, "Jerusalem", "Palestine", "Israel Standard Time", "Egypt", 31.7683, 35.2137);
        Add(list, "Gaza", "Palestine", "West Bank Standard Time", "Egypt", 31.5017, 34.4668);
        Add(list, "Beirut", "Lebanon", "Middle East Standard Time", "Egypt", 33.8938, 35.5018);
        Add(list, "Damascus", "Syria", "Syria Standard Time", "Egypt", 33.5138, 36.2765);
        Add(list, "Baghdad", "Iraq", "Arabic Standard Time", "Egypt", 33.3152, 44.3661);
        Add(list, "Tehran", "Iran", "Iran Standard Time", "MWL", 35.6892, 51.3890);
        Add(list, "Istanbul", "Turkey", "Turkey Standard Time", "Turkey", 41.0082, 28.9784);
        Add(list, "Ankara", "Turkey", "Turkey Standard Time", "Turkey", 39.9334, 32.8597);

        // Africa
        Add(list, "Khartoum", "Sudan", "Sudan Standard Time", "Egypt", 15.5007, 32.5599);
        Add(list, "Tripoli", "Libya", "Libya Standard Time", "Egypt", 32.8872, 13.1913);
        Add(list, "Tunis", "Tunisia", WA, "MWL", 36.8065, 10.1815);
        Add(list, "Algiers", "Algeria", WA, "MWL", 36.7538, 3.0588);
        Add(list, "Rabat", "Morocco", "Morocco Standard Time", "MWL", 34.0209, -6.8416);
        Add(list, "Casablanca", "Morocco", "Morocco Standard Time", "MWL", 33.5731, -7.5898);
        Add(list, "Lagos", "Nigeria", WA, "MWL", 6.5244, 3.3792);
        Add(list, "Nairobi", "Kenya", "E. Africa Standard Time", "MWL", -1.2921, 36.8219);
        Add(list, "Johannesburg", "South Africa", "South Africa Standard Time", "MWL", -26.2041, 28.0473);

        // Asia and Oceania
        Add(list, "Karachi", "Pakistan", "Pakistan Standard Time", "Karachi", 24.8607, 67.0011);
        Add(list, "Lahore", "Pakistan", "Pakistan Standard Time", "Karachi", 31.5204, 74.3587);
        Add(list, "Islamabad", "Pakistan", "Pakistan Standard Time", "Karachi", 33.6844, 73.0479);
        Add(list, "Kabul", "Afghanistan", "Afghanistan Standard Time", "Karachi", 34.5553, 69.2075);
        Add(list, "Delhi", "India", "India Standard Time", "Karachi", 28.6139, 77.2090);
        Add(list, "Mumbai", "India", "India Standard Time", "Karachi", 19.0760, 72.8777);
        Add(list, "Dhaka", "Bangladesh", "Bangladesh Standard Time", "Karachi", 23.8103, 90.4125);
        Add(list, "Kuala Lumpur", "Malaysia", "Singapore Standard Time", "MWL", 3.1390, 101.6869);
        Add(list, "Singapore", "Singapore", "Singapore Standard Time", "MWL", 1.3521, 103.8198);
        Add(list, "Jakarta", "Indonesia", "SE Asia Standard Time", "Egypt", -6.2088, 106.8456);
        Add(list, "Hong Kong", "China", "China Standard Time", "MWL", 22.3193, 114.1694);
        Add(list, "Tokyo", "Japan", "Tokyo Standard Time", "MWL", 35.6762, 139.6503);
        Add(list, "Sydney", "Australia", "AUS Eastern Standard Time", "MWL", -33.8688, 151.2093);
        Add(list, "Melbourne", "Australia", "AUS Eastern Standard Time", "MWL", -37.8136, 144.9631);

        // Europe
        Add(list, "London", "United Kingdom", "GMT Standard Time", "MWL", 51.5074, -0.1278);
        Add(list, "Paris", "France", RO, "MWL", 48.8566, 2.3522);
        Add(list, "Berlin", "Germany", WE, "MWL", 52.5200, 13.4050);
        Add(list, "Amsterdam", "Netherlands", WE, "MWL", 52.3676, 4.9041);
        Add(list, "Brussels", "Belgium", RO, "MWL", 50.8503, 4.3517);
        Add(list, "Madrid", "Spain", RO, "MWL", 40.4168, -3.7038);
        Add(list, "Rome", "Italy", WE, "MWL", 41.9028, 12.4964);
        Add(list, "Vienna", "Austria", WE, "MWL", 48.2082, 16.3738);
        Add(list, "Stockholm", "Sweden", WE, "MWL", 59.3293, 18.0686);
        Add(list, "Oslo", "Norway", WE, "MWL", 59.9139, 10.7522);
        Add(list, "Moscow", "Russia", "Russian Standard Time", "MWL", 55.7558, 37.6173);

        // Americas
        Add(list, "New York", "United States", EA, "ISNA", 40.7128, -74.0060);
        Add(list, "Washington", "United States", EA, "ISNA", 38.9072, -77.0369);
        Add(list, "Chicago", "United States", CE, "ISNA", 41.8781, -87.6298);
        Add(list, "Houston", "United States", CE, "ISNA", 29.7604, -95.3698);
        Add(list, "Los Angeles", "United States", "Pacific Standard Time", "ISNA", 34.0522, -118.2437);
        Add(list, "Toronto", "Canada", EA, "ISNA", 43.6532, -79.3832);
        Add(list, "Montreal", "Canada", EA, "ISNA", 45.5017, -73.5673);
        Add(list, "Sao Paulo", "Brazil", "E. South America Standard Time", "MWL", -23.5505, -46.6333);
        return list;
    }

    static void Add(List<City> list, string name, string country, string zone, string method, double lat, double lng)
    {
        list.Add(new City { Name = name, Country = country, TimeZoneId = zone, Method = method, Latitude = lat, Longitude = lng });
    }

    // ---------------------------------------------------------------- public API

    public static City Resolve(PrayerSettings s)
    {
        if (string.Equals(s.City, "Custom", StringComparison.OrdinalIgnoreCase))
            return new City
            {
                Name = "Custom",
                Country = "",
                TimeZoneId = string.IsNullOrEmpty(s.TimeZoneId) ? TimeZoneInfo.Local.Id : s.TimeZoneId,
                Method = IsMethod(s.Method) ? s.Method : "Egypt",
                Latitude = Finite(s.Latitude, 90),
                Longitude = Finite(s.Longitude, 180)
            };
        foreach (City c in Cities)
            if (string.Equals(c.Name, s.City, StringComparison.OrdinalIgnoreCase)) return c;
        return Cities[0];
    }

    public static DateTime LocalNow(PrayerSettings s)
    {
        return ToWall(DateTime.UtcNow, Zone(Resolve(s)));
    }

    public static DayTimes For(PrayerSettings s, DateTime date)
    {
        City c = Resolve(s);
        TimeZoneInfo tz = Zone(c);
        DateTime[] utc = Instants(s, c, tz, date.Date);
        var d = new DayTimes { Date = date.Date };
        for (int i = 0; i < 6; i++) d.Times[i] = ToWall(utc[i], tz);
        return d;
    }

    public static NextPrayer Next(PrayerSettings s, DateTime localNow)
    {
        City c = Resolve(s);
        TimeZoneInfo tz = Zone(c);
        DateTime now = ToUtc(localNow, tz);

        // Compare real instants over the neighbouring days: this covers "before Fajr", "after Isha",
        // DST changes, and high-latitude or far-zone cases where a time falls past midnight.
        DateTime next = DateTime.MaxValue, last = DateTime.MinValue;
        int nextIndex = 0, current = 5;
        for (int day = -2; day <= 2; day++)
        {
            DateTime[] utc = Instants(s, c, tz, localNow.Date.AddDays(day));
            for (int i = 0; i < 6; i++)
            {
                if (utc[i] > now) { if (utc[i] < next) { next = utc[i]; nextIndex = i; } }
                else if (utc[i] >= last) { last = utc[i]; current = i; }
            }
        }
        return new NextPrayer { Index = nextIndex, Time = ToWall(next, tz), Left = next - now, Current = current };
    }

    public static string Clock(DateTime t, bool use24) { return t.ToString(use24 ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture); }

    public static string Remaining(TimeSpan left)
    {
        int m = Math.Max(0, (int)Math.Ceiling(left.TotalMinutes));
        return m >= 60 ? (m / 60) + "h " + (m % 60) + "m" : m + "m";
    }

    static readonly string[] HijriMonths = {
        "Muharram", "Safar", "Rabi al-Awwal", "Rabi al-Thani", "Jumada al-Ula", "Jumada al-Akhirah",
        "Rajab", "Shaban", "Ramadan", "Shawwal", "Dhu al-Qadah", "Dhu al-Hijjah"
    };

    public static string Hijri(DateTime date, int offsetDays)
    {
        int y, m, d;
        HijriParts(date, offsetDays, out y, out m, out d);
        return d.ToString(CultureInfo.InvariantCulture) + " " + HijriMonths[m - 1] + " " + y.ToString(CultureInfo.InvariantCulture);
    }

    // ---------------------------------------------------------------- helpers

    static void HijriParts(DateTime date, int offsetDays, out int y, out int m, out int d)
    {
        DateTime t = date.Date;
        if ((offsetDays >= 0 || (t - DateTime.MinValue).TotalDays >= -offsetDays) &&
            (offsetDays <= 0 || (DateTime.MaxValue - t).TotalDays >= offsetDays))
            t = t.AddDays(offsetDays);

        Calendar cal = new UmAlQuraCalendar();
        if (t < cal.MinSupportedDateTime || t > cal.MaxSupportedDateTime.Date)
        {
            var h = new HijriCalendar();
            h.HijriAdjustment = 0; // otherwise read from the user's regional settings; the offset is ours
            cal = h;
            if (t < cal.MinSupportedDateTime) t = cal.MinSupportedDateTime;
        }
        y = cal.GetYear(t);
        m = cal.GetMonth(t);
        d = cal.GetDayOfMonth(t);
    }

    static bool IsMethod(string key)
    {
        foreach (var m in Methods) if (m.Key == key) return true;
        return false;
    }

    static double Finite(double x, double limit)
    {
        return double.IsNaN(x) ? 0 : Math.Max(-limit, Math.Min(limit, x));
    }

    static TimeZoneInfo Zone(City c)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(c.TimeZoneId); }
        catch (Exception) { return TimeZoneInfo.Local; }
    }

    static DateTime ToWall(DateTime utc, TimeZoneInfo tz)
    {
        DateTime w = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
        return DateTime.SpecifyKind(w, DateTimeKind.Unspecified);
    }

    static DateTime ToUtc(DateTime wall, TimeZoneInfo tz)
    {
        DateTime w = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        // Skipped by spring-forward: read it with the standard offset, i.e. just after the jump.
        if (tz.IsInvalidTime(w)) return DateTime.SpecifyKind(w - tz.BaseUtcOffset, DateTimeKind.Utc);
        if (tz.IsAmbiguousTime(w))
        {
            // The repeated hour. If the caller means "now", the real clock says which pass this is;
            // otherwise take the first pass (the larger offset).
            DateTime first = DateTime.MaxValue, nearest = DateTime.MaxValue;
            double best = double.MaxValue;
            foreach (TimeSpan off in tz.GetAmbiguousTimeOffsets(w))
            {
                DateTime u = DateTime.SpecifyKind(w - off, DateTimeKind.Utc);
                double gap = Math.Abs((u - DateTime.UtcNow).TotalMinutes);
                if (u < first) first = u;
                if (gap < best) { best = gap; nearest = u; }
            }
            return best < 30 ? nearest : first;
        }
        return TimeZoneInfo.ConvertTimeToUtc(w, tz);
    }

    // The six times of one local calendar date as UTC instants, rounded, with all offsets applied.
    static DateTime[] Instants(PrayerSettings s, City c, TimeZoneInfo tz, DateTime date)
    {
        string key = IsMethod(s.Method) ? s.Method : c.Method;
        Params p = MethodParams(key);
        int ishaInterval = p.IshaInterval;
        if (ishaInterval > 0)
        {
            int y, m, d;
            HijriParts(date, s.HijriOffset, out y, out m, out d);
            if (m == 9) ishaInterval = p.RamadanIshaInterval;
        }

        double lat = c.Latitude, lng = c.Longitude;
        DateTime solarDay = date;
        double[] h = Solar(solarDay, lat, lng, p, ishaInterval, s.HanafiAsr ? 2 : 1);
        // Near the date line the solar day of a civil date can be the neighbouring UTC day.
        DateTime noonDate = ToWall(Utc(solarDay, h[2]), tz).Date;
        if (noonDate != date)
        {
            solarDay = date.AddDays((date - noonDate).TotalDays);
            h = Solar(solarDay, lat, lng, p, ishaInterval, s.HanafiAsr ? 2 : 1);
        }

        var result = new DateTime[6];
        for (int i = 0; i < 6; i++)
        {
            result[i] = RoundMinute(Utc(solarDay, h[i])).AddMinutes(p.Offsets[i]);
            // Near the polar circles the fixed offsets can swap neighbours by a minute or so.
            if (i > 0 && result[i] < result[i - 1]) result[i] = result[i - 1];
        }
        for (int i = 0; i < 6; i++)
            if (s.Adjust != null && i < s.Adjust.Length) result[i] = result[i].AddMinutes(s.Adjust[i]);
        return result;
    }

    static DateTime Utc(DateTime day, double hours)
    {
        return DateTime.SpecifyKind(day, DateTimeKind.Utc).AddTicks((long)(hours * TimeSpan.TicksPerHour));
    }

    static DateTime RoundMinute(DateTime t)
    {
        long ticks = t.Ticks + TimeSpan.TicksPerMinute / 2;
        return new DateTime(ticks - ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);
    }

    // ---------------------------------------------------------------- astronomy

    const double Rad = Math.PI / 180;
    const double HorizonAngle = 0.833;   // refraction + solar radius
    const double FallbackLatitude = 48.5;

    // Returns UT hours of Fajr, Sunrise, Dhuhr, Asr, Maghrib, Isha counted from 00:00 UT of 'day'.
    static double[] Solar(DateTime day, double lat, double lng, Params p, int ishaInterval, int asrFactor)
    {
        double jd = Julian(day) - lng / (15 * 24.0);

        double sunrise = SunAngleTime(jd, lat, HorizonAngle, 6, true);
        double sunset = SunAngleTime(jd, lat, HorizonAngle, 18, false);
        // Polar day or night: no sunrise or sunset. Use the times of latitude 48.5 (nearest-latitude rule).
        if (double.IsNaN(sunrise) || double.IsNaN(sunset))
        {
            lat = lat < 0 ? -FallbackLatitude : FallbackLatitude;
            sunrise = SunAngleTime(jd, lat, HorizonAngle, 6, true);
            sunset = SunAngleTime(jd, lat, HorizonAngle, 18, false);
        }

        double dhuhr = MidDay(jd, 12 / 24.0);
        double decl, eqt;
        SunPosition(jd + 13 / 24.0, out decl, out eqt);
        double asrAngle = -Math.Atan(1 / (asrFactor + Math.Tan(Math.Abs(lat * Rad - decl * Rad)))) / Rad;
        double asr = SunAngleTime(jd, lat, asrAngle, 13, false);
        // Just short of the polar circles the Asr altitude may be unreachable; take the midpoint.
        if (double.IsNaN(asr)) asr = (dhuhr + sunset) / 2;

        // Angle-based high latitude rule: twilight never longer than angle/60 of the night.
        double night = FixHour(sunrise - sunset);
        double fajr = SunAngleTime(jd, lat, p.FajrAngle, 5, true);
        double portion = p.FajrAngle / 60 * night;
        if (double.IsNaN(fajr) || FixHour(sunrise - fajr) > portion) fajr = sunrise - portion;

        double isha;
        if (ishaInterval > 0)
            isha = sunset + Math.Min(ishaInterval / 60.0, night / 2);
        else
        {
            isha = SunAngleTime(jd, lat, p.IshaAngle, 18, false);
            portion = p.IshaAngle / 60 * night;
            if (double.IsNaN(isha) || FixHour(isha - sunset) > portion) isha = sunset + portion;
        }

        double[] t = { fajr, sunrise, dhuhr, asr, sunset, isha };
        for (int i = 0; i < 6; i++) t[i] -= lng / 15;
        return t;
    }

    static double Julian(DateTime d)
    {
        int y = d.Year, m = d.Month;
        if (m <= 2) { y -= 1; m += 12; }
        double a = Math.Floor(y / 100.0), b = 2 - a + Math.Floor(a / 4);
        return Math.Floor(365.25 * (y + 4716)) + Math.Floor(30.6001 * (m + 1)) + d.Day + b - 1524.5;
    }

    // Declination (degrees) and equation of time (hours).
    static void SunPosition(double jd, out double decl, out double eqt)
    {
        double D = jd - 2451545.0;
        double g = FixAngle(357.529 + 0.98560028 * D);
        double q = FixAngle(280.459 + 0.98564736 * D);
        double L = FixAngle(q + 1.915 * Math.Sin(g * Rad) + 0.020 * Math.Sin(2 * g * Rad));
        double e = 23.439 - 0.00000036 * D;
        double ra = Math.Atan2(Math.Cos(e * Rad) * Math.Sin(L * Rad), Math.Cos(L * Rad)) / Rad / 15;
        eqt = q / 15 - FixHour(ra);
        if (eqt > 12) eqt -= 24;
        if (eqt < -12) eqt += 24;
        decl = Math.Asin(Math.Sin(e * Rad) * Math.Sin(L * Rad)) / Rad;
    }

    // Local mean time of solar noon.
    static double MidDay(double jd, double portion)
    {
        double decl, eqt;
        SunPosition(jd + portion, out decl, out eqt);
        return 12 - eqt;
    }

    // Local mean time at which the sun is 'angle' degrees below the horizon; NaN if it never is.
    static double SunAngleTime(double jd, double lat, double angle, double guessHour, bool beforeNoon)
    {
        double decl, eqt;
        SunPosition(jd + guessHour / 24, out decl, out eqt);
        double noon = MidDay(jd, guessHour / 24);
        double cos = (-Math.Sin(angle * Rad) - Math.Sin(decl * Rad) * Math.Sin(lat * Rad)) /
                     (Math.Cos(decl * Rad) * Math.Cos(lat * Rad));
        if (!(cos >= -1 && cos <= 1)) return double.NaN;
        double span = Math.Acos(cos) / Rad / 15;
        return noon + (beforeNoon ? -span : span);
    }

    static double FixAngle(double a) { a %= 360; return a < 0 ? a + 360 : a; }
    static double FixHour(double a) { a %= 24; return a < 0 ? a + 24 : a; }
}
