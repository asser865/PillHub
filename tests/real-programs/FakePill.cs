// A pretend pill for the tests. It leaves notes about what happened to it in its own folder.
using System; using System.IO; using System.Reflection; using System.Threading;
[assembly: AssemblyVersion("1.0.0.0")]
static class FakePill
{
    static int Main(string[] args)
    {
        string folder = AppDomain.CurrentDomain.BaseDirectory;
        string own = Path.GetFileNameWithoutExtension(Assembly.GetExecutingAssembly().Location);
        Action<string> note = delegate(string s) { File.AppendAllText(Path.Combine(folder, "notes.txt"), s + "\n"); };
#if BROKEN
        return 7;
#endif
        if (File.Exists(Path.Combine(folder, "crash"))) { note("crashed"); return 3; }
        bool first;
        using (new Mutex(true, @"Local\PillHubTest.Fake" + own, out first))
        {
            if (args.Length == 1 && args[0] == "--quit")
            {
                EventWaitHandle ev; // reaches a copy that was not started by the hub
                if (EventWaitHandle.TryOpenExisting(@"Local\PillHubTest.Quit" + own, out ev)) ev.Set();
                return 0;
            }
            if (!first) return 0;
            string name = Environment.GetEnvironmentVariable("PILLHUB_QUIT");
            note("started " + VERSION.Text + " hub=" + Environment.GetEnvironmentVariable("PILLHUB"));
            using (var quit = new EventWaitHandle(false, EventResetMode.ManualReset, string.IsNullOrEmpty(name) ? @"Local\PillHubTest.Quit" + own : name))
                while (!quit.WaitOne(100)) if (File.Exists(Path.Combine(folder, "leave"))) { File.Delete(Path.Combine(folder, "leave")); note("left"); return 0; }
            note("closed");
        }
        return 0;
    }
}
