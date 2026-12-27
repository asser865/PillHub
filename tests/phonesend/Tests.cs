// Tests for PhoneSend. They talk to a fake Telegram on this PC and use their own private
// desktop and clipboard, so the real clipboard, folders and settings are never touched.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace PhoneSend
{
    internal sealed class FakeCall
    {
        public string Method;
        public Dictionary<string, object> Fields = new Dictionary<string, object>();
        public string Text;        // message text after HTML parsing
        public bool WholeTextIsCode;
        public string FileName;
        public byte[] FileBytes;
        public DateTime Time = DateTime.UtcNow;
    }

    // Behaves like the parts of Telegram that PhoneSend uses, including its limits.
    internal sealed class FakeTelegram : IDisposable
    {
        public const string Token = "123456789:TEST_token_for_the_fake_server_only";
        public const long Me = 777000111222;
        public const long Stranger = 5550001;

        private readonly HttpListener listener = new HttpListener();
        private readonly SortedDictionary<long, Dictionary<string, object>> updates = new SortedDictionary<long, Dictionary<string, object>>();
        private readonly List<FakeCall> calls = new List<FakeCall>();
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
        public readonly string Address;
        public long NextId = 1000;
        public int DropNext, RateLimitNext, ServerErrorNext, LoginPageNext, TruncateNext, RejectPhotoNext;
        public bool WebhookActive, TokenRevoked, Offline;
        public int Polls;

        public FakeTelegram()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Address = "http://localhost:" + port;
            listener.Prefixes.Add(Address + "/");
            listener.Start();
            Thread thread = new Thread(Accept);
            thread.IsBackground = true;
            thread.Start();
        }

        public void Dispose() { listener.Close(); }

        public List<FakeCall> Calls(string method)
        {
            lock (calls) return calls.FindAll(delegate(FakeCall c) { return c.Method == method; });
        }

        public int WaitingUpdates { get { lock (updates) return updates.Count; } }

        public long AddMessage(long sender, Dictionary<string, object> content)
        {
            return AddMessage(sender, sender, "private", content);
        }

        public long AddMessage(long sender, long chat, string chatType, Dictionary<string, object> content)
        {
            Dictionary<string, object> message = new Dictionary<string, object>(content);
            message["message_id"] = 1;
            message["date"] = 1766500000;
            message["from"] = Map("id", sender, "is_bot", false, "first_name", "X");
            message["chat"] = Map("id", chat, "type", chatType);
            lock (updates)
            {
                long id = NextId++;
                updates[id] = Map("update_id", id, "message", message);
                return id;
            }
        }

        public long AddText(long sender, string text) { return AddMessage(sender, Map("text", text)); }

        public string AddFile(string path, byte[] bytes)
        {
            lock (Files) Files[path] = bytes;
            return "id:" + path;
        }

        public static Dictionary<string, object> Map(params object[] pairs)
        {
            Dictionary<string, object> map = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) map[(string)pairs[i]] = pairs[i + 1];
            return map;
        }

        private void Accept()
        {
            while (true)
            {
                HttpListenerContext context;
                try { context = listener.GetContext(); }
                catch (HttpListenerException) { return; }
                catch (ObjectDisposedException) { return; }
                catch (InvalidOperationException) { return; }
                Thread thread = new Thread(delegate() { Serve(context); });
                thread.IsBackground = true;
                thread.Start();
            }
        }

        private static bool Take(ref int counter)
        {
            if (Interlocked.Decrement(ref counter) >= 0) return true;
            Interlocked.Increment(ref counter);
            return false;
        }

        private void Serve(HttpListenerContext context)
        {
            try
            {
                byte[] body;
                using (MemoryStream copy = new MemoryStream())
                {
                    context.Request.InputStream.CopyTo(copy);
                    body = copy.ToArray();
                }
                if (Offline || Take(ref DropNext)) { context.Response.Abort(); return; }
                if (Take(ref LoginPageNext)) { Reply(context, 200, "<html>Please log in</html>"); return; }
                if (Take(ref ServerErrorNext)) { Reply(context, 502, "<html>Bad Gateway</html>"); return; }
                if (Take(ref RateLimitNext))
                {
                    Reply(context, 429, "{\"ok\":false,\"error_code\":429,\"description\":\"Too Many Requests: retry after 3\",\"parameters\":{\"retry_after\":3}}");
                    return;
                }

                string path = Uri.UnescapeDataString(context.Request.Url.AbsolutePath);
                if (path.StartsWith("/file/bot" + Token + "/")) { ServeFile(context, path.Substring(("/file/bot" + Token + "/").Length)); return; }
                if (TokenRevoked) { Fail(context, 401, "Unauthorized"); return; }
                if (!path.StartsWith("/bot" + Token + "/")) { Fail(context, 404, "Not Found"); return; }

                FakeCall call = new FakeCall();
                call.Method = path.Substring(("/bot" + Token + "/").Length);
                string type = context.Request.ContentType ?? "";
                if (type.StartsWith("multipart/form-data")) ReadMultipart(call, type, body);
                else if (body.Length > 0) call.Fields = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(body));
                Answer(context, call);
            }
            catch (HttpListenerException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            catch (IOException) { }
        }

        private void Answer(HttpListenerContext context, FakeCall call)
        {
            string error = null;
            object result = Map("message_id", 1);
            switch (call.Method)
            {
                case "getMe":
                    result = Map("id", 123456789, "is_bot", true, "first_name", "Work PC", "username", "work_pc_bot");
                    break;
                case "getUpdates":
                    if (WebhookActive) { Fail(context, 409, "Conflict: can't use getUpdates method while webhook is active"); return; }
                    result = Poll(call);
                    break;
                case "getFile":
                    string name = ((string)call.Fields["file_id"]).Substring(3);
                    byte[] bytes;
                    lock (Files) if (!Files.TryGetValue(name, out bytes)) error = "Bad Request: wrong file_id or the file is temporarily unavailable";
                    if (bytes != null && bytes.Length > 20 * 1024 * 1024) error = "Bad Request: file is too big";
                    result = Map("file_id", call.Fields["file_id"], "file_path", name);
                    break;
                case "sendMessage": error = CheckText(call); break;
                case "sendPhoto": error = CheckPhoto(call); break;
                case "sendDocument":
                    if (call.FileBytes == null || call.FileBytes.Length == 0) error = "Bad Request: file must be non-empty";
                    if (call.FileBytes != null && call.FileBytes.Length > 50 * 1024 * 1024) { Fail(context, 413, "Request Entity Too Large"); return; }
                    break;
                default: Fail(context, 404, "Not Found"); return;
            }
            if (error != null) { Fail(context, 400, error); return; }
            if (call.Method != "getUpdates") lock (calls) calls.Add(call);
            Reply(context, 200, "{\"ok\":true,\"result\":" + ToJson(result) + "}");
        }

        // Telegram escapes "/" in its JSON.
        private static string ToJson(object value) { return new JavaScriptSerializer().Serialize(value).Replace("/", "\\/"); }

        private object Poll(FakeCall call)
        {
            object value;
            long offset = call.Fields.TryGetValue("offset", out value) ? Convert.ToInt64(value) : 0;
            int wait = call.Fields.TryGetValue("timeout", out value) ? Convert.ToInt32(value) : 0;
            Interlocked.Increment(ref Polls);
            DateTime end = DateTime.UtcNow.AddSeconds(wait);
            while (true)
            {
                lock (updates)
                {
                    List<long> old = new List<long>();
                    foreach (long id in updates.Keys) if (id < offset) old.Add(id);
                    foreach (long id in old) updates.Remove(id);
                    if (updates.Count > 0)
                    {
                        List<object> batch = new List<object>();
                        foreach (Dictionary<string, object> update in updates.Values) if (batch.Count < 100) batch.Add(update);
                        return batch;
                    }
                }
                if (Offline || DateTime.UtcNow >= end) return new object[0];
                Thread.Sleep(15);
            }
        }

        private static string CheckText(FakeCall call)
        {
            string text = (string)call.Fields["text"];
            object mode;
            if (call.Fields.TryGetValue("parse_mode", out mode))
            {
                if ((string)mode != "HTML") return "Bad Request: unsupported parse_mode";
                Match whole = Regex.Match(text, "^<code>(.*)</code>$", RegexOptions.Singleline);
                call.WholeTextIsCode = whole.Success;
                if (whole.Success) text = whole.Groups[1].Value;
                if (text.IndexOf('<') >= 0 || text.IndexOf('>') >= 0 || Regex.IsMatch(text, "&(?!(lt|gt|amp|quot);)"))
                    return "Bad Request: can't parse entities";
                text = text.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&amp;", "&");
            }
            if (text.Trim().Length == 0) return "Bad Request: message text is empty";
            if (text.Length > 4096) return "Bad Request: message is too long";
            call.Text = text;
            return null;
        }

        private string CheckPhoto(FakeCall call)
        {
            if (Take(ref RejectPhotoNext)) return "Bad Request: PHOTO_INVALID_DIMENSIONS";
            if (call.FileBytes == null || call.FileBytes.Length == 0) return "Bad Request: file must be non-empty";
            if (call.FileBytes.Length > 10 * 1024 * 1024) return "Bad Request: file is too big for a photo";
            using (Image image = Image.FromStream(new MemoryStream(call.FileBytes)))
            {
                if (image.Width + image.Height > 10000 || Math.Max(image.Width, image.Height) > 20 * Math.Min(image.Width, image.Height))
                    return "Bad Request: PHOTO_INVALID_DIMENSIONS";
            }
            return null;
        }

        private static void ReadMultipart(FakeCall call, string type, byte[] body)
        {
            // Latin-1 keeps every byte as one character, so positions match the raw bytes.
            Encoding raw = Encoding.GetEncoding(28591);
            string text = raw.GetString(body);
            string boundary = "--" + type.Substring(type.IndexOf("boundary=") + 9);
            string[] parts = text.Split(new string[] { boundary }, StringSplitOptions.None);
            for (int i = 1; i < parts.Length - 1; i++)
            {
                int split = parts[i].IndexOf("\r\n\r\n");
                string head = Encoding.UTF8.GetString(raw.GetBytes(parts[i].Substring(0, split)));
                byte[] value = raw.GetBytes(parts[i].Substring(split + 4, parts[i].Length - split - 6));
                string name = Regex.Match(head, " name=\"([^\"]*)\"").Groups[1].Value;
                Match file = Regex.Match(head, "filename=\"([^\"]*)\"");
                if (file.Success) { call.FileName = file.Groups[1].Value; call.FileBytes = value; }
                else call.Fields[name] = Encoding.UTF8.GetString(value);
            }
        }

        private void ServeFile(HttpListenerContext context, string name)
        {
            byte[] bytes;
            lock (Files) if (!Files.TryGetValue(name, out bytes)) bytes = null;
            if (bytes == null) { Fail(context, 404, "Not Found"); return; }
            context.Response.ContentLength64 = bytes.Length;
            if (Take(ref TruncateNext))
            {
                context.Response.OutputStream.Write(bytes, 0, bytes.Length / 2);
                context.Response.OutputStream.Flush();
                context.Response.Abort();
                return;
            }
            context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            context.Response.Close();
        }

        private static void Fail(HttpListenerContext context, int code, string description)
        {
            Reply(context, code, "{\"ok\":false,\"error_code\":" + code + ",\"description\":" + ToJson(description) + "}");
        }

        private static void Reply(HttpListenerContext context, int code, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            context.Response.StatusCode = code;
            context.Response.ContentLength64 = bytes.Length;
            context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            context.Response.Close();
        }
    }

    internal static partial class Tests
    {
        internal const string Arabic = "\u0645\u0631\u062d\u0628\u0627 \u0628\u0643";
        private static StreamWriter log;
        private static int passed, failed;
        // Each group runs in its own process, all at the same time. They share one private clipboard,
        // so every test that uses the clipboard belongs to the last group.
        private static string[] Groups = { "telegram", "send", "receive", "program", "pill", "endurance" }; // only "program" may use the clipboard, which they share
        private static string group, only;
        internal static string Root;

        private static void Test(string name, Action body)
        {
            string kind = name.Substring(0, name.IndexOf(':'));
            if ((Array.IndexOf(Groups, kind) < 0 ? "program" : kind) != group || only != null && !name.StartsWith(only)) return;
            Stopwatch time = Stopwatch.StartNew();
            try
            {
                body();
                passed++;
                log.WriteLine("PASS  " + name + "  (" + (time.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s)");
            }
            catch (Exception e)
            {
                failed++;
                log.WriteLine("FAIL  " + name + "\r\n      " + e.ToString().Replace("\r\n", "\r\n      "));
            }
            log.Flush();
        }

        internal static void Check(bool condition, string what)
        {
            if (!condition) throw new Exception("Expected: " + what);
        }

        internal static void Same(object expected, object actual, string what)
        {
            if (!object.Equals(expected, actual)) throw new Exception(what + ": expected <" + expected + "> but got <" + actual + ">");
        }

        internal static void SameBytes(byte[] expected, byte[] actual, string what)
        {
            Check(actual != null && Convert.ToBase64String(expected) == Convert.ToBase64String(actual), what + " has the same bytes");
        }

        internal static void WaitFor(Func<bool> condition, string what)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(15);
            while (!condition())
            {
                if (DateTime.UtcNow > end) throw new Exception("Timed out waiting for: " + what);
                // Join, unlike Sleep, keeps answering Windows messages. A clipboard owner that does not
                // answer blocks every program that reads the clipboard.
                Thread.CurrentThread.Join(15);
            }
        }

        internal static TelegramException Fails(Action action)
        {
            try { action(); }
            catch (TelegramException e) { return e; }
            throw new Exception("Expected a TelegramException");
        }

        internal static string NewFolder()
        {
            string folder = Path.Combine(Root, Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(folder);
            return folder;
        }

        internal static byte[] RandomBytes(int length)
        {
            byte[] bytes = new byte[length];
            new Random(length).NextBytes(bytes);
            return bytes;
        }

        // ------------------------------------------------ Telegram layer

        private static void TelegramTests()
        {
            Test("telegram: getMe answers", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    TelegramClient client = new TelegramClient(fake.Address, FakeTelegram.Token);
                    Same("work_pc_bot", Json.GetText(client.Call("getMe", new Dictionary<string, object>()), "username"), "bot name");
                }
            });
            Test("telegram: wrong and revoked tokens are recognised and never shown", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    string wrong = "999999999:WRONG_secret_token_value_1234567890";
                    TelegramException e = Fails(delegate { new TelegramClient(fake.Address, wrong).Call("getMe", new Dictionary<string, object>()); });
                    Same(TelegramError.BadToken, e.Error, "error");
                    Check(e.ToString().IndexOf("WRONG") < 0, "no token in the error");
                    fake.TokenRevoked = true;
                    e = Fails(delegate { new TelegramClient(fake.Address, FakeTelegram.Token).GetUpdates(0, 0); });
                    Same(TelegramError.BadToken, e.Error, "error");
                    e = Fails(delegate { new TelegramClient("http://localhost:1", wrong).GetUpdates(0, 0); });
                    Same(TelegramError.Network, e.Error, "error");
                    Check((e + e.Friendly).IndexOf("WRONG") < 0, "no token in the network error");
                }
            });
            Test("telegram: every kind of failure is recognised", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    TelegramClient client = new TelegramClient(fake.Address, FakeTelegram.Token);
                    Action me = delegate { client.Call("getMe", new Dictionary<string, object>()); };
                    fake.LoginPageNext = 1; Same(TelegramError.Network, Fails(me).Error, "login page");
                    fake.ServerErrorNext = 1; Same(TelegramError.ServerProblem, Fails(me).Error, "502");
                    fake.RateLimitNext = 1; TelegramException e = Fails(me);
                    Same(TelegramError.RateLimited, e.Error, "429"); Same(3, e.RetryAfterSeconds, "retry_after");
                    fake.WebhookActive = true; Same(TelegramError.Conflict, Fails(delegate { client.GetUpdates(0, 0); }).Error, "409");
                }
            });
            Test("telegram: retries wait as Telegram asks and then succeed", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    TelegramClient client = new TelegramClient(fake.Address, FakeTelegram.Token);
                    List<int> pauses = new List<int>();
                    fake.RateLimitNext = 1;
                    Retry.Run<object>(delegate { return client.Call("getMe", new Dictionary<string, object>()); }, pauses.Add);
                    Same("3000", string.Join(",", pauses), "pauses");
                    pauses.Clear();
                    fake.ServerErrorNext = 2;
                    Retry.Run<object>(delegate { return client.Call("getMe", new Dictionary<string, object>()); }, pauses.Add);
                    Same("2000,4000", string.Join(",", pauses), "pauses");
                    pauses.Clear();
                    fake.Offline = true;
                    Fails(delegate { Retry.Run<object>(delegate { return client.Call("getMe", new Dictionary<string, object>()); }, pauses.Add); });
                    Same(3, pauses.Count, "gives up after 4 tries");
                }
            });
            Test("telegram: upload keeps bytes and an Arabic file name", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    TelegramClient client = new TelegramClient(fake.Address, FakeTelegram.Token);
                    byte[] data = RandomBytes(300000);
                    Dictionary<string, string> fields = new Dictionary<string, string>();
                    fields["chat_id"] = "5";
                    client.Upload("sendDocument", fields, "document", Arabic + ".bin", new MemoryStream(data), data.Length);
                    FakeCall call = fake.Calls("sendDocument")[0];
                    Same(Arabic + ".bin", call.FileName, "file name");
                    Same("5", call.Fields["chat_id"], "chat");
                    SameBytes(data, call.FileBytes, "upload");
                }
            });
            Test("telegram: a file that shrinks while uploading is reported as a file problem", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    TelegramClient client = new TelegramClient(fake.Address, FakeTelegram.Token);
                    bool reported = false;
                    try { client.Upload("sendDocument", new Dictionary<string, string>(), "document", "a", new MemoryStream(new byte[10]), 5000); }
                    catch (LocalFileException) { reported = true; }
                    Check(reported, "LocalFileException");
                }
            });
            Test("telegram: download works, and a cut download is never taken as complete", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    TelegramClient client = new TelegramClient(fake.Address, FakeTelegram.Token);
                    byte[] data = RandomBytes(400000);
                    string id = fake.AddFile("documents/file 1%.bin", data);
                    MemoryStream target = new MemoryStream();
                    client.Download(client.GetFilePath(id), target);
                    SameBytes(data, target.ToArray(), "download");
                    fake.TruncateNext = 1;
                    Same(TelegramError.Network, Fails(delegate { client.Download("documents/file 1%.bin", new MemoryStream()); }).Error, "cut download");
                    Same(TelegramError.Rejected, Fails(delegate { client.Download("missing", new MemoryStream()); }).Error, "missing file");
                }
            });
            Test("telegram: polling waits, wakes up, confirms, and can be aborted", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    TelegramClient client = new TelegramClient(fake.Address, FakeTelegram.Token);
                    ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(200); fake.AddText(1, "/Date(12)/"); });
                    IList updates = client.GetUpdates(0, 10);
                    Same(1, updates.Count, "updates");
                    Same("/Date(12)/", Json.GetText(Json.Get(updates[0], "message"), "text"), "text that looks like a date");
                    Same(0, client.GetUpdates(Json.GetNumber(updates[0], "update_id") + 1, 0).Count, "updates after confirming");
                    Stopwatch watch = Stopwatch.StartNew();
                    ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(300); client.AbortPoll(); });
                    Same(TelegramError.Network, Fails(delegate { client.GetUpdates(0, 10); }).Error, "aborted");
                    Check(watch.ElapsedMilliseconds < 4000, "abort is immediate");
                }
            });
        }

        // ------------------------------------------------ PC to phone

        private static byte[] Png(int width, int height, bool noise)
        {
            using (Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            using (MemoryStream stream = new MemoryStream())
            {
                if (noise)
                {
                    BitmapData bits = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, bitmap.PixelFormat);
                    byte[] bytes = RandomBytes(bits.Stride * height);
                    Marshal.Copy(bytes, 0, bits.Scan0, bytes.Length);
                    bitmap.UnlockBits(bits);
                }
                bitmap.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }

        private static Outgoing TextItem(string text)
        {
            return Outgoing.FromData(new DataObject(DataFormats.UnicodeText, text));
        }

        private static void WithSender(Action<FakeTelegram, Sender, List<int>> body)
        {
            using (FakeTelegram fake = new FakeTelegram())
            {
                List<int> pauses = new List<int>();
                body(fake, new Sender(new TelegramClient(fake.Address, FakeTelegram.Token), FakeTelegram.Me, pauses.Add), pauses);
            }
        }

        private static string Letters(string text) { return Regex.Replace(text, "\\s", ""); }

        private static void SenderTests()
        {
            Test("send: short text arrives exactly, as tap-to-copy", delegate
            {
                WithSender(delegate(FakeTelegram fake, Sender sender, List<int> pauses)
                {
                    foreach (string text in new string[] { "Hello", "https://example.com/a?b=1&c=<2>", "if (a < b && c > d) { \"x\" &amp; }", "line 1\nline 2", Arabic, "\uD83D\uDE00" })
                    {
                        Report report = sender.Send(TextItem(text));
                        Check(!report.IsProblem, "sent, but: " + report.Text);
                        List<FakeCall> calls = fake.Calls("sendMessage");
                        FakeCall call = calls[calls.Count - 1];
                        Same(text, call.Text, "text");
                        Check(call.WholeTextIsCode, "the text is tap-to-copy");
                        Same(FakeTelegram.Me, Convert.ToInt64(call.Fields["chat_id"]), "chat");
                    }
                    Same(6, fake.Calls("sendMessage").Count, "messages");
                });
            });
            Test("send: long text is split at line ends, nothing is lost, one message per second", delegate
            {
                WithSender(delegate(FakeTelegram fake, Sender sender, List<int> pauses)
                {
                    StringBuilder text = new StringBuilder();
                    for (int i = 0; i < 600; i++) text.Append("Line ").Append(i).Append(" <b> & ").Append(Arabic).Append("\r\n");
                    Report report = sender.Send(TextItem(text.ToString()));
                    List<FakeCall> calls = fake.Calls("sendMessage");
                    Check(calls.Count > 2, "several messages");
                    Same("Text, in " + calls.Count + " messages", report.Text, "report");
                    StringBuilder all = new StringBuilder();
                    foreach (FakeCall call in calls) { all.Append(call.Text); Check(call.Text.StartsWith("Line "), "cut at a line end"); }
                    Same(Letters(text.ToString()), Letters(all.ToString()), "all text");
                    Same(calls.Count - 1, pauses.Count, "pauses between messages");
                });
            });
            Test("send: text without spaces is split without breaking emoji or accents", delegate
            {
                string family = "\uD83D\uDC68\u200D\uD83D\uDC69\u200D\uD83D\uDC67";
                foreach (string unit in new string[] { "\uD83D\uDE00", "e\u0301", "\u0628\u064E\u0651", family, "\uD83D\uDC4D\uD83C\uDFFD" })
                {
                    StringBuilder text = new StringBuilder("x");
                    while (text.Length < 13000) text.Append(unit);
                    List<string> parts = TextSplitter.Split(text.ToString(), 4096);
                    Same(text.ToString(), string.Join("", parts), "joined text");
                    for (int i = 0; i < parts.Count; i++)
                    {
                        Check(parts[i].Length <= 4096, "at most 4096");
                        if (i > 0) Check(parts[i].StartsWith(unit), "part starts with a whole character");
                    }
                }
            });
            Test("send: splitter handles every length around the limit and blank stretches", delegate
            {
                foreach (int length in new int[] { 1, 4095, 4096, 4097, 8191, 8192, 8193 })
                {
                    List<string> parts = TextSplitter.Split(new string('a', length), 4096);
                    Same((length + 4095) / 4096, parts.Count, "parts for " + length);
                    Same(length, string.Join("", parts).Length, "length");
                }
                foreach (string part in TextSplitter.Split("a" + new string('\n', 9000) + "b", 4096))
                    Check(part.Trim().Length > 0 && part.Length <= 4096, "no blank part");
            });
            Test("send: a huge text becomes one file", delegate
            {
                WithSender(delegate(FakeTelegram fake, Sender sender, List<int> pauses)
                {
                    string text = new string('z', 200000) + Arabic;
                    Check(!sender.Send(TextItem(text)).IsProblem, "sent");
                    Same(0, fake.Calls("sendMessage").Count, "messages");
                    Same("text.txt", fake.Calls("sendDocument")[0].FileName, "name");
                    Same(text, Encoding.UTF8.GetString(fake.Calls("sendDocument")[0].FileBytes), "content");
                });
            });
            Test("send: a picture goes as a photo; one outside the photo limits goes as a file", delegate
            {
                WithSender(delegate(FakeTelegram fake, Sender sender, List<int> pauses)
                {
                    DataObject data = new DataObject();
                    data.SetData(DataFormats.Bitmap, new Bitmap(320, 200));
                    Check(!sender.Send(Outgoing.FromData(data)).IsProblem, "sent");
                    using (Image image = Image.FromStream(new MemoryStream(fake.Calls("sendPhoto")[0].FileBytes)))
                        Same(new Size(320, 200), image.Size, "picture size");

                    Outgoing item = new Outgoing();
                    item.Picture = Png(3000, 100, false); // too narrow
                    Check(!sender.Send(item).IsProblem, "narrow sent");
                    item.Picture = Png(6000, 5000, false); // too many pixels
                    Check(!sender.Send(item).IsProblem, "wide sent");
                    item.Picture = Png(2000, 2000, true); // over 10 MB
                    Check(item.Picture.Length > 10 * 1024 * 1024, "test picture is over 10 MB");
                    Check(!sender.Send(item).IsProblem, "heavy sent");
                    fake.RejectPhotoNext = 1;
                    item.Picture = Png(50, 50, false);
                    Check(!sender.Send(item).IsProblem, "refused photo sent as a file");
                    Same(1, fake.Calls("sendPhoto").Count, "photos");
                    Same(4, fake.Calls("sendDocument").Count, "files");
                });
            });
            Test("send: files keep their Arabic name and exact content", delegate
            {
                WithSender(delegate(FakeTelegram fake, Sender sender, List<int> pauses)
                {
                    string folder = NewFolder();
                    byte[] data = RandomBytes(150000);
                    string first = Path.Combine(folder, Arabic + ".pdf"), second = Path.Combine(folder, "a & b's (1).txt");
                    File.WriteAllBytes(first, data);
                    File.WriteAllBytes(second, data);
                    Report report = sender.Send(Outgoing.FromFiles(new string[] { first }));
                    Same(Arabic + ".pdf", report.Text, "report");
                    using (new FileStream(second, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) // open in another program
                        Same("2 files", sender.Send(Outgoing.FromFiles(new string[] { first, second })).Text, "report");
                    List<FakeCall> calls = fake.Calls("sendDocument");
                    Same(3, calls.Count, "files");
                    Same(Arabic + ".pdf", calls[0].FileName, "name");
                    Same("a & b's (1).txt", calls[2].FileName, "name");
                    Same("true", calls[0].Fields["disable_content_type_detection"], "sent unchanged");
                    SameBytes(data, calls[0].FileBytes, "file");
                });
            });
            Test("send: too big, empty, missing, locked and folder each get a clear message", delegate
            {
                WithSender(delegate(FakeTelegram fake, Sender sender, List<int> pauses)
                {
                    string folder = NewFolder();
                    string big = Path.Combine(folder, "big.bin"), limit = Path.Combine(folder, "limit.bin"), empty = Path.Combine(folder, "empty.txt"), locked = Path.Combine(folder, "locked.txt"), good = Path.Combine(folder, "good.txt");
                    using (FileStream stream = File.Create(big)) stream.SetLength(50L * 1024 * 1024 + 1);
                    using (FileStream stream = File.Create(limit)) stream.SetLength(50L * 1024 * 1024);
                    File.WriteAllText(empty, "");
                    File.WriteAllText(locked, "x");
                    File.WriteAllText(good, "x");
                    Check(sender.Send(Outgoing.FromFiles(new string[] { big })).Text.Contains("up to 50 MB"), "size message");
                    Check(sender.Send(Outgoing.FromFiles(new string[] { empty })).Text.Contains("is empty"), "empty message");
                    Check(sender.Send(Outgoing.FromFiles(new string[] { folder })).Text.Contains("zip"), "folder message");
                    Check(sender.Send(Outgoing.FromFiles(new string[] { good + "x" })).Text.Contains("not found"), "missing message");
                    using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                        Check(sender.Send(Outgoing.FromFiles(new string[] { locked })).Text.Contains("another program"), "locked message");
                    Same(0, fake.Calls("sendDocument").Count, "files sent");
                    Report mixed = sender.Send(Outgoing.FromFiles(new string[] { big, good }));
                    Check(mixed.IsProblem && mixed.Text.Contains("Sent: good.txt") && mixed.Text.Contains("big.bin"), "mixed message");
                    Check(!sender.Send(Outgoing.FromFiles(new string[] { limit })).IsProblem, "exactly 50 MB is sent");
                });
            });
            Test("send: a dropped connection is retried, and a lasting one is reported", delegate
            {
                WithSender(delegate(FakeTelegram fake, Sender sender, List<int> pauses)
                {
                    fake.DropNext = 2;
                    Check(!sender.Send(TextItem("again")).IsProblem, "sent after retries");
                    Same(1, fake.Calls("sendMessage").Count, "messages");
                    string file = Path.Combine(NewFolder(), "f.bin");
                    File.WriteAllBytes(file, RandomBytes(500000));
                    fake.DropNext = 1;
                    Check(!sender.Send(Outgoing.FromFiles(new string[] { file })).IsProblem, "file sent after a retry");
                    SameBytes(RandomBytes(500000), fake.Calls("sendDocument")[0].FileBytes, "file");
                    fake.Offline = true;
                    Report report = sender.Send(TextItem("lost"));
                    Check(report.IsProblem && report.Text.Contains("Check the internet"), "clear message");
                });
            });
            Test("send: files win over text, text wins over a picture, blank is nothing", delegate
            {
                DataObject data = new DataObject();
                data.SetData(DataFormats.Bitmap, new Bitmap(4, 4));
                Check(Outgoing.FromData(data).Picture != null, "picture");
                data.SetData(DataFormats.UnicodeText, "  \r\n");
                Check(Outgoing.FromData(data).Picture != null, "blank text is skipped");
                data.SetData(DataFormats.UnicodeText, "t");
                Check(Outgoing.FromData(data).Text == "t" && Outgoing.FromData(data).Picture == null, "text");
                data.SetData(DataFormats.FileDrop, new string[] { "C:\\x" });
                Check(Outgoing.FromData(data).Files.Length == 1 && Outgoing.FromData(data).Text == null, "files");
                Check(Outgoing.FromData(new DataObject()) == null && Outgoing.FromData(null) == null, "nothing");
                WithSender(delegate(FakeTelegram fake, Sender sender, List<int> pauses)
                {
                    Same("Nothing to send", sender.Send(null).Title, "report");
                });
            });
        }

        // ------------------------------------------------ Phone to PC

        internal sealed class FakeHost : IReceiverHost
        {
            public readonly List<Incoming> Clipboard = new List<Incoming>();
            public readonly List<Report> Reports = new List<Report>();
            public volatile string Status;
            public volatile bool Refused;
            public volatile int BusyTimes;

            public string BreakOn;
            public void SetClipboard(Incoming item)
            {
                if (BreakOn != null && item.Text == BreakOn) throw new NotSupportedException("broken on purpose");
                if (BusyTimes > 0) { BusyTimes--; throw new ExternalException("busy"); }
                lock (Clipboard) Clipboard.Add(item);
            }
            public bool BreakNotify;
            public void Notify(Report report)
            {
                if (BreakNotify)
                {
                    BreakNotify = false;
                    throw new NotSupportedException("broken on purpose");
                }
                lock (Reports) Reports.Add(report);
            }
            public void SetStatus(string text) { Status = text; }
            public void TokenRefused() { Refused = true; }
            public string Texts { get { lock (Clipboard) return string.Join("|", Clipboard.ConvertAll<string>(delegate(Incoming i) { return i.Text ?? Path.GetFileName(i.PictureFile ?? i.File); })); } }
            public string Titles { get { lock (Reports) return string.Join("|", Reports.ConvertAll<string>(delegate(Report r) { return r.Title; })); } }
        }

        internal sealed class FakeHandled : IHandledMessages
        {
            public readonly List<long> Memory = new List<long>();
            public readonly List<long> Disk;
            public FakeHandled(List<long> disk) { Disk = disk; Memory.AddRange(disk); }
            public bool Contains(long id) { return Memory.Contains(id); }
            public void Add(long id) { Memory.Add(id); }
            public void Clear() { Memory.Clear(); }
            public void Save() { Disk.Clear(); Disk.AddRange(Memory); }
        }

        private sealed class Bench : IDisposable
        {
            public readonly FakeTelegram Fake = new FakeTelegram();
            public readonly string Folder = Path.Combine(NewFolder(), "FromPhone");
            public readonly List<long> Disk = new List<long>();
            public FakeHost Host;
            public TextHistory History;
            public string HistoryFile { get { return Path.Combine(Path.GetDirectoryName(Folder), "settings", "history.dat"); } }
            public Receiver Receiver;
            public Thread Thread;

            public Bench() { Restart(); }
            public void Restart()
            {
                Host = new FakeHost();
                History = new TextHistory(HistoryFile);
                Same(null, History.Load(Path.Combine(Folder, "Texts from phone.txt")), "loaded history");
                Receiver = new Receiver(new TelegramClient(Fake.Address, FakeTelegram.Token), FakeTelegram.Me, Folder, new FakeHandled(Disk), Host, History);
            }
            public void Start()
            {
                Thread = new Thread(Receiver.Run);
                Thread.IsBackground = true;
                Thread.Start();
            }
            public string Texts { get { return string.Join("|", Array.ConvertAll<SavedText, string>(History.All(), delegate(SavedText t) { return t.Text; })); } }

            public string[] Saved()
            {
                if (!Directory.Exists(Folder)) return new string[0];
                string[] names = Array.ConvertAll<string, string>(Directory.GetFiles(Folder), Path.GetFileName);
                Array.Sort(names, StringComparer.Ordinal);
                return names;
            }
            public void Dispose()
            {
                Receiver.Stop();
                bool ended = Thread == null || Thread.Join(5000);
                Fake.Dispose();
                Check(ended, "the receiver stops when asked");
            }
        }

        private static Dictionary<string, object> DocumentMessage(FakeTelegram fake, string name, byte[] bytes)
        {
            return FakeTelegram.Map("document", FakeTelegram.Map("file_id", fake.AddFile("documents/" + Guid.NewGuid().ToString("N") + ".bin", bytes), "file_name", name, "file_size", bytes.Length));
        }

        private static Dictionary<string, object> PhotoMessage(FakeTelegram fake)
        {
            string small = fake.AddFile("photos/small.jpg", Png(9, 6, false)), large = fake.AddFile("photos/large.jpg", Png(90, 60, false));
            return FakeTelegram.Map("photo", new object[] {
                FakeTelegram.Map("file_id", small, "width", 9, "height", 6), FakeTelegram.Map("file_id", large, "width", 90, "height", 60) }, "caption", Arabic);
        }

        private static void ReceiverTests()
        {
            Test("receive: text, photo and file reach the PC", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Start();
                    b.Fake.AddText(FakeTelegram.Me, Arabic + " https://a.b/c");
                    WaitFor(delegate { return b.Host.Titles == "Text from phone"; }, "text");
                    Same(Arabic + " https://a.b/c", b.Host.Texts, "clipboard");
                    b.Fake.AddMessage(FakeTelegram.Me, PhotoMessage(b.Fake));
                    WaitFor(delegate { return b.Host.Titles.EndsWith("|Photo from phone"); }, "photo");
                    string photo = b.Host.Clipboard[1].PictureFile;
                    Check(Path.GetFileName(photo).StartsWith("Photo 20") && photo.EndsWith(".jpg"), "photo name, got " + photo);
                    SameBytes(Png(90, 60, false), File.ReadAllBytes(photo), "largest photo");
                    Check(b.Host.Reports[1].Text.Contains(Arabic), "caption is shown");
                    byte[] data = RandomBytes(700000);
                    b.Fake.AddMessage(FakeTelegram.Me, DocumentMessage(b.Fake, Arabic + ".docx", data));
                    WaitFor(delegate { return b.Host.Titles.EndsWith("|File from phone"); }, "file");
                    Same(Arabic + ".docx", Path.GetFileName(b.Host.Clipboard[2].File), "file name");
                    SameBytes(data, File.ReadAllBytes(b.Host.Clipboard[2].File), "file");
                    Same("Connected", b.Host.Status, "status");
                    WaitFor(delegate { return b.Fake.WaitingUpdates == 0; }, "everything confirmed");
                }
            });
            Test("receive: video, audio, voice and round video are saved; other kinds are refused politely", delegate
            {
                using (Bench b = new Bench())
                {
                    string id = b.Fake.AddFile("v/file_1.mp4", RandomBytes(50));
                    b.Fake.AddMessage(FakeTelegram.Me, FakeTelegram.Map("video", FakeTelegram.Map("file_id", id)));
                    b.Fake.AddMessage(FakeTelegram.Me, FakeTelegram.Map("audio", FakeTelegram.Map("file_id", id, "file_name", "song.mp3")));
                    b.Fake.AddMessage(FakeTelegram.Me, FakeTelegram.Map("voice", FakeTelegram.Map("file_id", b.Fake.AddFile("v/file_2.oga", RandomBytes(5)))));
                    b.Fake.AddMessage(FakeTelegram.Me, FakeTelegram.Map("video_note", FakeTelegram.Map("file_id", id)));
                    b.Fake.AddMessage(FakeTelegram.Me, FakeTelegram.Map("location", FakeTelegram.Map("latitude", 1.5)));
                    b.Receiver.PollOnce(0);
                    string saved = Regex.Replace(string.Join("|", b.Saved()), "\\d{4}-\\d\\d-\\d\\d \\d\\d-\\d\\d-\\d\\d", "T");
                    Same("Video T (2).mp4|Video T.mp4|Voice T.oga|song.mp3", saved, "saved files");
                    Same("Not received|4 items from phone", b.Host.Titles, "notifications");
                }
            });
            Test("receive: strangers, groups and the Start button change nothing", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Fake.AddText(FakeTelegram.Stranger, "evil");
                    b.Fake.AddMessage(FakeTelegram.Stranger, DocumentMessage(b.Fake, "evil.exe", RandomBytes(10)));
                    b.Fake.AddMessage(FakeTelegram.Me, -100, "group", FakeTelegram.Map("text", "from a group"));
                    b.Fake.AddMessage(FakeTelegram.Stranger, FakeTelegram.Me, "private", FakeTelegram.Map("text", "wrong sender"));
                    b.Fake.AddMessage(FakeTelegram.Me, FakeTelegram.Stranger, "private", FakeTelegram.Map("text", "wrong chat"));
                    b.Fake.AddText(FakeTelegram.Me, "/start");
                    b.Receiver.PollOnce(0);
                    b.Receiver.PollOnce(0);
                    Same("", b.Host.Texts, "clipboard");
                    Same("", b.Host.Titles, "notifications");
                    Same(0, b.Saved().Length, "saved files");
                    Same("", b.Texts, "saved texts");
                    Same(0, b.Fake.WaitingUpdates, "ignored messages do not come back");
                    Same(0, b.Fake.Calls("sendMessage").Count, "no answer to strangers");
                }
            });
            Test("receive: at startup all files are saved and only the newest item is copied", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Fake.AddText(FakeTelegram.Me, "old text");
                    for (int i = 0; i < 230; i++)
                        if (i % 23 == 0) b.Fake.AddMessage(FakeTelegram.Me, DocumentMessage(b.Fake, "f" + i + ".bin", RandomBytes(10)));
                        else b.Fake.AddText(FakeTelegram.Me, "t" + i);
                    b.Fake.AddText(FakeTelegram.Me, "newest");
                    b.Start();
                    WaitFor(delegate { return b.Host.Titles != ""; }, "notification");
                    Same("newest", b.Host.Texts, "clipboard");
                    Same("232 items from phone", b.Host.Titles, "one notification");
                    Same(10, b.Saved().Length, "saved files");
                    Same(222, b.History.All().Length, "every text is saved");
                    Same("newest", b.History.All()[0].Text, "newest first");
                    Check(b.Host.Reports[0].Text.Contains("to see all texts"), "says where the texts are");
                }
            });
            Test("receive: a text that cannot be saved still reaches the clipboard, and is saved with the next one", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Fake.AddText(FakeTelegram.Me, "first\nsecond line");
                    b.Receiver.PollOnce(0);
                    using (new FileStream(b.HistoryFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        b.Fake.AddText(FakeTelegram.Me, "while the file is locked");
                        b.Receiver.PollOnce(0);
                    }
                    Check(b.Host.Texts.EndsWith("|while the file is locked"), "clipboard");
                    Check(b.Host.Titles.EndsWith("|Text not saved|Text from phone"), "the problem is told, got " + b.Host.Titles);
                    b.Fake.AddText(FakeTelegram.Me, Arabic + " \uD83D\uDE00 <b>&");
                    b.Receiver.PollOnce(0);
                    b.Restart();
                    Same(Arabic + " \uD83D\uDE00 <b>&|while the file is locked|first\nsecond line", b.Texts, "saved texts after a restart");
                    Same(1766500000L, b.History.All()[0].Date, "time from Telegram");
                }
            });
            Test("receive: works after Telegram restarts its message numbers", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Fake.NextId = 900000;
                    b.Fake.AddText(FakeTelegram.Me, "before");
                    b.Receiver.PollOnce(0);
                    b.Receiver.PollOnce(0);
                    b.Fake.NextId = 50; // lower than before
                    b.Fake.AddText(FakeTelegram.Me, "after");
                    b.Receiver.PollOnce(0);
                    Same("before|after", b.Host.Texts, "clipboard");
                }
            });
            Test("receive: a restart before confirming does not repeat items", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Fake.AddMessage(FakeTelegram.Me, DocumentMessage(b.Fake, "once.txt", RandomBytes(10)));
                    b.Fake.AddText(FakeTelegram.Me, "once");
                    b.Receiver.PollOnce(0);
                    Same(2, b.Fake.WaitingUpdates, "not confirmed yet");
                    b.Restart();
                    b.Receiver.PollOnce(0);
                    Same("", b.Host.Texts, "clipboard after restart");
                    Same("once.txt", string.Join("|", b.Saved()), "saved files");
                    Same("once", b.Texts, "saved texts");
                    b.Receiver.PollOnce(0);
                    Same(0, b.Fake.WaitingUpdates, "confirmed");
                    Same(0, b.Disk.Count, "remembered messages");
                }
            });
            Test("receive: a dropped connection recovers by itself and loses nothing", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Start();
                    WaitFor(delegate { return b.Host.Status == "Connected"; }, "connection");
                    b.Fake.Offline = true;
                    b.Receiver.Kick();
                    WaitFor(delegate { return b.Host.Status.StartsWith("No connection"); }, "lost connection");
                    b.Fake.AddText(FakeTelegram.Me, "sent while offline");
                    b.Fake.Offline = false;
                    WaitFor(delegate { return b.Host.Texts == "sent while offline"; }, "message after reconnecting");
                    b.Fake.DropNext = 1;
                    b.Fake.TruncateNext = 1; // the file download breaks in the middle once
                    byte[] data = RandomBytes(300000);
                    b.Fake.AddMessage(FakeTelegram.Me, DocumentMessage(b.Fake, "big.bin", data));
                    WaitFor(delegate { return b.Host.Texts.EndsWith("|big.bin"); }, "file after a broken download");
                    SameBytes(data, File.ReadAllBytes(Path.Combine(b.Folder, "big.bin")), "file");
                    Same("big.bin", string.Join("|", b.Saved()), "no leftovers");
                }
            });
            Test("receive: waking from sleep reconnects at once", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Start();
                    WaitFor(delegate { return b.Fake.Polls >= 2; }, "long poll");
                    int before = b.Fake.Polls;
                    Stopwatch watch = Stopwatch.StartNew();
                    b.Receiver.Kick();
                    WaitFor(delegate { return b.Fake.Polls > before; }, "new poll");
                    Check(watch.ElapsedMilliseconds < 900, "no waiting time");
                }
            });
            Test("receive: a file over 20 MB is refused on the PC and in the chat", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Fake.AddMessage(FakeTelegram.Me, FakeTelegram.Map("video", FakeTelegram.Map("file_id", "id:x", "file_name", "film.mp4", "file_size", 21L * 1024 * 1024)));
                    b.Fake.AddMessage(FakeTelegram.Me, FakeTelegram.Map("document", FakeTelegram.Map("file_id", b.Fake.AddFile("unknown size", new byte[20 * 1024 * 1024 + 1]), "file_name", "disk.iso")));
                    b.Fake.AddMessage(FakeTelegram.Me, DocumentMessage(b.Fake, "limit.bin", new byte[20 * 1024 * 1024]));
                    b.Receiver.PollOnce(0);
                    Same("Not received|Not received|File from phone", b.Host.Titles, "notifications");
                    Check(b.Host.Reports[0].Text.Contains("film.mp4") && b.Host.Reports[0].Text.Contains("20 MB"), "clear message");
                    Same(2, b.Fake.Calls("sendMessage").Count, "answers in the chat");
                    Same("limit.bin", string.Join("|", b.Saved()), "exactly 20 MB is saved");
                }
            });
            Test("receive: a file Telegram cannot deliver is given up after 3 tries and blocks nothing", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Fake.AddMessage(FakeTelegram.Me, FakeTelegram.Map("document", FakeTelegram.Map("file_id", "id:gone", "file_name", "gone.txt")));
                    b.Fake.AddText(FakeTelegram.Me, "next");
                    Fails(delegate { b.Receiver.PollOnce(0); });
                    Fails(delegate { b.Receiver.PollOnce(0); });
                    b.Receiver.PollOnce(0);
                    Same("next", b.Host.Texts, "clipboard");
                    Same("Not received|Text from phone", b.Host.Titles, "notifications");
                }
            });
            Test("receive: a busy clipboard and a blocked folder are retried without losing the item", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Host.BusyTimes = 1;
                    b.Fake.AddText(FakeTelegram.Me, "patient");
                    b.Start();
                    WaitFor(delegate { return b.Host.Titles == "Cannot receive|Text from phone"; }, "text after a busy clipboard");
                    Same("patient", b.Host.Texts, "clipboard");
                    Same("patient", b.Texts, "saved texts");
                    File.WriteAllText(b.Folder, "in the way"); // a file where the folder should be
                    b.Fake.AddMessage(FakeTelegram.Me, DocumentMessage(b.Fake, "late.txt", RandomBytes(10)));
                    WaitFor(delegate { return b.Host.Titles.EndsWith("|Cannot receive"); }, "problem");
                    File.Delete(b.Folder);
                    WaitFor(delegate { return b.Host.Texts == "patient|late.txt"; }, "file after the folder works again");
                }
            });
            Test("receive: a revoked token stops the receiver and tells the program", delegate
            {
                using (Bench b = new Bench())
                {
                    b.Fake.TokenRevoked = true;
                    b.Start();
                    WaitFor(delegate { return b.Host.Refused; }, "refused token");
                    Check(b.Thread.Join(3000), "receiver ended");
                }
            });
            Test("receive: dangerous and strange file names become safe", delegate
            {
                string[] cases = {
                    "..\\..\\evil.exe", "evil.exe", "../../etc/passwd", "passwd", "C:\\Windows\\x.dll", "x.dll", "a:b?.txt", "a_b_.txt",
                    "CON", "_CON", "nul.txt", "_nul.txt", "com1.tar.gz", "_com1.tar.gz", "COMB.txt", "COMB.txt", "name. . ", "name", "..", "file", "", "file",
                    "photo\u202Egpj.exe", "photogpj.exe", "tab\there", "tab_here", Arabic + ".pdf", Arabic + ".pdf", "folder/", "file" };
                for (int i = 0; i < cases.Length; i += 2) Same(cases[i + 1], FileSaver.SafeName(cases[i]), "safe name of <" + cases[i] + ">");
                Same("file", FileSaver.SafeName(null), "no name");
                string longName = FileSaver.SafeName(new string('n', 400) + ".docx");
                Check(longName.Length == 120 && longName.EndsWith(".docx"), "long name keeps its ending");
            });
            Test("receive: existing files are never replaced", delegate
            {
                string folder = NewFolder();
                Action<Stream> write = delegate(Stream s) { s.WriteByte(1); };
                Directory.CreateDirectory(Path.Combine(folder, "a (2).txt"));
                Same("a.txt", Path.GetFileName(FileSaver.Save(folder, "a.txt", write)), "first");
                Same("a (3).txt", Path.GetFileName(FileSaver.Save(folder, "a.txt", write)), "third");
                Same("README", Path.GetFileName(FileSaver.Save(folder, "README", write)), "no ending");
                Same("README (2)", Path.GetFileName(FileSaver.Save(folder, "README", write)), "no ending again");
                Same(folder, Path.GetDirectoryName(FileSaver.Save(folder, "..\\..\\up.txt", write)), "stays in the folder");
                File.WriteAllText(Path.Combine(folder, "x.phonesend-part"), "");
                FileSaver.DeleteUnfinished(folder);
                Same(0, Directory.GetFiles(folder, "*.phonesend-part").Length, "unfinished files");
            });
            Test("clipboard: text, picture and file survive a round trip", delegate
            {
                Incoming item = new Incoming();
                item.Text = Arabic + "\nsecond line";
                ClipboardAccess.Write(item);
                Same(Arabic + "\r\nsecond line", Clipboard.GetText(), "clipboard text");
                Same(Arabic + "\r\nsecond line", ClipboardAccess.Read().Text, "read text");
                string file = Path.Combine(NewFolder(), Arabic + ".png");
                File.WriteAllBytes(file, Png(33, 22, false));
                item = new Incoming();
                item.PictureFile = file;
                ClipboardAccess.Write(item);
                Same(new Size(33, 22), Clipboard.GetImage().Size, "clipboard picture");
                using (Image image = Image.FromStream(new MemoryStream(ClipboardAccess.Read().Picture))) Same(new Size(33, 22), image.Size, "read picture");
                item = new Incoming();
                item.File = file;
                ClipboardAccess.Write(item);
                Same(file, Clipboard.GetFileDropList()[0], "clipboard file");
                Same(file, ClipboardAccess.Read().Files[0], "read file");
                File.WriteAllText(file, "not a picture");
                item = new Incoming();
                item.PictureFile = file;
                ClipboardAccess.Write(item);
                Same(file, Clipboard.GetFileDropList()[0], "an unreadable picture is offered as a file");
                Clipboard.Clear();
                Check(ClipboardAccess.Read() == null, "empty clipboard");
            });
        }

        // ------------------------------------------------ Settings and pairing

        private sealed class FakeView : IPairingView
        {
            public volatile string Code, Bot, Error, Status;
            public volatile bool TooMany;
            public long Owner;
            public IList<long> Handled;
            public void ShowCode(string botName, string botUser, string code) { Bot = botName + "/" + botUser; Code = code; }
            public void ShowStatus(string text) { Status = text; }
            public void TooManyWrongCodes() { TooMany = true; }
            public void Failed(string message) { Error = message; }
            public void Paired(long owner, IList<long> handled) { Handled = handled; Interlocked.Exchange(ref Owner, owner); }
        }

        private static void WithPairing(string code, Action<FakeTelegram, FakeView, Thread, Pairing> body)
        {
            using (FakeTelegram fake = new FakeTelegram())
            {
                fake.AddText(FakeTelegram.Stranger, code); // an old message must not count
                FakeView view = new FakeView();
                Pairing pairing = new Pairing(new TelegramClient(fake.Address, FakeTelegram.Token), view, code);
                Thread thread = new Thread(pairing.Run);
                thread.IsBackground = true;
                thread.Start();
                WaitFor(delegate { return view.Code != null; }, "code");
                body(fake, view, thread, pairing);
                pairing.Cancel();
                Check(thread.Join(5000), "pairing ends when cancelled");
            }
        }

        internal static AppEnvironment TestEnvironment(FakeTelegram fake)
        {
            string folder = NewFolder();
            AppEnvironment environment = new AppEnvironment();
            environment.Server = fake.Address;
            environment.ExeFile = Path.Combine(folder, "start here", "PhoneSend.exe");
            environment.SettingsFolder = Path.Combine(folder, "Local " + Arabic, "PhoneSend");
            environment.SendToFolder = Path.Combine(folder, "SendTo");
            environment.DownloadsFolder = Path.Combine(folder, "Downloads");
            environment.RunKey = "Software\\PhoneSendTests\\" + Path.GetFileName(folder);
            environment.InstanceName = "PhoneSendTests-" + Path.GetFileName(folder);
            Directory.CreateDirectory(environment.SendToFolder);
            Directory.CreateDirectory(Path.GetDirectoryName(environment.ExeFile));
            File.Copy(typeof(SetupForm).Assembly.Location, environment.ExeFile);
            return environment;
        }

        private static void SetupTests()
        {
            Test("settings: saved encrypted, loaded again, damaged files mean setup", delegate
            {
                string file = Path.Combine(NewFolder(), "new folder", "settings.dat");
                Check(Settings.Load(file) == null, "no settings at first");
                Settings settings = new Settings(file, FakeTelegram.Token, FakeTelegram.Me);
                settings.Add(5000000000);
                settings.Add(6);
                settings.Save();
                settings.Save();
                string raw = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(file));
                Check(raw.IndexOf("TEST_token") < 0 && raw.IndexOf("123456789") < 0, "the token is not readable in the file");
                Settings loaded = Settings.Load(file);
                Same(FakeTelegram.Token, loaded.Token, "token");
                Same(FakeTelegram.Me, loaded.Owner, "owner");
                Check(loaded.Contains(5000000000) && loaded.Contains(6) && !loaded.Contains(7), "handled messages");
                loaded.Clear();
                loaded.Save();
                Check(!Settings.Load(file).Contains(6), "cleared");
                Same(1, Directory.GetFiles(Path.GetDirectoryName(file)).Length, "no leftovers");
                loaded.Close();
                loaded.Add(8);
                loaded.Save();
                Check(!Settings.Load(file).Contains(8), "nothing is written after the end");
                byte[] bytes = File.ReadAllBytes(file);
                bytes[bytes.Length / 2] ^= 255;
                File.WriteAllBytes(file, bytes);
                Check(Settings.Load(file) == null, "damaged settings");
                File.WriteAllText(file, "");
                Check(Settings.Load(file) == null, "empty settings");
            });
            Test("history: encrypted, keeps the newest 1000, survives damage, can be deleted", delegate
            {
                string folder = Path.Combine(NewFolder(), "new folder"), file = Path.Combine(folder, "history.dat"), none = Path.Combine(folder, "none.txt");
                TextHistory history = new TextHistory(file);
                int changes = 0;
                history.Changed += delegate { changes++; };
                Same(null, history.Load(none), "nothing at first");
                history.Add(1700000000, "my secret " + Arabic);
                Same(1, changes, "changes");
                byte[] raw = File.ReadAllBytes(file);
                foreach (Encoding encoding in new Encoding[] { Encoding.UTF8, Encoding.Unicode })
                {
                    Check(encoding.GetString(raw).IndexOf("secret") < 0 && encoding.GetString(raw).IndexOf(Arabic) < 0, "the text is not readable in the file");
                    Check(encoding.GetString(raw).IndexOf("date") < 0, "nothing is readable in the file");
                }
                bool refused = false;
                try { System.Security.Cryptography.ProtectedData.Unprotect(raw, new byte[] { 1 }, System.Security.Cryptography.DataProtectionScope.CurrentUser); }
                catch (System.Security.Cryptography.CryptographicException) { refused = true; }
                Check(refused, "Windows checks the key");

                List<string> many = new List<string>();
                for (int i = 0; i < 1005; i++) history.Add(1700000000 + i, "t" + i);
                TextHistory again = new TextHistory(file);
                Same(null, again.Load(none), "loaded");
                Same(TextHistory.MostTexts, again.All().Length, "most texts");
                Same("t1004", again.All()[0].Text, "newest");
                Same("t5", again.All()[999].Text, "oldest");
                again.Close();
                again.Add(1, "too late");
                Same("t1004", new Func<string>(delegate { TextHistory h = new TextHistory(file); h.Load(none); return h.All()[0].Text; })(), "nothing is saved after the end");

                raw = File.ReadAllBytes(file);
                raw[raw.Length / 2] ^= 255;
                File.WriteAllBytes(file, raw);
                TextHistory damaged = new TextHistory(file);
                Check(damaged.Load(none).Contains("could not decrypt"), "says so");
                Same(0, damaged.All().Length, "new list");
                Check(File.Exists(file + ".unreadable"), "the damaged file is kept");
                damaged.Add(5, "after");
                damaged.Clear();
                Same(0, damaged.All().Length, "cleared");
                Same(0, Directory.GetFiles(folder).Length, "nothing is left on the disk");
            });
            Test("history: a locked file is never overwritten", delegate
            {
                string file = Path.Combine(NewFolder(), "history.dat");
                TextHistory history = new TextHistory(file);
                history.Add(10, "keep me");
                TextHistory locked = new TextHistory(file);
                using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Check(locked.Load("none").Contains("cannot be read at the moment"), "says so");
                bool told = false;
                try { locked.Add(11, "new"); }
                catch (LocalFileException) { told = true; }
                Check(told, "the new text is reported as not saved");
                TextHistory again = new TextHistory(file);
                again.Load("none");
                Same("keep me", again.All()[0].Text, "the old texts are still there");
            });
            Test("history: the plain file of version 1.1 is taken over once and removed; other files are left alone", delegate
            {
                string folder = NewFolder(), plain = Path.Combine(folder, "Texts from phone.txt"), file = Path.Combine(folder, "s", "history.dat");
                string content = "----- 2026-12-23 21:41 -----\r\nnewer " + Arabic + "\r\nline 2\r\n\r\n----- 2026-12-23 21:40 -----\r\nolder\r\n\r\n";
                File.WriteAllText(plain, content, new UTF8Encoding(true));
                using (new FileStream(plain, FileMode.Open, FileAccess.Read, FileShare.Read)) // can be read, but not deleted
                {
                    TextHistory first = new TextHistory(file);
                    Check(first.Load(plain).Contains("not encrypted"), "says that the plain file is still there");
                    first.Add(SavedText.ToDate(DateTime.Now), "arrived later"); // still works
                }
                TextHistory history = new TextHistory(file);
                Same(null, history.Load(plain), "loaded");
                Same("arrived later|newer " + Arabic + "\nline 2|older", string.Join("|", Array.ConvertAll<SavedText, string>(history.All(), delegate(SavedText t) { return t.Text; })), "texts, each once");
                Same(new DateTime(2026, 12, 23, 21, 41, 0), history.All()[1].Time, "time");
                Check(!File.Exists(plain), "the readable file is gone");

                File.WriteAllText(plain, "a file of the user\r\n" + content);
                Same(null, history.Load(plain), "loaded");
                Check(File.Exists(plain), "a different file with this name stays");
            });
            Test("window: shows, searches and copies the texts, and says when there are none", delegate
            {
                TextHistory history = new TextHistory(Path.Combine(NewFolder(), "history.dat"));
                FakeWindowHost host = new FakeWindowHost();
                using (MainWindow window = new MainWindow(history, host, "Connecting..."))
                {
                    window.OpenFrom(Rectangle.Empty);
                    Settle(window);
                    Check(Screen.PrimaryScreen.WorkingArea.Contains(window.Bounds), "inside the screen: " + window.Bounds);
                    TextList list = Find<TextList>(window, null);
                    Button clear = Find<Button>(window, "Clear all");
                    Same(0, list.Count, "empty");
                    Check(!clear.Enabled, "nothing to clear");
                    string longText = string.Join("\n", new string[] { "Long", "text", "with", "many", "lines", "END" });
                    history.Add(1700000000, longText);
                    history.Add(1700000100, "Second " + Arabic);
                    window.ShowTexts();
                    Same(2, list.Count, "texts");
                    Check(list.Describe(0).EndsWith("Second " + Arabic), "newest first, got " + list.Describe(0));

                    history.Add(1700000200, "Third");
                    window.ShowTexts();
                    using (Bitmap picture = new Bitmap(list.Width, list.Height))
                    {
                        list.DrawToBitmap(picture, new Rectangle(Point.Empty, list.Size));
                        for (int i = 0; i < 3; i++)
                        {
                            Rectangle row = list.BoundsOf(i);
                            int left = 0; // points of the text, below the date and the buttons
                            for (int y = row.Top + row.Height / 2; y < Math.Min(row.Bottom - 3, picture.Height); y++)
                                for (int x = 12; x < row.Right - 12; x++)
                                    if (Math.Abs(picture.GetPixel(x, y).GetBrightness() - Look.Card.GetBrightness()) > 0.4) left++;
                            Check(left > 20, "text " + i + " is drawn in its place, points: " + left);
                        }
                    }
                    history.Clear();
                    history.Add(1700000000, longText);
                    history.Add(1700000100, "Second " + Arabic);
                    window.ShowTexts();

                    Clipboard.Clear();
                    Click(list, Center(list.BoundsOf(1)));
                    Same(longText.Replace("\n", "\r\n"), Clipboard.GetText(), "a click takes the whole text");

                    Clipboard.Clear();
                    Click(list, Center(list.ShowAllBounds(1)));
                    HintBox reader = FindBox(window, "Text from");
                    Check(reader.Visible, "Show all opens the whole text");
                    Same(longText.Replace("\n", "\r\n"), reader.Text, "Show all shows the whole text");
                    Check(!Clipboard.ContainsText(), "Show all copies nothing by itself");
                    Find<Button>(window, "Copy").PerformClick();
                    Same(longText.Replace("\n", "\r\n"), Clipboard.GetText(), "Copy there");
                    Check(!reader.Visible, "and back to the list");
                    Click(list, Center(list.ShowAllBounds(1)));
                    PressKey(window, Keys.Escape);
                    Check(!reader.Visible && window.IsOpen, "Esc goes back first");
                    list.Select(0);
                    PressKey(list, Keys.Down);
                    Same(1, list.SelectedIndex, "keyboard");
                    PressKey(list, Keys.Up);
                    PressKey(list, Keys.Space);
                    Same("Second " + Arabic, Clipboard.GetText(), "Space copies");
                    AccessibleObject read = list.AccessibilityObject;
                    Same(2, read.GetChildCount(), "a screen reader finds the texts");
                    Same(list.Describe(0), read.GetChild(0).Name, "and reads them");

                    HintBox search = FindBox(window, "Search");
                    search.Text = "SECOND";
                    Same(1, list.Count, "found, also with other letter size");
                    search.Text = "nowhere";
                    Same(0, list.Count, "not found");
                    search.Text = "";
                    Same(2, list.Count, "all again");

                    clear.PerformClick();
                    Same(2, history.All().Length, "the first click only asks");
                    Check(clear.Text.Contains("again"), "what it says: " + clear.Text);
                    clear.PerformClick();
                    Check(history.All().Length == 0 && list.Count == 0, "cleared");
                    Same("Clear all", clear.Text, "asks again the next time");
                }
            });
            Test("window: sends a text, keeps it when that fails, and passes the other buttons on", delegate
            {
                FakeWindowHost host = new FakeWindowHost();
                using (MainWindow window = new MainWindow(new TextHistory(Path.Combine(NewFolder(), "history.dat")), host, "Connected"))
                {
                    window.OpenFrom(Rectangle.Empty);
                    Settle(window);
                    Check(AllText(window).Contains("Connected"), "connection");
                    window.ShowConnection("No connection. Trying again...");
                    Check(AllText(window).Contains("No connection"), "lost connection");
                    HintBox box = FindBox(window, "Type");
                    Button send = Find<Button>(window, "Send");
                    send.PerformClick();
                    Check(host.Sent == null && AllText(window).Contains("Type a text first"), "nothing to send");
                    box.Text = "to the phone";
                    send.PerformClick();
                    Same("to the phone", host.Sent, "text");
                    Check(!send.Enabled && box.ReadOnly, "cannot be sent twice");
                    host.Done(new Report("Not sent", "No internet.", true));
                    Check(send.Enabled && box.Text == "to the phone" && AllText(window).Contains("Not sent. No internet."), "kept after a problem");
                    send.PerformClick();
                    host.Done(new Report("Sent to phone", "Text", false));
                    Check(box.Text == "" && AllText(window).Contains("Sent to phone"), "empty after sending");
                    Find<Button>(window, "Send clipboard").PerformClick();
                    Find<Button>(window, "Send files").PerformClick();
                    Find<Button>(window, "Open files").PerformClick();
                    Same("clipboard|files|folder", string.Join("|", host.Calls), "other buttons");
                }
            });
            Test("window: opens above the pill, closes softly, keeps what was typed, and stays open when pinned", delegate
            {
                FakeWindowHost host = new FakeWindowHost();
                using (MainWindow window = new MainWindow(new TextHistory(Path.Combine(NewFolder(), "history.dat")), host, "Connected"))
                {
                    Rectangle area = Screen.PrimaryScreen.WorkingArea;
                    Rectangle pill = new Rectangle(area.Left + area.Width / 2, area.Bottom - 40, 120, 40);
                    window.OpenFrom(pill);
                    Settle(window);
                    Check(window.Bottom <= pill.Top && Math.Abs((window.Left + window.Right) / 2 - (pill.Left + pill.Right) / 2) <= 1, "above the pill, in its middle: " + window.Bounds);
                    FindBox(window, "Type").Text = "not finished";
                    window.Close(); // Alt+F4
                    WaitWhile(delegate { return window.Visible; }, "closing");
                    Check(!window.IsDisposed && !window.IsOpen, "only hidden");
                    window.OpenFrom(new Rectangle(area.Right - 60, area.Bottom - 40, 60, 40));
                    Settle(window);
                    Check(area.Contains(window.Bounds), "inside the screen at its edge: " + window.Bounds);
                    Same("not finished", FindBox(window, "Type").Text, "what was typed");
                    window.OpenFrom(new Rectangle(area.Left + 300, area.Top, 60, 30));
                    Settle(window);
                    Check(area.Contains(window.Bounds) && window.Top >= area.Top + 30, "below a bar at the top: " + window.Bounds);
                    Find<Button>(window, "Keep open").PerformClick();
                    Check(host.IsPinned, "pinned");
                    PressKey(window, Keys.Escape);
                    WaitWhile(delegate { return window.Visible; }, "Esc closes it all the same");
                }
            });
            Test("window: texts that arrived while it was closed are there when it opens", delegate
            {
                TextHistory history = new TextHistory(Path.Combine(NewFolder(), "history.dat"));
                history.Add(1700000000, "first");
                using (MainWindow window = new MainWindow(history, new FakeWindowHost(), "Connected"))
                {
                    history.Add(1700000100, "second");
                    window.ShowTexts();
                    window.OpenFrom(Rectangle.Empty);
                    Settle(window);
                    TextList list = Find<TextList>(window, null);
                    Same(2, list.Count, "texts");
                    Check(list.Describe(0).EndsWith("second"), "newest first");
                }
            });
            Test("window: nothing moves any more after it was thrown away while open", delegate
            {
                int steps = 0;
                Motion motion = new Motion(delegate { steps++; return true; });
                motion.Dispose();
                motion.Start(); // closing a window tells it that it is no longer in front, and that starts the fading
                DateTime end = DateTime.UtcNow.AddMilliseconds(200);
                while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(5); }
                Same(0, steps, "steps");
                for (int i = 0; i < 3; i++)
                {
                    MainWindow window = new MainWindow(new TextHistory(Path.Combine(NewFolder(), "history.dat")), new FakeWindowHost(), "Connected");
                    window.OpenFrom(Rectangle.Empty);
                    Application.DoEvents();
                    window.Dispose();
                    end = DateTime.UtcNow.AddMilliseconds(100);
                    while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(5); }
                }
            });
            Test("window: 500 long texts scroll without a wait", delegate
            {
                TextHistory history = new TextHistory(Path.Combine(NewFolder(), "history.dat"));
                for (int i = 0; i < 500; i++) history.Add(1700000000 + i * 60, "Text " + i + " " + string.Join(" ", new string[60]).Replace(" ", Arabic + " word "));
                using (MainWindow window = new MainWindow(history, new FakeWindowHost(), "Connected"))
                {
                    window.OpenFrom(Rectangle.Empty);
                    Settle(window);
                    TextList list = Find<TextList>(window, null);
                    int count = list.Count;
                    Check(count > 100, "texts: " + count);
                    Stopwatch clock = Stopwatch.StartNew();
                    using (Bitmap picture = new Bitmap(list.Width, list.Height))
                        for (int i = 0; i < 50; i++)
                        {
                            list.Select(i * count / 50);
                            list.DrawToBitmap(picture, new Rectangle(Point.Empty, list.Size));
                        }
                    log.WriteLine("      one picture of the list: " + clock.ElapsedMilliseconds / 50.0 + " ms");
                    Check(clock.ElapsedMilliseconds / 50.0 < 33, "drawn in time: " + clock.ElapsedMilliseconds / 50.0 + " ms");
                    clock.Restart();
                    history.Add(1800000000, "one more");
                    window.ShowTexts();
                    Check(clock.ElapsedMilliseconds < 250, "a new text shows at once: " + clock.ElapsedMilliseconds + " ms");
                }
            });
            Test("window: dates are easy to read, Arabic starts from the right", delegate
            {
                DateTime now = new DateTime(2026, 1, 1, 9, 0, 0);
                Same("Today 08:05", TextList.DateLabel(new DateTime(2026, 1, 1, 8, 5, 0), now), "today");
                Same("Yesterday 23:59", TextList.DateLabel(new DateTime(2025, 12, 31, 23, 59, 0), now), "yesterday");
                Same("30 Dec 2025, 07:00", TextList.DateLabel(new DateTime(2025, 12, 30, 7, 0, 0), now), "older");
                Check(Look.IsRightToLeft("12 " + Arabic) && !Look.IsRightToLeft("abc " + Arabic) && !Look.IsRightToLeft("123"), "direction");
            });
            Test("pairing: codes are 4 digits and vary", delegate
            {
                Dictionary<string, bool> seen = new Dictionary<string, bool>();
                for (int i = 0; i < 300; i++)
                {
                    string code = Pairing.NewCode();
                    Check(Regex.IsMatch(code, "^[0-9]{4}$"), "4 digits, got " + code);
                    seen[code] = true;
                }
                Check(seen.Count > 250, "many different codes");
            });
            Test("pairing: the token is found in whatever was pasted", delegate
            {
                Same(FakeTelegram.Token, Pairing.FindToken("  " + FakeTelegram.Token + "\r\n"), "token with spaces");
                Same(FakeTelegram.Token, Pairing.FindToken("Use this token to access the HTTP API:\n" + FakeTelegram.Token + "\nKeep your token secure"), "whole message");
                Check(Pairing.FindToken("hello") == null && Pairing.FindToken("") == null && Pairing.FindToken("123:abc") == null, "not a token");
            });
            Test("pairing: the right code connects its sender, also in Arabic digits", delegate
            {
                foreach (string typed in new string[] { "0472", " 04 72 ", "\u0660\u0664\u0667\u0662", "\u06F0\u06F4\u06F7\u06F2" })
                    WithPairing("0472", delegate(FakeTelegram fake, FakeView view, Thread thread, Pairing pairing)
                    {
                        Same("Work PC/work_pc_bot", view.Bot, "bot");
                        Same(0L, view.Owner, "old messages do not count");
                        fake.AddText(FakeTelegram.Me, "/start");
                        fake.AddMessage(FakeTelegram.Stranger, -5, "group", FakeTelegram.Map("text", "0472"));
                        long id = fake.AddText(FakeTelegram.Me, typed);
                        WaitFor(delegate { return Interlocked.Read(ref view.Owner) != 0; }, "pairing with " + typed);
                        Same(FakeTelegram.Me, view.Owner, "owner");
                        Check(view.Handled.Contains(id), "the code is not received as a text later");
                        Check(fake.Calls("sendMessage")[0].Text.StartsWith("Connected to "), "answer in the chat");
                    });
            });
            Test("pairing: 5 wrong codes cancel the code", delegate
            {
                WithPairing("1234", delegate(FakeTelegram fake, FakeView view, Thread thread, Pairing pairing)
                {
                    for (int i = 0; i < 5; i++) fake.AddText(FakeTelegram.Stranger + i, "000" + i);
                    fake.AddText(FakeTelegram.Stranger, "1234");
                    WaitFor(delegate { return view.TooMany; }, "cancelled code");
                    Check(thread.Join(3000), "pairing ended");
                    Same(0L, view.Owner, "owner");
                });
            });
            Test("pairing: survives a dropped connection; explains a used or wrong bot", delegate
            {
                WithPairing("1234", delegate(FakeTelegram fake, FakeView view, Thread thread, Pairing pairing)
                {
                    WaitFor(delegate { return fake.Polls >= 3; }, "long poll");
                    fake.DropNext = 1;
                    fake.AddText(FakeTelegram.Stranger, "9999");
                    WaitFor(delegate { return fake.DropNext == 0; }, "drop");
                    fake.AddText(FakeTelegram.Me, "1234");
                    WaitFor(delegate { return Interlocked.Read(ref view.Owner) == FakeTelegram.Me; }, "pairing");
                });
                using (FakeTelegram fake = new FakeTelegram())
                {
                    FakeView view = new FakeView();
                    fake.WebhookActive = true;
                    new Pairing(new TelegramClient(fake.Address, FakeTelegram.Token), view, "1").Run();
                    Check(view.Error.Contains("already used"), "used bot");
                    fake.TokenRevoked = true;
                    new Pairing(new TelegramClient(fake.Address, FakeTelegram.Token), view, "1").Run();
                    Check(view.Error.Contains("does not accept"), "wrong token");
                }
            });
            Test("setup window: paste token, send code, done", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                using (SetupForm form = new SetupForm(TestEnvironment(fake), null))
                {
                    TextBox box = Find<TextBox>(form, null);
                    Button next = Find<Button>(form, "Continue");
                    Exception problem = null;
                    Thread user = new Thread(delegate()
                    {
                        try
                        {
                            WaitFor(delegate { return form.IsHandleCreated && form.Visible; }, "window");
                            form.Invoke((MethodInvoker)delegate { box.Text = "wrong"; next.PerformClick(); });
                            Check(AllText(form).Contains("This is not a token"), "message about the token");
                            fake.TokenRevoked = true;
                            form.Invoke((MethodInvoker)delegate { box.Text = FakeTelegram.Token; next.PerformClick(); });
                            WaitFor(delegate { return AllText(form).Contains("does not accept"); }, "refused token");
                            fake.TokenRevoked = false;
                            form.Invoke((MethodInvoker)delegate { next.PerformClick(); });
                            WaitFor(delegate { return Code(form) != ""; }, "code");
                            for (int i = 0; i < 5; i++) fake.AddText(FakeTelegram.Stranger, "x");
                            WaitFor(delegate { return AllText(form).Contains("Too many wrong codes"); }, "cancelled code");
                            form.Invoke((MethodInvoker)delegate { Find<Button>(form, "New code").PerformClick(); });
                            WaitFor(delegate { return AllText(form).Contains("Waiting for the code"); }, "new code");
                            Check(!Find<Button>(form, "New code").Visible, "the button is gone while a code is valid");
                            fake.AddText(FakeTelegram.Me, Code(form));
                        }
                        catch (Exception e)
                        {
                            problem = e;
                            form.BeginInvoke((MethodInvoker)form.Close);
                        }
                    });
                    user.IsBackground = true;
                    user.Start();
                    Application.Run(form); // the program shows the window in the same way
                    user.Join();
                    if (problem != null) throw problem;
                    Check(form.Result != null, "a result");
                    Same(FakeTelegram.Me, form.Result.Owner, "owner");
                    Same(FakeTelegram.Token, form.Result.Token, "token");
                    Check(form.StartWithWindows, "starts with Windows by default");
                }
            });
        }

        private static T Find<T>(Control parent, string text) where T : Control
        {
            foreach (Control child in parent.Controls)
            {
                if (child is T && (text == null || child.Text == text)) return (T)child;
                T found = Find<T>(child, text);
                if (found != null) return found;
            }
            return null;
        }

        private static string AllText(Control control)
        {
            return (string)control.Invoke((Func<string>)delegate { return VisibleText(control); });
        }

        private static string VisibleText(Control control)
        {
            StringBuilder text = new StringBuilder();
            foreach (Control child in control.Controls)
                if (child.Visible) text.Append(child is TextBox ? "" : child.Text).Append('\n').Append(VisibleText(child));
            return text.ToString();
        }

        private static string Code(Control form)
        {
            return Regex.Match(AllText(form), "^[0-9]{4}$", RegexOptions.Multiline).Value;
        }

        private sealed class FakeWindowHost : IWindowHost
        {
            public string Sent;
            public Action<Report> Done;
            public readonly List<string> Calls = new List<string>();
            public void SendText(string text, Action<Report> done) { Sent = text; Done = done; }
            public void SendClipboard() { Calls.Add("clipboard"); }
            public void ChooseFiles() { Calls.Add("files"); }
            public void OpenFolder() { Calls.Add("folder"); }
            public bool IsPinned { get; set; }
            public bool HasShortcut { get { return true; } }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr a, IntPtr b);

        private static Point Center(Rectangle box) { return new Point(box.Left + box.Width / 2, box.Top + box.Height / 2); }

        private static void Click(Control control, Point at)
        {
            IntPtr place = (IntPtr)(at.Y << 16 | at.X);
            SendMessage(control.Handle, 0x0201, (IntPtr)1, place);
            SendMessage(control.Handle, 0x0202, IntPtr.Zero, place);
        }

        private static void PressKey(Control control, Keys key)
        {
            typeof(Control).GetMethod("OnKeyDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(control, new object[] { new KeyEventArgs(key) });
        }

        // Lets this thread work until the condition is no longer true.
        private static void WaitWhile(Func<bool> condition, string what)
        {
            WaitFor(delegate { Application.DoEvents(); return !condition(); }, what);
        }

        // Waits until the window has faded in.
        private static void Settle(MainWindow window)
        {
            Point last = new Point(-1, -1);
            WaitWhile(delegate
            {
                bool moved = window.Location != last;
                last = window.Location;
                Thread.Sleep(40);
                return moved;
            }, "the window to open");
        }

        // Draws every state of the setup window and the PhoneSend window into picture files, to look at the layout.
        private static void RenderSetup(string folder)
        {
            foreach (bool dark in new bool[] { true, false }) RenderAll(Directory.CreateDirectory(Path.Combine(folder, dark ? "dark" : "light")).FullName, dark);
        }

        private static void RenderAll(string folder, bool dark)
        {
            Look.Use(dark);
            RenderPill(folder);
            using (FakeTelegram fake = new FakeTelegram())
            {
                AppEnvironment environment = TestEnvironment(fake);
                Action<string, string, Action<SetupForm>> draw = delegate(string name, string notice, Action<SetupForm> prepare)
                {
                    using (SetupForm form = new SetupForm(environment, notice))
                    {
                        form.Show();
                        prepare(form);
                        Application.DoEvents();
                        using (Bitmap picture = new Bitmap(form.Width, form.Height))
                        {
                            form.DrawToBitmap(picture, new Rectangle(Point.Empty, form.Size));
                            picture.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
                        }
                    }
                };
                draw("1-start", null, delegate(SetupForm f) { Find<TextBox>(f, null).Text = FakeTelegram.Token; });
                draw("2-problem", "Telegram no longer accepts the old token. Create a new one with @BotFather and paste it here.", delegate { });
                draw("3-code", null, delegate(SetupForm f) { f.ShowCode("Work PC", "work_pc_bot", "0472"); });
                TextHistory history = new TextHistory(Path.Combine(NewFolder(), "history.dat"));
                using (MainWindow window = new MainWindow(history, new FakeWindowHost(), "Connected")) DrawWindow(window, folder, "window-1-empty");
                long day = SavedText.ToDate(DateTime.Now);
                history.Add(day - 400000, "The oldest one");
                history.Add(day - 90000, "Shopping: milk, bread, eggs, coffee, apples, rice, tomatoes, cheese, olive oil, soap, batteries, light bulbs, paper, and something nice for the evening because it is the weekend");
                history.Add(day - 3600, Arabic + " \u0623\u0631\u0633\u0644 \u0644\u064A \u0627\u0644\u0645\u0644\u0641 \u0645\u0646 \u0641\u0636\u0644\u0643 \u0642\u0628\u0644 \u0627\u0644\u0633\u0627\u0639\u0629 \u0627\u0644\u062E\u0627\u0645\u0633\u0629");
                history.Add(day - 60, "https://example.com/a/very/long/address/that/does/not/fit?in=one&line=of&the=window&because=it&just=goes&on=and&on=until&it=is&really=far&too=long&for=three&lines=of&text=in&this=list&so=it&is=cut");
                history.Add(day, "Meeting is at 5");
                using (MainWindow window = new MainWindow(history, new FakeWindowHost(), "Connected")) DrawWindow(window, folder, "window-2-texts");
                using (MainWindow window = new MainWindow(history, new FakeWindowHost(), "No connection. Trying again..."))
                {
                    FindBox(window, "Type").Text = "Hello phone";
                    FindBox(window, "Search").Text = "nothing like this";
                    DrawWindow(window, folder, "window-3-search");
                }
                using (MainWindow window = new MainWindow(history, new FakeWindowHost(), "Connected"))
                {
                    window.ShowReport(new Report("Not sent", "No internet connection. Check it and try again.", true));
                    TextList list = Find<TextList>(window, null);
                    window.OpenFrom(Rectangle.Empty);
                    Click(list, Center(list.ShowAllBounds(1)));
                    DrawWindow(window, folder, "window-4-reader");
                    PressKey(window, Keys.Escape);
                    Find<Button>(window, "Clear all").PerformClick();
                    list.ShowCopied(history.All()[0]);
                    DrawWindow(window, folder, "window-5-problem");
                }
                draw("4-too-many", null, delegate(SetupForm f) { f.ShowCode("My very long and descriptive bot name for the PC in the office upstairs", "my_very_long_bot_name_for_the_office_bot", "0472"); f.TooManyWrongCodes(); });
            }
        }

        // Every state of the pill in one picture: on the taskbar and on the Rusty bar, at 100, 125 and 200%.
        private static void RenderPill(string folder)
        {
            object[][] states =
            {
                new object[] { PillMood.Connecting, "Phone", "Wait..." }, new object[] { PillMood.Ready, "Phone", "Ready" },
                new object[] { PillMood.Offline, "Phone", "Offline" }, new object[] { PillMood.Sending, "Phone", "42%" }, new object[] { PillMood.Sending, "Phone", "Sending" },
                new object[] { PillMood.Sent, "Phone", "Sent" }, new object[] { PillMood.NotSent, "Phone", "Failed" },
                new object[] { PillMood.News, "Photo", "Ctrl+V" }, new object[] { PillMood.News, "Phone", "12 new" }, new object[] { PillMood.Drop, "Drop", "to send" }, new object[] { PillMood.Ready, "Phone", "Ready" }
            };
            using (Bitmap sheet = new Bitmap(1900, 560))
            using (Graphics graphics = Graphics.FromImage(sheet))
            {
                graphics.Clear(Look.IsDark ? Color.FromArgb(32, 32, 34) : Color.FromArgb(228, 230, 235));
                int y = 10;
                foreach (bool island in new bool[] { false, true })
                    foreach (float scale in new float[] { 1, 1.25f, 2 })
                    {
                        int height = (int)(scale * (island ? 43.2f : 36)), x = 10;
                        for (int i = 0; i < states.Length; i++)
                            using (PillPainter painter = new PillPainter(scale, height, false, island))
                            using (LayeredSurface surface = new LayeredSurface(painter.Width, height))
                            {
                                PillPainter.Frame frame = new PillPainter.Frame();
                                frame.Mood = frame.OldMood = (PillMood)states[i][0];
                                frame.First = frame.OldFirst = (string)states[i][1];
                                frame.Second = frame.OldSecond = (string)states[i][2];
                                frame.Change = 1;
                                frame.Progress = 0.42f;
                                frame.Over = i == 1 ? 1 : 0;
                                frame.HasNews = i == states.Length - 1;
                                frame.Back = Look.IsDark ? Color.FromArgb(72, 7, 7, 9) : Color.FromArgb(255, 245, 245, 247);
                                frame.Ink = Look.IsDark ? Color.FromArgb(240, 240, 243) : Color.FromArgb(17, 18, 22);
                                painter.Draw(surface.Graphics, frame);
                                surface.Graphics.Flush();
                                graphics.DrawImage(surface.Bitmap, x, y);
                                x += painter.Width + 8;
                            }
                        y += height + 14;
                    }
                sheet.Save(Path.Combine(folder, "pill.png"), ImageFormat.Png);
            }
        }

        private sealed class DemoHost : IPillHost
        {
            public MainWindow Window;
            public Pill Pill;
            public readonly List<string> Calls = new List<string>();
            public void PillClicked(Rectangle from) { Calls.Add("click"); Window.BeginInvoke((MethodInvoker)delegate { if (Window.IsOpen) Window.Dismiss(); else Window.OpenFrom(Pill.Bounds); }); }
            public void PillMenu(Rectangle from) { Calls.Add("menu"); }
            public void PillDropped(Outgoing item) { Calls.Add("drop"); }
            public void PillShows(bool shown) { }
            public void PillMoved(BarPlace spot) { Calls.Add("moved"); }
        }

        // Shows the pill on the real bar for a few seconds with made-up news, and takes pictures of the lower right part of the screen.
        // Uses no account, no settings, no clipboard and no shortcut.
        private static void Demo(string folder, bool withWindow)
        {
            ErrorLog.Use(Path.Combine(folder, "errors.log"));
            TextHistory history = new TextHistory(Path.Combine(NewFolder(), "history.dat"));
            long day = SavedText.ToDate(DateTime.Now);
            history.Add(day - 90000, "Shopping: milk, bread, eggs, coffee, apples, rice, tomatoes, cheese, olive oil, soap, batteries, light bulbs, paper, and something nice for the evening because it is the weekend");
            history.Add(day - 3600, Arabic + " \u0623\u0631\u0633\u0644 \u0644\u064A \u0627\u0644\u0645\u0644\u0641");
            history.Add(day, "Meeting is at 5");
            DemoHost host = new DemoHost();
            using (host.Window = new MainWindow(history, new FakeWindowHost(), "Connected"))
            using (host.Pill = new Pill(host, new BarPlace()))
            {
                Check(host.Window.Handle != IntPtr.Zero, "window");
                Process self = Process.GetCurrentProcess();
                Action<string, int> shoot = delegate(string name, int wait)
                {
                    DateTime end = DateTime.UtcNow.AddMilliseconds(wait);
                    while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(5); }
                    Rectangle screen = Screen.PrimaryScreen.Bounds;
                    int height = withWindow ? 860 : 120, width = Math.Min(1300, screen.Width);
                    using (Bitmap picture = new Bitmap(width, height))
                    {
                        using (Graphics graphics = Graphics.FromImage(picture)) graphics.CopyFromScreen(screen.Right - width, screen.Bottom - height, 0, 0, picture.Size);
                        picture.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
                    }
                    Console.WriteLine(name + ": " + host.Pill.Bounds);
                };
                host.Pill.Start();
                shoot("demo-1-connecting", 700);
                host.Pill.ShowConnection("Connected");
                shoot("demo-2-ready", 900);
                host.Pill.ShowSending(0.6);
                shoot("demo-3-sending", 900);
                host.Pill.ShowSent(true);
                shoot("demo-4-sent", 700);
                host.Pill.ShowNews("Photo");
                shoot("demo-5-news", 700);
                const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                Control post = (Control)typeof(Pill).GetField("post", Hidden).GetValue(host.Pill);
                post.Invoke((MethodInvoker)delegate
                {
                    typeof(Pill).GetField("isOver", Hidden).SetValue(host.Pill, true); // as if the pointer rested on it
                    typeof(Pill).GetMethod("ShowTip", Hidden).Invoke(host.Pill, null);
                });
                shoot("demo-5-tip", 300);
                post.Invoke((MethodInvoker)delegate
                {
                    typeof(Pill).GetField("isOver", Hidden).SetValue(host.Pill, false);
                    typeof(Pill).GetMethod("HideTip", Hidden).Invoke(host.Pill, null);
                });
                if (withWindow)
                {
                    host.PillClicked(host.Pill.Bounds);
                    shoot("demo-6-window", 900);
                    host.Pill.Seen();
                    host.PillClicked(host.Pill.Bounds);
                }
                self.Refresh();
                TimeSpan before = self.TotalProcessorTime;
                shoot("demo-7-rest", 5000);
                self.Refresh();
                Console.WriteLine("processor time in 5 s of rest: " + (self.TotalProcessorTime - before).TotalMilliseconds + " ms");
            }
            Thread.Sleep(500);
            Console.WriteLine("problems: " + (File.Exists(Path.Combine(folder, "errors.log")) ? File.ReadAllText(Path.Combine(folder, "errors.log")) : "none"));
        }

        private static void DrawWindow(MainWindow window, string folder, string name)
        {
            window.OpenFrom(Rectangle.Empty);
            Settle(window);
            using (Bitmap picture = new Bitmap(window.Width, window.Height))
            {
                window.DrawToBitmap(picture, new Rectangle(Point.Empty, window.Size));
                picture.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
            }
        }

        // ------------------------------------------------ Whole program

        // Stands in for the program: writes down how it was started.
        private static void BuildStub(string file)
        {
            string source = "class S{static void Main(string[] a){System.IO.File.WriteAllLines(System.Reflection.Assembly.GetExecutingAssembly().Location+\".started\",a);}}";
            System.CodeDom.Compiler.CompilerParameters options = new System.CodeDom.Compiler.CompilerParameters();
            options.GenerateExecutable = true;
            options.OutputAssembly = file;
            options.CompilerOptions = "/target:winexe";
            File.Delete(file);
            using (Microsoft.CSharp.CSharpCodeProvider compiler = new Microsoft.CSharp.CSharpCodeProvider())
                Check(!compiler.CompileAssemblyFromSource(options, source).Errors.HasErrors, "stub compiles");
        }

        private static HintBox FindBox(Control parent, string start)
        {
            foreach (Control child in parent.Controls)
            {
                HintBox box = child as HintBox;
                if (box != null && box.AccessibleName.StartsWith(start)) return box;
                box = FindBox(child, start);
                if (box != null) return box;
            }
            return null;
        }

        private static MainWindow OpenWindow()
        {
            foreach (Form form in new System.Collections.ArrayList(Application.OpenForms))
                if (form is MainWindow && ((MainWindow)form).IsOpen) return (MainWindow)form;
            return null;
        }

        // Uses the real "Send to" entry and checks that it starts the program with the files.
        private static void CheckSendTo(AppEnvironment environment)
        {
            string file = Path.Combine(NewFolder(), Arabic + " 1.txt");
            using (Process.Start(environment.SendToLink, "\"" + file + "\" \"C:\\b c.txt\"")) { }
            string started = environment.ExeFile + ".started";
            WaitFor(delegate { return File.Exists(started) && new FileInfo(started).Length > 0; }, "program started by Send to");
            Thread.Sleep(200);
            Same("--send|" + file + "|C:\\b c.txt", string.Join("|", File.ReadAllLines(started)), "arguments");
        }

        private static void ChangeRule(AppEnvironment environment, Action<System.Security.AccessControl.RegistrySecurity> change)
        {
            using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(environment.RunKey,
                Microsoft.Win32.RegistryKeyPermissionCheck.ReadWriteSubTree,
                System.Security.AccessControl.RegistryRights.ReadKey | System.Security.AccessControl.RegistryRights.ChangePermissions))
            {
                System.Security.AccessControl.RegistrySecurity security = key.GetAccessControl();
                change(security);
                key.SetAccessControl(security);
            }
        }

        private static object StartCommand(AppEnvironment environment)
        {
            using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(environment.RunKey))
                return key.GetValue("PhoneSend");
        }

        private sealed class Launches : List<string>
        {
            public readonly List<string> Messages = new List<string>();
            public Launches(AppEnvironment environment)
            {
                environment.Launch = delegate(string program, string arguments) { lock (this) Add(program + "|" + arguments); };
                environment.ShowMessage = delegate(string text) { lock (Messages) Messages.Add(text); };
            }
        }

        private sealed class TestTray : TrayApp
        {
            public readonly List<Report> Shown = new List<Report>();
            public bool Confirm = true;
            public TestTray(AppEnvironment environment, Settings settings) : base(environment, settings) { }
            protected override void ShowNotification(Report report)
            {
                base.ShowNotification(report);
                lock (Shown) Shown.Add(report);
            }
            protected override bool ConfirmRemoval() { return Confirm; }
            public int ExitQuestions;
            protected override bool ConfirmExitWhileSending() { ExitQuestions++; return Confirm; }
            public bool Has(string title) { lock (Shown) return Shown.Exists(delegate(Report r) { return r.Title == title; }); }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string type, string title);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr a, IntPtr b);

        // What Windows causes when the icon near the clock is clicked.
        private static void ClickIcon(TrayApp app, MouseButtons button)
        {
            const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            object icon = typeof(TrayApp).GetField("icon", Hidden).GetValue(app);
            typeof(NotifyIcon).GetMethod("OnMouseClick", Hidden).Invoke(icon, new object[] { new MouseEventArgs(button, 1, 0, 0, 0) });
        }

        private static void PressShortcut()
        {
            IntPtr window = FindWindow(null, "PhoneSend shortcut");
            Check(window != IntPtr.Zero, "shortcut window");
            PostMessage(window, 0x0312, (IntPtr)1, IntPtr.Zero);
        }

        // Ends the program as its menu does, or closes the setup window. Does nothing when it has already ended.
        private static void EndProgram()
        {
            Control setup = Control.FromHandle(FindWindow(null, "PhoneSend setup"));
            if (setup != null) setup.BeginInvoke((MethodInvoker)((Form)setup).Close);
            Control window = Control.FromHandle(FindWindow(null, "PhoneSend shortcut"));
            if (window == null) return;
            const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            Action pressed = (Action)window.GetType().GetField("pressed", Hidden).GetValue(window);
            try { window.BeginInvoke((MethodInvoker)((TrayApp)pressed.Target).ExitThread); }
            catch (InvalidOperationException) { log.WriteLine("      (the program ended by itself)"); }
        }

        // Runs body on another thread while the program runs on this one, then ends the program.
        private static void Alongside(Action program, Action body)
        {
            Exception problem = null;
            Thread user = new Thread(delegate()
            {
                try { body(); }
                catch (Exception e) { problem = e; }
                EndProgram();
            });
            user.SetApartmentState(ApartmentState.STA);
            user.IsBackground = true;
            user.Start();
            program();
            user.Join();
            if (problem != null) throw new Exception(problem.ToString());
        }

        // One line of the menu as it would open now, found by how it starts.
        private sealed class Line
        {
            public Action Run;
            public bool? On;
            public string Hint;
        }

        private static Line MenuLine(TrayApp app, string start)
        {
            const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            object menu = typeof(TrayApp).GetMethod("NewMenu", Hidden).Invoke(app, null);
            foreach (object item in (System.Collections.IEnumerable)typeof(BarMenu).GetField("items", Hidden).GetValue(menu))
            {
                string label = (string)item.GetType().GetField("Label").GetValue(item);
                if (label == null || !label.StartsWith(start)) continue;
                return new Line { Run = (Action)item.GetType().GetField("Run").GetValue(item), On = (bool?)item.GetType().GetField("On").GetValue(item), Hint = (string)item.GetType().GetField("Hint").GetValue(item) };
            }
            return null;
        }

        private static void Choose(TrayApp app, string start)
        {
            Line line = MenuLine(app, start);
            if (line == null) throw new Exception("No menu line " + start);
            line.Run();
        }

        private static void OnWindow(MethodInvoker action)
        {
            Control window = Control.FromHandle(FindWindow(null, "PhoneSend shortcut"));
            window.Invoke(action);
        }

        private static void ProgramTests()
        {
            Test("entries: Send to > Phone starts the program where it is, with the files; start with Windows can be switched", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    BuildStub(environment.ExeFile);
                    Same(null, WindowsEntries.Refresh(environment, null), "refused entries");
                    CheckSendTo(environment);
                    Check(!Directory.Exists(environment.SettingsFolder), "the program is not copied");

                    Check(!WindowsEntries.StartsWithWindows(environment), "off at first");
                    WindowsEntries.SetStartWithWindows(environment, true);
                    Check(WindowsEntries.StartsWithWindows(environment), "on");
                    Same("\"" + environment.ExeFile + "\" --background", StartCommand(environment), "start command");
                    WindowsEntries.SetStartWithWindows(environment, false);
                    WindowsEntries.SetStartWithWindows(environment, false);
                    Check(!WindowsEntries.StartsWithWindows(environment), "off");
                }
            });
            Test("entries: corrected after PhoneSend.exe was moved, otherwise left alone", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    Same(null, WindowsEntries.Refresh(environment, null), "refused entries");
                    WindowsEntries.SetStartWithWindows(environment, true);
                    string moved = Path.Combine(NewFolder(), "new place " + Arabic, "PhoneSend.exe");
                    Directory.CreateDirectory(Path.GetDirectoryName(moved));
                    File.Delete(environment.ExeFile);
                    environment.ExeFile = moved;
                    BuildStub(moved);
                    Same(null, WindowsEntries.Refresh(environment, null), "refused entries");
                    CheckSendTo(environment);
                    Same("\"" + moved + "\" --background", StartCommand(environment), "start command");

                    DateTime old = new DateTime(2020, 1, 2, 3, 4, 5);
                    File.SetLastWriteTime(environment.SendToLink, old);
                    WindowsEntries.SetStartWithWindows(environment, false);
                    Same(null, WindowsEntries.Refresh(environment, null), "refused entries");
                    Same(old, File.GetLastWriteTime(environment.SendToLink), "a correct entry is not written again");
                    Check(!WindowsEntries.StartsWithWindows(environment), "stays off");

                    File.WriteAllText(environment.SendToLink, "damaged");
                    Same(null, WindowsEntries.Refresh(environment, null), "refused entries");
                    File.Delete(moved + ".started");
                    CheckSendTo(environment);
                }
            });
            Test("entries: a protected old entry stops neither the other entry nor the program", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    Launches launches = new Launches(environment);
                    string exe = environment.ExeFile;
                    environment.ExeFile = "C:\\old\\PhoneSend.exe"; // what an earlier version left behind
                    Same(null, WindowsEntries.Refresh(environment, true), "old entries");
                    environment.ExeFile = exe;
                    string oldStart = "\"C:\\old\\PhoneSend.exe\" --background";

                    System.Security.AccessControl.RegistryAccessRule deny = new System.Security.AccessControl.RegistryAccessRule(
                        System.Security.Principal.WindowsIdentity.GetCurrent().User,
                        System.Security.AccessControl.RegistryRights.SetValue, System.Security.AccessControl.AccessControlType.Deny);
                    ChangeRule(environment, delegate(System.Security.AccessControl.RegistrySecurity s) { s.AddAccessRule(deny); });
                    try
                    {
                        string text = WindowsEntries.Refresh(environment, true);
                        Check(text.StartsWith("\"Start with Windows\" could not"), "names the start entry only, but: " + text);
                        Same(oldStart, StartCommand(environment), "protected start entry");
                        BuildStub(exe);
                        CheckSendTo(environment);

                        environment.ExeFile = "C:\\old\\PhoneSend.exe";
                        WindowsEntries.Refresh(environment, null);
                        environment.ExeFile = exe;
                        File.SetAttributes(environment.SendToLink, FileAttributes.ReadOnly);
                        text = WindowsEntries.Refresh(environment, null);
                        Check(text.StartsWith("\"Start with Windows\" and \"Send to > Phone\" could not"), "names both, but: " + text);
                        Check(text.Length <= 250, "fits into a notification");

                        new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me).Save();
                        Alongside(delegate { Program.Run(new string[0], environment); }, delegate
                        {
                            WaitFor(delegate { return FindWindow(null, "PhoneSend shortcut") != IntPtr.Zero; }, "tray program");
                            fake.AddText(FakeTelegram.Me, "works anyway");
                            WaitFor(delegate { return Clipboard.GetText() == "works anyway"; }, "received text");
                        });
                        Same(0, launches.Messages.Count, "windows that must be clicked away");
                    }
                    finally
                    {
                        File.SetAttributes(environment.SendToLink, FileAttributes.Normal);
                        ChangeRule(environment, delegate(System.Security.AccessControl.RegistrySecurity s) { s.RemoveAccessRule(deny); });
                    }
                    Same(null, WindowsEntries.Refresh(environment, null), "once nothing is protected");
                    Same("\"" + exe + "\" --background", StartCommand(environment), "start entry corrected later");
                    Same(null, WindowsEntries.Refresh(environment, false), "switched off");
                    Check(!WindowsEntries.StartsWithWindows(environment), "off");
                }
            });
            Test("remove: only PhoneSend.exe and the files in FromPhone are left, and nothing is started", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    Launches launches = new Launches(environment);
                    Same(null, WindowsEntries.Refresh(environment, null), "refused entries");
                    WindowsEntries.SetStartWithWindows(environment, true);
                    Settings settings = new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me);
                    settings.Save();
                    Directory.CreateDirectory(environment.ReceiveFolder);
                    File.WriteAllText(Path.Combine(environment.ReceiveFolder, "keep.txt"), "x");
                    TextHistory history = new TextHistory(environment.HistoryFile);
                    history.Add(1, "private");
                    File.WriteAllText(environment.ErrorFile, "an old problem");
                    WindowsEntries.Remove(environment, settings, history);
                    settings.Add(1);
                    settings.Save();
                    history.Add(2, "late");
                    Check(!Directory.Exists(environment.SettingsFolder), "the token is gone and stays gone");
                    Check(!File.Exists(environment.SendToLink) && !WindowsEntries.StartsWithWindows(environment), "no Send to entry, no start with Windows");
                    Check(File.Exists(Path.Combine(environment.ReceiveFolder, "keep.txt")), "received files stay");
                    Check(File.Exists(environment.ExeFile), "the program file stays");
                    Same(0, launches.Count, "started programs");
                    settings = new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me);
                    WindowsEntries.Remove(environment, settings, history); // again, when everything is already gone
                    settings.Save();
                    Check(!Directory.Exists(environment.SettingsFolder), "the token does not come back");
                }
            });
            Test("whole program: first start sets up and keeps running, without copying or starting a program", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    Launches launches = new Launches(environment);
                    Alongside(delegate { Same(0, Program.Run(new string[0], environment), "exit code"); }, delegate
                    {
                        Control form = null;
                        WaitFor(delegate { form = Control.FromHandle(FindWindow(null, "PhoneSend setup")); return form != null && form.Visible; }, "setup form");
                        form.Invoke((MethodInvoker)delegate { Find<TextBox>(form, null).Text = FakeTelegram.Token; Find<Button>(form, "Continue").PerformClick(); });
                        WaitFor(delegate { return Code(form) != ""; }, "code");
                        fake.AddText(FakeTelegram.Me, Code(form));
                        WaitFor(delegate { return FindWindow(null, "PhoneSend shortcut") != IntPtr.Zero; }, "tray program");
                        fake.AddText(FakeTelegram.Me, "after setup");
                        WaitFor(delegate { return Clipboard.GetText() == "after setup"; }, "received text right after setup");
                        WaitFor(delegate { return OpenWindow() != null; }, "PhoneSend window");
                        WaitFor(delegate { return (int)OpenWindow().Invoke((Func<int>)delegate { return Find<TextList>(OpenWindow(), null).Count; }) == 1; }, "the text appears in the open window");
                    });
                    Same(0, launches.Count, "started programs");
                    Same(0, launches.Messages.Count, "problems");
                    Same("history.dat|settings.dat", string.Join("|", Array.ConvertAll<string, string>(Directory.GetFileSystemEntries(environment.SettingsFolder), Path.GetFileName)), "files in the settings folder");
                    Check(File.Exists(environment.SendToLink), "Send to entry");
                    Same("\"" + environment.ExeFile + "\" --background", StartCommand(environment), "starts with Windows");
                    Same(FakeTelegram.Me, Settings.Load(environment.SettingsFile).Owner, "owner");
                }
            });
            Test("whole program: where Ctrl+Alt+C types a letter, it stays a letter and sends nothing", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    // Only pretended. Never load or unload a keyboard in a test: the list belongs to the user, also on a hidden desktop.
                    AppEnvironment environment = TestEnvironment(fake);
                    environment.LetterOfShortcut = delegate { return "\u0107"; };
                    Settings settings = new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me);
                    settings.Save();
                    for (int start = 1; start <= 2; start++)
                        using (TestTray app = new TestTray(environment, Settings.Load(environment.SettingsFile)))
                        {
                            app.Start();
                            Check(!app.HasShortcut, "no shortcut");
                            Same(null, MenuLine(app, "Send clipboard now").Hint, "its menu does not promise the keys");
                            Alongside(delegate { Application.Run(app); }, delegate
                            {
                                WaitFor(delegate { return FindWindow(null, "PhoneSend shortcut") != IntPtr.Zero; }, "window");
                                Clipboard.SetText("private");
                                PressShortcut(); // as if the keyboard had been added only now
                                Thread.Sleep(700);
                            });
                            Same(start == 1, app.Has("Ctrl+Alt+C stays a letter"), "told, but only once, start " + start);
                        }
                    Same(0, fake.Calls("sendMessage").Count, "sent texts");
                }
            });
            Test("whole program: shortcut, Send to, receiving, menu and remove", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    Launches launches = new Launches(environment);
                    Same(null, WindowsEntries.Refresh(environment, null), "refused entries");
                    Settings settings = new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me);
                    settings.Save();
                    // Held as Program.Run does, so that a second start finds a running program.
                    using (Mutex single = new Mutex(true, @"Global\" + environment.InstanceName))
                    using (TestTray app = new TestTray(environment, settings))
                    {
                        app.Start();
                        Alongside(delegate { Application.Run(app); }, delegate
                        {
                            WaitFor(delegate { return FindWindow(null, "PhoneSend shortcut") != IntPtr.Zero; }, "window");
                            Clipboard.Clear();
                            PressShortcut();
                            WaitFor(delegate { return app.Has("Nothing to send"); }, "message about an empty clipboard");
                            Clipboard.SetText(Arabic + " link");
                            PressShortcut();
                            WaitFor(delegate { return fake.Calls("sendMessage").Count == 1; }, "text by shortcut");
                            Same(Arabic + " link", fake.Calls("sendMessage")[0].Text, "text");
                            Clipboard.SetImage(new Bitmap(40, 30));
                            PressShortcut();
                            WaitFor(delegate { return fake.Calls("sendPhoto").Count == 1; }, "picture by shortcut");
                            string file = Path.Combine(NewFolder(), Arabic + ".txt");
                            File.WriteAllText(file, "content");
                            System.Collections.Specialized.StringCollection list = new System.Collections.Specialized.StringCollection();
                            list.Add(file);
                            Clipboard.SetFileDropList(list);
                            OnWindow(delegate { Same("or press Ctrl+Alt+C", MenuLine(app, "Send clipboard now").Hint, "the menu names the keys"); Choose(app, "Send clipboard now"); });
                            WaitFor(delegate { return fake.Calls("sendDocument").Count == 1; }, "copied file by menu");

                            Same(0, Program.Run(new string[] { "--send", file, file }, environment), "second program");
                            WaitFor(delegate { return fake.Calls("sendDocument").Count == 3; }, "files by Send to");
                            Same(Arabic + ".txt", fake.Calls("sendDocument")[2].FileName, "file name");
                            Same(0, launches.Messages.Count, "messages");
                            Same(0, Program.Run(new string[] { "--background" }, environment), "started again by Windows");
                            Thread.Sleep(300);
                            Check(OpenWindow() == null, "no window that nobody asked for");
                            Same(0, Program.Run(new string[0], environment), "second start");
                            WaitFor(delegate { return OpenWindow() != null; }, "a second start opens the window");
                            Form main = OpenWindow();
                            int sentBefore = fake.Calls("sendMessage").Count;
                            main.Invoke((MethodInvoker)delegate { FindBox(main, "Type").Text = "typed " + Arabic; Find<Button>(main, "Send").PerformClick(); });
                            WaitFor(delegate { return fake.Calls("sendMessage").Count == sentBefore + 1; }, "text from the window");
                            Same("typed " + Arabic, fake.Calls("sendMessage")[sentBefore].Text, "typed text");
                            WaitFor(delegate { return AllText(main).Contains("Sent to phone"); }, "result in the window");
                            WaitFor(delegate { return AllText(main).Contains("Connected"); }, "connection in the window");
                            main.Invoke((MethodInvoker)main.Close);
                            WaitFor(delegate { return OpenWindow() == null; }, "closed");
                            OnWindow(delegate { Choose(app, "Open PhoneSend"); });
                            Check(OpenWindow() != null, "opened by the menu; closing the window did not end the program");
                            OnWindow(delegate { OpenWindow().Close(); });
                            OnWindow(delegate { ClickIcon(app, MouseButtons.Right); });
                            Check(OpenWindow() == null, "a right click only opens the menu");
                            OnWindow(delegate { ClickIcon(app, MouseButtons.Left); });
                            Check(OpenWindow() != null, "opened by a click on the icon");
                            Same(0, launches.Messages.Count, "messages");

                            fake.AddText(FakeTelegram.Stranger, "evil");
                            fake.AddText(FakeTelegram.Me, "from phone " + Arabic);
                            WaitFor(delegate { return app.Has("Text from phone"); }, "received text");
                            Same("from phone " + Arabic, Clipboard.GetText(), "clipboard");
                            fake.AddMessage(FakeTelegram.Me, PhotoMessage(fake));
                            WaitFor(delegate { return app.Has("Photo from phone"); }, "received photo");
                            Same(new Size(90, 60), Clipboard.GetImage().Size, "clipboard picture");
                            fake.AddMessage(FakeTelegram.Me, DocumentMessage(fake, "report.exe", RandomBytes(99)));
                            WaitFor(delegate { return app.Has("File from phone"); }, "received file");
                            Same(Path.Combine(environment.ReceiveFolder, "report.exe"), Clipboard.GetFileDropList()[0], "clipboard file");
                            Same(0, launches.Count, "nothing was opened or started");

                            OnWindow(delegate { Choose(app, "Start with Windows"); });
                            Check(WindowsEntries.StartsWithWindows(environment), "start switched on");
                            OnWindow(delegate { Choose(app, "Start with Windows"); });
                            Check(!WindowsEntries.StartsWithWindows(environment), "start switched off");
                            OnWindow(delegate { Choose(app, "Open FromPhone"); });
                            Same("explorer.exe|\"" + environment.ReceiveFolder + "\"", launches[0], "opened folder");
                            TextHistory saved = new TextHistory(environment.HistoryFile);
                            saved.Load("none");
                            Same("from phone " + Arabic, saved.All()[0].Text, "saved text");
                            Same(1, saved.All().Length, "nothing from the stranger");

                            app.Confirm = false;
                            OnWindow(delegate { Choose(app, "Remove"); });
                            Check(File.Exists(environment.SettingsFile), "cancel removes nothing");
                            app.Confirm = true;
                            OnWindow(delegate { Choose(app, "Remove"); });
                            WaitFor(delegate { return !Directory.Exists(environment.SettingsFolder); }, "removal");
                            Check(!File.Exists(environment.SendToLink) && File.Exists(environment.ExeFile), "removed");
                            Same(1, launches.Count, "Remove starts nothing");
                        });
                    }
                }
            });
            Test("whole program: Exit closes it, keeps the setup, and asks first while sending", delegate
            {
                foreach (bool busy in new bool[] { false, true })
                    using (FakeTelegram fake = new FakeTelegram())
                    {
                        AppEnvironment environment = TestEnvironment(fake);
                        Launches launches = new Launches(environment);
                        Same(null, WindowsEntries.Refresh(environment, null), "refused entries");
                        WindowsEntries.SetStartWithWindows(environment, true);
                        Settings settings = new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me);
                        settings.Save();
                        using (TestTray app = new TestTray(environment, settings))
                        {
                            bool ended = false;
                            app.ThreadExit += delegate { ended = true; };
                            app.Start();
                            Alongside(delegate { Application.Run(app); }, delegate
                            {
                                WaitFor(delegate { return fake.Polls > 0; }, "running program");
                                if (busy)
                                {
                                    string file = Path.Combine(NewFolder(), "slow.txt");
                                    File.WriteAllText(file, "x");
                                    fake.RateLimitNext = 1; // the upload now waits for 3 seconds
                                    app.SendFiles(new string[] { file });
                                    WaitFor(delegate { return fake.RateLimitNext == 0; }, "sending");
                                    app.Confirm = false;
                                    OnWindow(delegate { Choose(app, "Close"); });
                                    Same(1, app.ExitQuestions, "questions while sending");
                                    Check(!ended, "still running after Cancel");
                                    WaitFor(delegate { return app.Has("Sent to phone"); }, "the transfer finishes");
                                }
                                OnWindow(delegate { Choose(app, "Close"); });
                                WaitFor(delegate { return ended; }, "program ended by Exit");
                                Same(busy ? 1 : 0, app.ExitQuestions, "no question when nothing is being sent");
                            });
                        }
                        Same(FakeTelegram.Me, Settings.Load(environment.SettingsFile).Owner, "setup is kept");
                        Check(File.Exists(environment.SendToLink) && WindowsEntries.StartsWithWindows(environment), "entries are kept");
                        Same(0, launches.Count, "nothing else was started");
                    }
            });
            Test("whole program: Pill Hub closes it, and it leaves starting with Windows to the hub", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    environment.InHub = true;
                    environment.QuitSignal = "Local\\" + environment.InstanceName + ".Quit";
                    Same(null, WindowsEntries.Refresh(environment, true), "refused entries");
                    Check(!WindowsEntries.StartsWithWindows(environment), "no entry of its own");
                    Check(File.Exists(environment.SendToLink), "Send to is set as usual");
                    Settings settings = new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me);
                    settings.Save();
                    using (EventWaitHandle quit = new EventWaitHandle(false, EventResetMode.ManualReset, environment.QuitSignal))
                    using (TestTray app = new TestTray(environment, settings))
                    {
                        bool ended = false;
                        app.ThreadExit += delegate { ended = true; };
                        app.Start();
                        Alongside(delegate { Application.Run(app); }, delegate
                        {
                            WaitFor(delegate { return fake.Polls > 0; }, "running program");
                            Check(!ended, "runs until the hub asks");
                            quit.Set();
                            WaitFor(delegate { return ended; }, "program ended by the hub");
                        });
                    }
                    Same(FakeTelegram.Me, Settings.Load(environment.SettingsFile).Owner, "setup is kept");
                }
            });
            Test("whole program: a file sent while the program is off starts it and is sent", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    Launches launches = new Launches(environment);
                    new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me).Save();
                    string file = Path.Combine(NewFolder(), "a.txt");
                    File.WriteAllText(file, "x");
                    Alongside(delegate { Program.Run(new string[] { "--send", file }, environment); },
                        delegate { WaitFor(delegate { return fake.Calls("sendDocument").Count == 1; }, "file"); });
                }
            });
            Test("whole program: a second copy changes nothing and opens the window of the first; its files are sent", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment running = TestEnvironment(fake);
                    new Launches(running);
                    new Settings(running.SettingsFile, FakeTelegram.Token, FakeTelegram.Me).Save();
                    AppEnvironment second = TestEnvironment(fake);
                    second.SettingsFolder = running.SettingsFolder;
                    second.SendToFolder = running.SendToFolder;
                    second.InstanceName = running.InstanceName;
                    Launches launches = new Launches(second);
                    string file = Path.Combine(NewFolder(), "a b.txt");
                    File.WriteAllText(file, "x");
                    Alongside(delegate { Program.Run(new string[] { "--background" }, running); }, delegate
                    {
                        WaitFor(delegate { return fake.Polls > 0; }, "running program");
                        byte[] link = File.ReadAllBytes(running.SendToLink);
                        Same(0, Program.Run(new string[0], second), "second copy");
                        WaitFor(delegate { return OpenWindow() != null; }, "window of the first copy");
                        SameBytes(link, File.ReadAllBytes(running.SendToLink), "Send to entry");
                        Program.Run(new string[] { "--send", file }, second);
                        WaitFor(delegate { return fake.Calls("sendDocument").Count == 1; }, "file given to the second copy");
                        Same(0, launches.Messages.Count, "messages");
                        Same(0, launches.Count, "started programs");
                    });
                }
            });
            Test("whole program: a refused token opens setup again, and Send to still works afterwards", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    Launches launches = new Launches(environment);
                    new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me).Save();
                    fake.TokenRevoked = true;
                    string file = Path.Combine(NewFolder(), "after.txt");
                    File.WriteAllText(file, "x");
                    Alongside(delegate { Program.Run(new string[0], environment); }, delegate
                    {
                        Control form = null;
                        WaitFor(delegate { form = Control.FromHandle(FindWindow(null, "PhoneSend setup")); return form != null && form.Visible; }, "setup window");
                        Check(AllText(form).Contains("no longer accepts"), "explanation");
                        fake.TokenRevoked = false;
                        form.Invoke((MethodInvoker)delegate { Find<TextBox>(form, null).Text = FakeTelegram.Token; Find<Button>(form, "Continue").PerformClick(); });
                        WaitFor(delegate { return Code(form) != ""; }, "code");
                        fake.AddText(FakeTelegram.Me, Code(form));
                        WaitFor(delegate { return FindWindow(null, "PhoneSend shortcut") != IntPtr.Zero; }, "tray program");
                        Program.Run(new string[] { "--send", file }, environment);
                        WaitFor(delegate { return fake.Calls("sendDocument").Count == 1; }, "file after the second setup");
                    });
                }
            });
        }

        // ------------------------------------------------ Safety

        private static void SafetyTests()
        {
            Test("safety: an unexpected problem is written down, without the token", delegate
            {
                string file = Path.Combine(NewFolder(), "new folder", "errors.log");
                int written = 0;
                Action count = delegate { written++; };
                ErrorLog.Written += count;
                try
                {
                    ErrorLog.Use(file);
                    ErrorLog.Write(new Exception("Request to https://api.telegram.org/bot" + FakeTelegram.Token + "/sendMessage failed " + Arabic));
                    string text = File.ReadAllText(file);
                    Check(text.Contains("sendMessage failed " + Arabic) && !text.Contains(FakeTelegram.Token) && text.Contains("(token)"), "log: " + text);
                    Check(!ErrorLog.Clean(Uri.EscapeDataString(FakeTelegram.Token)).Contains(FakeTelegram.Token.Split(':')[1]), "also when it is written as part of an address");
                    for (int i = 0; i < 60; i++) ErrorLog.Write(new Exception(new string('x', 8000)));
                    Check(new FileInfo(file).Length < 250 * 1024, "the log stays small: " + new FileInfo(file).Length);
                    using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None)) ErrorLog.Write(new Exception("while it is locked"));
                    Same(62, written, "times the program was told");
                }
                finally
                {
                    ErrorLog.Written -= count;
                    ErrorLog.Use(null);
                }
            });
            Test("safety: options are kept with the settings and survive a restart", delegate
            {
                string file = Path.Combine(NewFolder(), "settings.dat");
                Settings settings = new Settings(file, FakeTelegram.Token, FakeTelegram.Me);
                Same(1L, settings.GetOption("pill", 1), "usual value");
                settings.SetOption("pill", 0);
                settings.SetOption("pinned", 1);
                Settings loaded = Settings.Load(file);
                Same(0L, loaded.GetOption("pill", 1), "switched off");
                Same(1L, loaded.GetOption("pinned", 0), "pinned");
                loaded.SetOption("pill", null);
                Same(1L, Settings.Load(file).GetOption("pill", 1), "usual again");
                Same(FakeTelegram.Token, Settings.Load(file).Token, "token");
            });
            Test("send: progress goes from nothing to everything over all files", delegate
            {
                WithSender(delegate(FakeTelegram fake, Sender sender, List<int> waits)
                {
                    List<double> parts = new List<double>();
                    sender.Progress = delegate(double part) { lock (parts) parts.Add(part); };
                    string folder = NewFolder();
                    string[] files = { Path.Combine(folder, "a.bin"), Path.Combine(folder, "b.bin") };
                    foreach (string file in files) File.WriteAllBytes(file, RandomBytes(3000000));
                    Outgoing item = new Outgoing();
                    item.Files = files;
                    Check(!sender.Send(item).IsProblem, "sent");
                    Check(parts.Count > 10, "steps: " + parts.Count);
                    for (int i = 1; i < parts.Count; i++) Check(parts[i] >= parts[i - 1], "never back: " + parts[i - 1] + " to " + parts[i]);
                    Check(parts[0] < 0.1 && parts[parts.Count - 1] == 1, "from " + parts[0] + " to " + parts[parts.Count - 1]);
                });
            });
            Test("receive: one message that causes an unexpected problem does not stop the ones after it", delegate
            {
                using (Bench bench = new Bench())
                {
                    bench.Host.BreakOn = "breaks";
                    bench.Fake.AddText(FakeTelegram.Me, "breaks");
                    bench.Start();
                    WaitFor(delegate { return bench.Host.Titles.Contains("Received, but not copied"); }, "told");
                    Same("breaks", bench.Texts, "it is in the list all the same");
                    bench.Host.BreakNotify = true; // the next report fails, in the middle of a message
                    bench.Fake.AddMessage(FakeTelegram.Me, FakeTelegram.Map("sticker", FakeTelegram.Map("file_id", "s")));
                    WaitFor(delegate { return bench.Host.Titles.EndsWith("|Not received"); }, "told again, but: " + bench.Host.Titles);
                    bench.Fake.AddText(FakeTelegram.Me, "after it");
                    WaitFor(delegate { return bench.Host.Texts == "after it"; }, "the next one, but got: " + bench.Host.Texts);
                    WaitFor(delegate { return bench.Fake.WaitingUpdates == 0; }, "both are done with");
                }
            });
        }

        // ------------------------------------------------ Pill

        // A program with windows like those of a taskbar. Each argument is "class|title|parent|x|y|width|height".
        private const string FakeBarSource = @"
using System; using System.Runtime.InteropServices; using System.Collections.Generic;
class Bar {
    delegate IntPtr Proc(IntPtr w, uint m, IntPtr a, IntPtr b);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Kind { public uint Style; public Proc Proc; public int A, B; public IntPtr Instance, Icon, Cursor, Back; public string Menu, Name; }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr W; public uint M; public IntPtr A, B; public uint T; public int X, Y; }
    [DllImport(""user32.dll"", CharSet = CharSet.Unicode)] static extern ushort RegisterClassW(ref Kind k);
    [DllImport(""user32.dll"", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(uint ex, string c, string t, uint s, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr d);
    [DllImport(""user32.dll"", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProcW(IntPtr w, uint m, IntPtr a, IntPtr b);
    [DllImport(""user32.dll"")] static extern int GetMessageW(out Msg m, IntPtr w, uint a, uint b);
    [DllImport(""user32.dll"")] static extern IntPtr DispatchMessageW(ref Msg m);
    [DllImport(""user32.dll"")] static extern bool SetProcessDpiAwarenessContext(IntPtr c);
    [DllImport(""kernel32.dll"")] static extern IntPtr GetModuleHandleW(IntPtr n);
    [DllImport(""user32.dll"", CharSet = CharSet.Unicode)] static extern bool SetPropW(IntPtr w, string n, IntPtr v);
    [DllImport(""user32.dll"")] static extern IntPtr GetAncestor(IntPtr w, uint f);
    static readonly Proc Default = Hear;
    // Explorer opens the taskbar's menu for this message; here it only leaves a mark
    static IntPtr Hear(IntPtr w, uint m, IntPtr a, IntPtr b) {
        if (m == 0x7B && GetAncestor(w, 2) == w) { SetPropW(w, ""Tests.BarMenu"", new IntPtr(1)); return IntPtr.Zero; }
        return DefWindowProcW(w, m, a, b);
    }
    static int Main(string[] args) {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        List<IntPtr> made = new List<IntPtr>(); HashSet<string> known = new HashSet<string>();
        foreach (string arg in args) {
            string[] p = arg.Split('|');
            if (known.Add(p[0])) { Kind k = new Kind(); k.Proc = Default; k.Name = p[0]; k.Instance = GetModuleHandleW(IntPtr.Zero); k.Back = (IntPtr)6; if (RegisterClassW(ref k) == 0) return 2; }
            int parent = int.Parse(p[2]);
            IntPtr w = CreateWindowExW(parent < 0 ? 0x08000088u : 0, p[0], p[1], parent < 0 ? 0x92000000u : 0x56000000u, int.Parse(p[3]), int.Parse(p[4]), int.Parse(p[5]), int.Parse(p[6]),
                parent < 0 ? IntPtr.Zero : made[parent], IntPtr.Zero, GetModuleHandleW(IntPtr.Zero), IntPtr.Zero);
            if (w == IntPtr.Zero) return 3;
            made.Add(w);
        }
        Msg m; while (GetMessageW(out m, IntPtr.Zero, 0, 0) > 0) DispatchMessageW(ref m);
        return 0;
    }
}";

        private sealed class FakeBar : IDisposable
        {
            private static readonly Dictionary<string, string> Programs = new Dictionary<string, string>();
            private readonly Process process;

            public FakeBar(string program, string mainClass, params string[] windows)
            {
                string file;
                if (!Programs.TryGetValue(program, out file))
                {
                    file = Path.Combine(NewFolder(), program + ".exe");
                    System.CodeDom.Compiler.CompilerParameters options = new System.CodeDom.Compiler.CompilerParameters(new string[] { "System.dll", "System.Core.dll" }, file);
                    options.GenerateExecutable = true;
                    options.CompilerOptions = "/target:winexe";
                    using (Microsoft.CSharp.CSharpCodeProvider compiler = new Microsoft.CSharp.CSharpCodeProvider())
                    {
                        System.CodeDom.Compiler.CompilerResults results = compiler.CompileAssemblyFromSource(options, FakeBarSource);
                        Check(!results.Errors.HasErrors, "the fake bar compiles: " + (results.Errors.HasErrors ? results.Errors[0].ToString() : ""));
                    }
                    Programs[program] = file;
                }
                ProcessStartInfo start = new ProcessStartInfo(file, "\"" + string.Join("\" \"", windows) + "\"");
                start.UseShellExecute = false; // stays on this desktop
                process = Process.Start(start);
                WaitFor(delegate { Check(!process.HasExited, "the fake bar runs"); return Native.FindWindow(mainClass, null) != IntPtr.Zero; }, "fake bar");
                Thread.Sleep(150); // its other windows
            }

            // Ends at once, as Explorer does when it crashes.
            public void Dispose()
            {
                if (!process.HasExited) process.Kill();
                process.WaitForExit();
                process.Dispose();
            }

            private static Rectangle Screen { get { return Native.MainScreen(false); } }
            public static float Scale { get { using (Graphics graphics = Graphics.FromHwnd(IntPtr.Zero)) return graphics.DpiX / 96; } }

            public static FakeBar Taskbar(params string[] more)
            {
                int w = Screen.Width, h = (int)(40 * Scale);
                List<string> windows = new List<string>(new string[]
                {
                    "Shell_TrayWnd||-1|0|" + (Screen.Height - h) + "|" + w + "|" + h,
                    "ReBarWindow32||0|58|0|" + (w - 58 - 385) + "|" + h,
                    "MSTaskSwWClass||1|100|0|" + (w - 58 - 385 - 100) + "|" + h,
                    "TrayNotifyWnd||0|" + (w - 385) + "|0|385|" + h
                });
                windows.AddRange(more);
                return new FakeBar("FakeExplorer", "Shell_TrayWnd", windows.ToArray());
            }

            public static FakeBar Rusty(params string[] more)
            {
                int h = (int)(64 * Scale);
                List<string> windows = new List<string>(new string[] { "GPUI::Window||-1|" + (Screen.Width - 400) + "|" + (Screen.Height - h) + "|400|" + h });
                windows.AddRange(more);
                return new FakeBar("rustyfiles", "GPUI::Window", windows.ToArray());
            }
        }

        private sealed class FakePillHost : IPillHost
        {
            public readonly List<string> Calls = new List<string>();
            public Outgoing Dropped;
            public bool Breaks;
            private void Add(string call) { lock (Calls) Calls.Add(call); if (Breaks) throw new Exception("broken on purpose"); }
            public void PillClicked(Rectangle pill) { Add("click"); }
            public void PillMenu(Rectangle pill) { Add("menu"); }
            public void PillDropped(Outgoing item) { Dropped = item; Add("drop"); }
            public void PillShows(bool shown) { }
            public BarPlace Spot;
            public void PillMoved(BarPlace spot) { Spot = spot; Add("moved"); }
            public string All { get { lock (Calls) return string.Join("|", Calls); } }
        }

        private static IntPtr Child(string type)
        {
            IntPtr tray = Native.FindWindow("Shell_TrayWnd", null), strip = Native.FindWindowEx(tray, IntPtr.Zero, "ReBarWindow32", null);
            return type == "TrayNotifyWnd" ? Native.FindWindowEx(tray, IntPtr.Zero, type, null) : Native.FindWindowEx(strip, IntPtr.Zero, type, null);
        }

        private static Rectangle BoxOf(IntPtr window)
        {
            Native.Box box;
            Check(Native.TryGetBox(window, out box), "a window with a place");
            return box.Rectangle;
        }

        private static IntPtr PillWindow()
        {
            IntPtr tray = Native.FindWindow("Shell_TrayWnd", null);
            IntPtr inside = tray == IntPtr.Zero ? IntPtr.Zero : Native.FindWindowEx(tray, IntPtr.Zero, null, Pill.WindowTitle);
            return inside != IntPtr.Zero ? inside : Native.FindWindow(null, Pill.WindowTitle);
        }

        private static void WithPill(Action<Pill, FakePillHost> body) { WithPill(new BarPlace(), body); }

        private static void WithPill(BarPlace spot, Action<Pill, FakePillHost> body)
        {
            string errors = Path.Combine(NewFolder(), "errors.log");
            ErrorLog.Use(errors);
            FakePillHost host = new FakePillHost();
            using (Pill pill = new Pill(host, spot))
            {
                pill.Start();
                try { body(pill, host); }
                catch (Exception e)
                {
                    throw new Exception("With the pill at " + pill.Bounds + ", saying \"" + pill.Words + "\", problems: "
                        + (File.Exists(errors) ? File.ReadAllText(errors) : "none"), e);
                }
            }
            ErrorLog.Use(null);
            Check(host.Breaks || !File.Exists(errors), "no problem in the log: " + (File.Exists(errors) ? File.ReadAllText(errors) : ""));
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetProp(IntPtr window, string name);

        private static void PressPill(IntPtr window, int down)
        {
            IntPtr place = (IntPtr)(10 << 16 | 10);
            PostMessage(window, down, (IntPtr)1, place);
            PostMessage(window, down + 1, IntPtr.Zero, place);
        }

        // Holds the pill at a point near its corner, moves the pointer, and lets go.
        private static void DragPill(Pill pill, int right, int down)
        {
            IntPtr window = PillWindow();
            Rectangle before = pill.Bounds;
            Func<int, int, IntPtr> at = delegate(int x, int y) { return (IntPtr)((y & 0xFFFF) << 16 | x & 0xFFFF); };
            PostMessage(window, 0x0201, (IntPtr)1, at(10, 10));
            PostMessage(window, 0x0200, (IntPtr)1, at(10 + right, 10 + down));
            Thread.Sleep(80);
            // The pointer has not moved since, but the pill may have: then it is under the pointer again.
            int left = 10 + right - (BoxOf(window).Left - before.Left);
            PostMessage(window, 0x0202, IntPtr.Zero, at(left, 10 + down));
            Thread.Sleep(80);
        }

        [DllImport("user32.dll")]
        private static extern int GetGuiResources(IntPtr process, int kind);

        private static string Resources()
        {
            Process self = Process.GetCurrentProcess();
            return GetGuiResources(self.Handle, 0) + " drawing, " + GetGuiResources(self.Handle, 1) + " window, " + self.HandleCount + " handles, " + GC.GetTotalMemory(true) / 1024 + " KB";
        }

        // The points that differ from an empty ring are the plane. A circle around them that cannot be made smaller by
        // moving its middle has its middle where the plane is centered.
        private static PointF MiddleOfPlane(int size, float scale, out PointF weight)
        {
            List<Point> plane = new List<Point>();
            using (PillPainter painter = new PillPainter(scale, size, true, false))
            using (LayeredSurface surface = new LayeredSurface(painter.Width, size))
            {
                PillPainter.Frame frame = new PillPainter.Frame();
                frame.Mood = frame.OldMood = PillMood.Ready;
                frame.First = frame.OldFirst = frame.Second = frame.OldSecond = "";
                frame.Change = 1;
                frame.Ink = Color.White;
                painter.Draw(surface.Graphics, frame);
                surface.Graphics.Flush();
                float x = painter.Width / 2f, y = size / 2f, inside = 14 * scale; // the ring begins at 15
                for (int row = 0; row < size; row++)
                    for (int column = 0; column < painter.Width; column++)
                        if (Math.Sqrt(Math.Pow(column + 0.5 - x, 2) + Math.Pow(row + 0.5 - y, 2)) < inside && surface.Bitmap.GetPixel(column, row).A > 100) plane.Add(new Point(column, row));
                Check(plane.Count > 100, "the plane is drawn");
                weight = PointF.Empty;
                foreach (Point p in plane) weight = new PointF(weight.X + (p.X + 0.5f - x) / plane.Count / scale, weight.Y + (p.Y + 0.5f - y) / plane.Count / scale);
                PointF best = PointF.Empty;
                double smallest = double.MaxValue;
                for (float right = -4; right <= 4; right += 0.25f)
                    for (float down = -4; down <= 4; down += 0.25f)
                    {
                        double most = 0;
                        foreach (Point p in plane) most = Math.Max(most, Math.Pow(p.X + 0.5 - x - right * scale, 2) + Math.Pow(p.Y + 0.5 - y - down * scale, 2));
                        if (most >= smallest) continue;
                        smallest = most;
                        best = new PointF(right, down);
                    }
                return best;
            }
        }

        // What the pill draws, as the edges of what can be seen: the ring and each of the two lines.
        private static Rectangle[] PartsOfPill(float scale, int height, bool island, string first, string second, out int width)
        {
            using (PillPainter painter = new PillPainter(scale, height, false, island))
            using (LayeredSurface surface = new LayeredSurface(painter.Width, height))
            {
                int all = width = painter.Width;
                PillPainter.Frame frame = new PillPainter.Frame();
                frame.Mood = frame.OldMood = PillMood.Ready;
                frame.First = frame.OldFirst = first;
                frame.Second = frame.OldSecond = second;
                frame.Change = 1;
                frame.Ink = Color.White;
                painter.Draw(surface.Graphics, frame);
                surface.Graphics.Flush();
                Func<int, int, bool> isDrawn = delegate(int x, int y) { return surface.Bitmap.GetPixel(x, y).A > 90; };
                Func<int, int, int, int, Rectangle> around = delegate(int left, int top, int right, int bottom)
                {
                    int l = int.MaxValue, t = int.MaxValue, r = -1, b = -1;
                    for (int y = top; y < bottom; y++)
                        for (int x = left; x < right; x++)
                            if (isDrawn(x, y)) { l = Math.Min(l, x); t = Math.Min(t, y); r = Math.Max(r, x + 1); b = Math.Max(b, y + 1); }
                    return Rectangle.FromLTRB(l, t, r, b);
                };
                Func<int, bool> isEmpty = delegate(int x) { for (int y = 0; y < height; y++) if (isDrawn(x, y)) return false; return true; };
                int start = 0, end;
                while (isEmpty(start)) start++;
                end = start;
                while (!isEmpty(end)) end++;
                int between = (int)Math.Round(height * 0.52f);
                Func<int, bool> isCrossed = delegate(int y) { for (int x = end; x < all; x++) if (isDrawn(x, y)) return true; return false; };
                while (isCrossed(between)) between++;
                return new Rectangle[] { around(start, 0, end, height), around(end, 0, width, between), around(end, between, width, height) };
            }
        }

        private static void PillTests()
        {
            Test("pill: no empty space, the same distances as NetSpeedPill, and everything in the middle", delegate
            {
                foreach (bool island in new bool[] { false, true })
                    foreach (float scale in new float[] { 1, 1.25f, 1.5f, 2 })
                    {
                        string where = (island ? "island " : "taskbar ") + scale + ": ";
                        int height = (int)(scale * (island ? 43.2f : 36)), width, any;
                        Rectangle[] parts = PartsOfPill(scale, height, island, "Phone", "Ready", out width);
                        Rectangle ring = parts[0], upper = parts[1], lower = parts[2];
                        string all = where + "ring " + ring + ", lines " + upper + " " + lower + ", width " + width + " height " + height;
                        Check(Math.Abs(ring.Height - (island ? 34 : 30) * scale) <= 1.5 && Math.Abs(ring.Width - ring.Height) <= 1, "as large as the ring beside it: " + all);
                        Check(Math.Abs(ring.Top - (height - ring.Bottom)) <= 1, "ring in the middle: " + all);
                        Rectangle[] flat = PartsOfPill(scale, height, island, "Pen", "Rex", out any); // nothing above the capitals or below the line
                        Check(Math.Abs(flat[1].Top - (height - flat[2].Bottom)) <= 1, "words in the middle: " + flat[1] + " " + flat[2] + " in " + height);
                        Check(Math.Abs(upper.Left - lower.Left) <= 1, "both lines begin at the same place: " + all);
                        Check(Math.Abs(upper.Left - ring.Right - 11 * scale) <= 1.5 * scale, "distance of the words from the ring: " + all);
                        float end = island ? 14 : 4;
                        Check(Math.Abs(width - upper.Right - end * scale) <= 1.5 * scale, "no empty space after the words: " + all);
                        if (!island) Check(Math.Abs(ring.Left - (width - upper.Right)) <= 1.5 * scale, "the same at both ends: " + all);
                        foreach (string[] words in new string[][] { new string[] { "Phone", "Wait..." }, new string[] { "Phone", "Offline" }, new string[] { "Phone", "Sending" },
                            new string[] { "Phone", "99%" }, new string[] { "Phone", "Failed" }, new string[] { "Phone", "99 new" }, new string[] { "Phone", "99+" }, new string[] { "Photo", "Ctrl+V" }, new string[] { "Drop", "to send" } })
                        {
                            Rectangle[] other = PartsOfPill(scale, height, island, words[0], words[1], out any);
                            Same(width, any, "never changes its width");
                            Check(Math.Max(other[1].Right, other[2].Right) <= width - (island ? 8 * scale : 0), where + words[1] + " fits: " + other[2] + " in " + width);
                        }
                    }
            });
            Test("pill: the plane is in the middle of its ring", delegate
            {
                PointF weight, off = MiddleOfPlane(144, 4, out weight);
                Check(Math.Abs(off.X) <= 0.6 && Math.Abs(off.Y) <= 0.6, "about the same distance all around, but it is off by " + off);
                Check(Math.Abs(weight.X) <= 0.6 && Math.Abs(weight.Y) <= 0.6, "its weight in the middle, but it is off by " + weight);
            });
            if (group == "pill") Native.SetThreadDpiAwarenessContext(new IntPtr(-4)); // real points, as the pill
            Test("pill: has its own place in the Windows taskbar, the apps make room and get it back", delegate
            {
                using (FakeBar.Taskbar())
                {
                    Rectangle before = BoxOf(Child("MSTaskSwWClass"));
                    WithPill(delegate(Pill pill, FakePillHost host)
                    {
                        WaitFor(delegate { return !pill.Bounds.IsEmpty; }, "pill");
                        WaitFor(delegate { return BoxOf(Child("MSTaskSwWClass")).Right <= pill.Bounds.Left; }, "the apps make room");
                        Rectangle place = pill.Bounds, tray = BoxOf(Child("TrayNotifyWnd"));
                        Check(place.Right <= tray.Left && place.Right > tray.Left - 20, "right before the tray: " + place + " and " + tray);
                        Check(place.Top >= tray.Top && place.Bottom <= tray.Bottom, "inside the height of the bar: " + place);
                        Same(place, BoxOf(PillWindow()), "where its window really is");

                        // Another widget takes more room from the apps: nobody pushes back.
                        IntPtr apps = Child("MSTaskSwWClass");
                        Rectangle narrow = BoxOf(apps);
                        Native.SetWindowPos(apps, IntPtr.Zero, 0, 0, narrow.Width - 150, narrow.Height, Native.NoMove | Native.NoOrder | Native.NoActivate);
                        Thread.Sleep(1300);
                        Same(narrow.Width - 150, BoxOf(apps).Width, "the room of the other widget");
                        Same(place, pill.Bounds, "the pill stays");
                        // Explorer lays the bar out again, as it does when an app is opened.
                        Native.SetWindowPos(apps, IntPtr.Zero, 0, 0, before.Width, before.Height, Native.NoMove | Native.NoOrder | Native.NoActivate);
                        WaitFor(delegate { return BoxOf(apps).Right <= pill.Bounds.Left; }, "room again");
                        Same(place, pill.Bounds, "the same place");
                    });
                    WaitFor(delegate { return BoxOf(Child("MSTaskSwWClass")) == before; }, "the apps have their room back");
                    Check(PillWindow() == IntPtr.Zero, "no window is left");
                }
            });
            Test("pill: comes back after Explorer ends and starts again", delegate
            {
                WithPill(delegate(Pill pill, FakePillHost host)
                {
                    Thread.Sleep(300);
                    Check(pill.Bounds.IsEmpty, "no bar, no pill");
                    for (int i = 0; i < 3; i++)
                        using (FakeBar.Taskbar())
                        {
                            WaitFor(delegate { return !pill.Bounds.IsEmpty && PillWindow() != IntPtr.Zero && Native.IsWindowVisible(PillWindow()); }, "pill, time " + (i + 1));
                        }
                    WaitFor(delegate { return pill.Bounds.IsEmpty; }, "gone with the bar");
                });
            });
            Test("pill: lies before the tray on a bar like that of Windows 11, and is only a ring on an upright bar", delegate
            {
                Rectangle screen = Native.MainScreen(false);
                int wide = (int)(48 * FakeBar.Scale), upright = (int)(62 * FakeBar.Scale), real = BarMap.Build;
                BarMap.Build = 22631;
                try
                {
                WithPill(delegate(Pill pill, FakePillHost host)
                {
                    using (new FakeBar("FakeExplorer", "Shell_TrayWnd", "Shell_TrayWnd||-1|0|" + (screen.Height - wide) + "|" + screen.Width + "|" + wide,
                        "TrayNotifyWnd||0|" + (screen.Width - 300) + "|0|300|" + wide))
                    {
                        WaitFor(delegate { return !pill.Bounds.IsEmpty; }, "pill");
                        Rectangle place = pill.Bounds;
                        Check(place.Right <= screen.Width - 300 && place.Right > screen.Width - 320 && place.Top >= screen.Height - wide && place.Bottom <= screen.Height, "before the tray: " + place);
                        // A click on the bar brings it to the front.
                        IntPtr tray = Native.FindWindow("Shell_TrayWnd", null);
                        Native.SetWindowPos(tray, Native.Topmost, 0, 0, 0, 0, Native.NoMove | Native.NoSize | Native.NoActivate);
                        WaitFor(delegate
                        {
                            for (IntPtr below = PillWindow(); below != IntPtr.Zero; below = Native.GetWindow(below, 2)) if (below == tray) return true;
                            return false;
                        }, "above the bar again");
                    }
                    WaitFor(delegate { return pill.Bounds.IsEmpty; }, "gone");
                    using (new FakeBar("FakeExplorer", "Shell_TrayWnd", "Shell_TrayWnd||-1|0|0|" + upright + "|" + screen.Height,
                        "TrayNotifyWnd||0|0|" + (screen.Height - 250) + "|" + upright + "|250"))
                    {
                        WaitFor(delegate { return !pill.Bounds.IsEmpty; }, "pill on the upright bar");
                        Rectangle place = pill.Bounds;
                        Check(place.Left >= 0 && place.Right <= upright && place.Bottom <= screen.Height - 250 && place.Bottom > screen.Height - 270, "above the tray: " + place);
                    }
                });
                }
                finally { BarMap.Build = real; }
            });
            Test("pill: moves to the Rusty Files bar and back, next to its island and beside NetSpeedPill", delegate
            {
                using (FakeBar.Taskbar())
                    WithPill(delegate(Pill pill, FakePillHost host)
                    {
                        WaitFor(delegate { return !pill.Bounds.IsEmpty; }, "pill");
                        Rectangle inTaskbar = pill.Bounds;
                        Rectangle screen = Native.MainScreen(false);
                        using (FakeBar.Rusty())
                        {
                            IntPtr island = Native.FindWindow("GPUI::Window", null);
                            Rectangle at = BoxOf(island);
                            WaitFor(delegate { return pill.Bounds.Top >= at.Top && pill.Bounds.Right <= at.Left + 8 && pill.Bounds.Right > at.Left - 20; }, "next to the island");
                            WaitFor(delegate { return Native.GetWindow(island, 2) == PillWindow(); }, "right behind the island");
                            Check(BoxOf(Child("MSTaskSwWClass")).Right > inTaskbar.Left, "the taskbar has its room back");
                            Rectangle alone = pill.Bounds;
                            string other = "NetSpeedPill.Layer|NetSpeedPill|-1|" + (at.Left - 155) + "|" + (at.Top + 4) + "|150|50";
                            using (new FakeBar("OtherPill", "NetSpeedPill.Layer", other))
                            {
                                WaitFor(delegate { return pill.Bounds.Right <= at.Left - 155; }, "makes room for the other pill, but is at " + pill.Bounds);
                                Thread.Sleep(1200);
                                Check(pill.Bounds.Right <= at.Left - 155 && pill.Bounds.Right > at.Left - 180, "stays beside it: " + pill.Bounds);
                            }
                            WaitFor(delegate { return pill.Bounds == alone; }, "takes the place again");
                        }
                        WaitFor(delegate { return pill.Bounds == inTaskbar; }, "back in the taskbar");
                    });
            });
            Test("pill: can be dragged along the Rusty Files bar, stays there, and never lies on something", delegate
            {
                Rectangle screen = Native.MainScreen(false);
                int high = (int)(64 * FakeBar.Scale), top = screen.Height - high, rightIsland = screen.Width - 400;
                using (FakeBar.Rusty("GPUI::Window||-1|0|" + top + "|500|" + high))
                {
                    BarPlace kept = null;
                    Rectangle place = Rectangle.Empty;
                    WithPill(delegate(Pill pill, FakePillHost host)
                    {
                        WaitFor(delegate { return !pill.Bounds.IsEmpty; }, "pill");
                        Check(pill.CanMove, "can be moved here");
                        Rectangle rest = pill.Bounds;
                        DragPill(pill, -300, 40);
                        WaitFor(delegate { return pill.Bounds.Left == rest.Left - 300; }, "300 points to the left, but: " + pill.Bounds + " from " + rest);
                        Same(rest.Top, pill.Bounds.Top, "only left and right");
                        Same("moved", host.All, "a drag is not a click");
                        Check(host.Spot.DockHome >= 0 && host.Spot.TaskbarHome < 0, "the place is kept, for this bar only");
                        kept = new BarPlace { DockHome = host.Spot.DockHome };
                        place = pill.Bounds;
                        Thread.Sleep(1300);
                        Same(place, pill.Bounds, "stays");
                        Same(place, BoxOf(PillWindow()), "where its window really is");
                    });
                    WithPill(kept, delegate(Pill pill, FakePillHost host)
                    {
                        WaitFor(delegate { return !pill.Bounds.IsEmpty; }, "pill");
                        Check(Math.Abs(pill.Bounds.Left - place.Left) <= 1, "the same place after a restart: " + pill.Bounds + " and " + place);
                        DragPill(pill, 200 - pill.Bounds.Left, 0);
                        WaitFor(delegate { return pill.Bounds.Left >= 490 && pill.Bounds.Left < 530; }, "dropped on the left island it lies next to it, but: " + pill.Bounds);
                        WaitFor(delegate { return BoxOf(PillWindow()) == pill.Bounds; }, "it glided there");
                        using (new FakeBar("OtherPill", "NetSpeedPill.Layer", "NetSpeedPill.Layer|NetSpeedPill|-1|800|" + (top + 4) + "|150|50"))
                        {
                            DragPill(pill, 820 - pill.Bounds.Left, 0);
                            WaitFor(delegate { return pill.Bounds.Right <= 800 && pill.Bounds.Right > 780 || pill.Bounds.Left >= 950 && pill.Bounds.Left < 970; }, "beside the other pill, but: " + pill.Bounds);
                        }
                        DragPill(pill, -5000, 0);
                        WaitFor(delegate { return pill.Bounds.Left >= 490 && pill.Bounds.Left < 530; }, "never off the screen, but: " + pill.Bounds);
                        DragPill(pill, 5000, 0);
                        WaitFor(delegate { return pill.Bounds.Right <= rightIsland + 8 && pill.Bounds.Right > rightIsland - 20; }, "back at the right island, but: " + pill.Bounds);
                        pill.ResetPlace();
                        WaitFor(delegate { return !pill.CanReset && host.Spot.DockHome < 0; }, "and follows it again when it is asked to");
                    });
                }
            });
            Test("pill: when locked, a drag does not move it and a click still works, on both bars", delegate
            {
                for (int i = 0; i < 2; i++)
                    using (i == 0 ? FakeBar.Rusty() : FakeBar.Taskbar())
                        WithPill(new BarPlace { DockHome = 60000, TaskbarHome = 60000, Locked = true }, delegate(Pill pill, FakePillHost host)
                        {
                            WaitFor(delegate { return !pill.Bounds.IsEmpty; }, "pill");
                            Rectangle place = pill.Bounds;
                            DragPill(pill, -100, 0);
                            Same(place, pill.Bounds, "locked");
                            Same("", host.All, "neither moved nor clicked");
                            PressPill(PillWindow(), 0x0201);
                            WaitFor(delegate { return host.All == "click"; }, "click");
                            pill.SetLocked(false);
                            WaitFor(delegate { return host.All == "click|moved"; }, "the lock is kept");
                            DragPill(pill, -100, 0);
                            WaitFor(delegate { return pill.Bounds.Left == place.Left - 100; }, "moves once it is unlocked, but: " + pill.Bounds + " from " + place);
                        });
            });
            Test("pill: can be dragged along the Windows taskbar, stays there, and the apps make room once it is locked", delegate
            {
                using (FakeBar.Taskbar())
                {
                    BarPlace kept = null;
                    Rectangle place = Rectangle.Empty;
                    WithPill(delegate(Pill pill, FakePillHost host)
                    {
                        WaitFor(delegate { return !pill.Bounds.IsEmpty; }, "pill");
                        Check(pill.CanMove && !pill.CanReset, "can be moved, and was not yet");
                        Rectangle rest = pill.Bounds;
                        DragPill(pill, -200, 0);
                        WaitFor(delegate { return pill.Bounds.Left == rest.Left - 200; }, "200 points to the left, but: " + pill.Bounds + " from " + rest);
                        place = pill.Bounds;
                        Thread.Sleep(1300);
                        Same(place, pill.Bounds, "stays");
                        Same(place, BoxOf(PillWindow()), "where its window really is");
                        // loose, it may lie over the empty end of the list of apps; locked, the list ends before it
                        pill.SetLocked(true);
                        WaitFor(delegate { return BoxOf(Child("MSTaskSwWClass")).Right <= place.Left; }, "the apps end before it");
                        Same(place, pill.Bounds, "locking does not move it");
                        kept = new BarPlace { TaskbarHome = host.Spot.TaskbarHome };
                    });
                    WithPill(kept, delegate(Pill pill, FakePillHost host)
                    {
                        WaitFor(delegate { return !pill.Bounds.IsEmpty; }, "pill");
                        Check(Math.Abs(pill.Bounds.Left - place.Left) <= 1, "the same place after a restart: " + pill.Bounds + " and " + place);
                    });
                }
            });
            Test("pill: takes the new size when the scaling of the screen changes, on the Rusty Files bar", delegate
            {
                Func<IntPtr, uint> real = PillBar.DpiOfWindow;
                uint dpi = 120; // a laptop screen at 125%
                PillBar.DpiOfWindow = delegate { return dpi; };
                try
                {
                    using (FakeBar.Rusty())
                        WithPill(delegate(Pill pill, FakePillHost host)
                        {
                            IntPtr island = Native.FindWindow("GPUI::Window", null);
                            foreach (uint next in new uint[] { 120, 96, 144 }) // then a bigger screen at 100%, then one at 150%
                            {
                                dpi = next;
                                float scale = next / 96f;
                                int height = (int)Math.Round(43.2f * scale), width;
                                using (PillPainter painter = new PillPainter(scale, height, false, true)) width = painter.Width;
                                WaitFor(delegate { return pill.Bounds.Size == new Size(width, height); }, width + " x " + height + " at " + next + ", but: " + pill.Bounds);
                                WaitFor(delegate { return BoxOf(PillWindow()) == pill.Bounds; }, "its window too");
                                Check(pill.Bounds.Right <= BoxOf(island).Left + 12, "still beside the island: " + pill.Bounds);
                            }
                        });
                }
                finally { PillBar.DpiOfWindow = real; }
            });
            Test("pill: knows glass from solid on the Rusty Files bar", delegate
            {
                using (FakeBar.Rusty())
                {
                    RustyBar bar = RustyBar.Find();
                    Check(bar != null && bar.IsThere, "found");
                    Check(bar.ReadLook().A < 255, "glass");
                    using (new FakeBar("Strip", "rustyfiles.DockBackdropLayered", "rustyfiles.DockBackdropLayered||-1|0|900|100|50"))
                    {
                        bar.ReadLook();
                        Thread.Sleep(1700);
                        Same(255, (int)bar.ReadLook().A, "solid while its dark strip is there");
                    }
                    Check(bar.ReadLook().A < 255, "glass again");
                }
            });
            Test("pill: shows what happens, with a percentage, and what arrived until the window was opened", delegate
            {
                using (FakeBar.Taskbar())
                    WithPill(delegate(Pill pill, FakePillHost host)
                    {
                        Action<string> shows = delegate(string words) { WaitFor(delegate { return pill.Words == words; }, words + ", but it is " + pill.Words); };
                        pill.ShowConnection("Connecting..."); shows("Phone Wait...");
                        pill.ShowConnection(Receiver.Connected); shows("Phone Ready");
                        pill.ShowConnection("No connection. Trying again..."); shows("Phone Offline");
                        pill.ShowConnection(Receiver.Connected);
                        pill.ShowSending(-1); shows("Phone Sending");
                        pill.ShowSending(0.426); shows("Phone 42%");
                        pill.ShowSending(1); shows("Phone 99%");
                        pill.ShowSent(true); shows("Phone Sent");
                        Thread.Sleep(3000);
                        shows("Phone Ready");
                        pill.ShowSending(-1);
                        pill.ShowSent(false); shows("Phone Failed");
                        pill.ShowNews("12 new"); shows("Phone 12 new");
                        pill.ShowNews("Photo"); shows("Photo Ctrl+V");
                        pill.ShowSending(0.1); shows("Phone 10%"); // meanwhile something is sent
                        pill.ShowSent(true); shows("Phone Sent");
                        pill.Seen(); shows("Phone Ready");
                    });
            });
            Test("pill: a click, a right click and a drop reach the program, and a problem there does not end it", delegate
            {
                using (FakeBar.Taskbar())
                    WithPill(delegate(Pill pill, FakePillHost host)
                    {
                        WaitFor(delegate { return !pill.Bounds.IsEmpty; }, "pill");
                        IntPtr window = PillWindow();
                        PressPill(window, 0x0201);
                        WaitFor(delegate { return host.All == "click"; }, "click");
                        PressPill(window, 0x0204);
                        WaitFor(delegate { return host.All == "click|menu"; }, "right click");
                        IntPtr tray = Native.FindWindow("Shell_TrayWnd", null);
                        Thread.Sleep(300);
                        Check(GetProp(tray, "Tests.BarMenu") == IntPtr.Zero, "the taskbar does not open its own menu too");
                        PostMessage(Child("TrayNotifyWnd"), 0x007B, IntPtr.Zero, IntPtr.Zero);
                        WaitFor(delegate { return GetProp(tray, "Tests.BarMenu") != IntPtr.Zero; }, "the pretend taskbar would have noticed");
                        string file = Path.Combine(NewFolder(), Arabic + ".txt");
                        File.WriteAllText(file, "x");
                        DataObject data = new DataObject(DataFormats.FileDrop, new string[] { file });
                        Control control = Control.FromHandle(window);
                        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                        DragEventArgs drag = new DragEventArgs(data, 0, 0, 0, DragDropEffects.Copy | DragDropEffects.Move, DragDropEffects.None);
                        control.Invoke((MethodInvoker)delegate { typeof(Control).GetMethod("OnDragEnter", Hidden).Invoke(control, new object[] { drag }); });
                        Same(DragDropEffects.Copy, drag.Effect, "the file is copied, never moved");
                        WaitFor(delegate { return pill.Words == "Drop to send"; }, "says that it takes it");
                        control.Invoke((MethodInvoker)delegate { typeof(Control).GetMethod("OnDragDrop", Hidden).Invoke(control, new object[] { drag }); });
                        WaitFor(delegate { return host.Dropped != null; }, "drop");
                        Same(file, string.Join("|", host.Dropped.Files), "dropped file");
                        DragEventArgs strange = new DragEventArgs(new DataObject("something else", "x"), 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None);
                        control.Invoke((MethodInvoker)delegate { typeof(Control).GetMethod("OnDragEnter", Hidden).Invoke(control, new object[] { strange }); });
                        Same(DragDropEffects.None, strange.Effect, "refuses what cannot be sent");

                        host.Breaks = true;
                        for (int i = 0; i < 3; i++) PressPill(window, 0x0201);
                        WaitFor(delegate { return host.All.EndsWith("click|click|click"); }, "clicks after a problem");
                        pill.ShowNews("Text");
                        WaitFor(delegate { return pill.Words == "Text Ctrl+V"; }, "still works");
                    });
            });
            Test("endurance: hundreds of changes of the pill leave nothing behind, and it rests without using the processor", delegate
            {
                using (FakeBar.Taskbar())
                    WithPill(delegate(Pill pill, FakePillHost host)
                    {
                        WaitFor(delegate { return !pill.Bounds.IsEmpty; }, "pill");
                        Action<int> play = delegate(int rounds)
                        {
                            for (int i = 0; i < rounds; i++)
                            {
                                pill.ShowSending(i % 100 / 100.0);
                                pill.ShowSent(i % 3 != 0);
                                pill.ShowNews(i % 2 == 0 ? "Text" : "Photo");
                                if (i % 40 == 0)
                                    using (FakeBar.Rusty()) Thread.Sleep(250);
                                Thread.Sleep(15);
                            }
                            pill.Seen();
                            pill.ShowConnection(Receiver.Connected);
                            Thread.Sleep(1500);
                        };
                        play(80);
                        string before = Resources();
                        int drawing = GetGuiResources(Process.GetCurrentProcess().Handle, 0), windows = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
                        play(400);
                        log.WriteLine("      before: " + before);
                        log.WriteLine("      after:  " + Resources());
                        Check(GetGuiResources(Process.GetCurrentProcess().Handle, 0) <= drawing + 5 && GetGuiResources(Process.GetCurrentProcess().Handle, 1) <= windows + 5, "nothing is left behind");
                        Process self = Process.GetCurrentProcess();
                        TimeSpan start = self.TotalProcessorTime;
                        Thread.Sleep(5000);
                        self.Refresh();
                        double used = (self.TotalProcessorTime - start).TotalMilliseconds;
                        log.WriteLine("      processor time in 5 s of rest: " + used + " ms");
                        Check(used < 100, "rests: " + used + " ms");
                    });
            });
            Test("whole program: an icon by the clock only while there is no pill", delegate
            {
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    environment.HasPill = true;
                    new Launches(environment);
                    new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me).Save();
                    FakeBar bar = FakeBar.Taskbar();
                    try
                    {
                        using (TestTray app = new TestTray(environment, Settings.Load(environment.SettingsFile)))
                        {
                            NotifyIcon icon = (NotifyIcon)typeof(TrayApp).GetField("icon", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(app);
                            app.Start();
                            Check(!icon.Visible, "none at the start");
                            Alongside(delegate { Application.Run(app); }, delegate
                            {
                                Native.SetThreadDpiAwarenessContext(new IntPtr(-4));
                                WaitFor(delegate { return PillWindow() != IntPtr.Zero && PillWords(app) == "Phone Ready"; }, "ready");
                                Check(!icon.Visible, "none while the pill is on the taskbar");
                                OnWindow(delegate { Choose(app, "Show on the taskbar"); });
                                WaitFor(delegate { return icon.Visible; }, "one while the pill is switched off");
                                OnWindow(delegate { Choose(app, "Show on the taskbar"); });
                                WaitFor(delegate { return !icon.Visible; }, "none when it is back");
                                WaitFor(delegate { return !PillOf(app).Bounds.IsEmpty; }, "the pill");
                                bar.Dispose();
                                bar = null;
                                WaitFor(delegate { return icon.Visible; }, "one when the taskbar is gone");
                                bar = FakeBar.Taskbar();
                                WaitFor(delegate { return !icon.Visible; }, "none when it has come back");
                                OnWindow(delegate { app.Notify(new Report("Test", "A notice needs an icon", true)); });
                                Check(icon.Visible, "one together with a notice");
                                OnWindow(delegate { typeof(NotifyIcon).GetMethod("OnBalloonTipClosed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(icon, null); });
                                Check(!icon.Visible, "and none when the notice is gone");
                            });
                        }
                    }
                    finally { if (bar != null) bar.Dispose(); }
                }
            });
            Test("whole program: the place of the pill and its lock are remembered", delegate
            {
                using (FakeBar.Rusty())
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    environment.HasPill = true;
                    new Launches(environment);
                    new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me).Save();
                    Rectangle place = Rectangle.Empty;
                    foreach (bool second in new bool[] { false, true })
                        using (TestTray app = new TestTray(environment, Settings.Load(environment.SettingsFile)))
                        {
                            app.Start();
                            Alongside(delegate { Application.Run(app); }, delegate
                            {
                                Native.SetThreadDpiAwarenessContext(new IntPtr(-4));
                                WaitFor(delegate { return !PillOf(app).Bounds.IsEmpty; }, "pill");
                                Line line = null;
                                OnWindow(delegate { line = MenuLine(app, "Lock position"); });
                                Check(line != null, "in the menu on this bar");
                                Same((bool?)second, line.On, "locked");
                                if (second)
                                {
                                    Check(Math.Abs(PillOf(app).Bounds.Left - place.Left) <= 1, "the same place: " + PillOf(app).Bounds + " and " + place);
                                    DragPill(PillOf(app), -100, 0);
                                    Check(Math.Abs(PillOf(app).Bounds.Left - place.Left) <= 1, "still locked");
                                    return;
                                }
                                DragPill(PillOf(app), -250, 0);
                                place = PillOf(app).Bounds;
                                OnWindow(delegate { line.Run(); });
                                // while Windows swaps the file there is none for an instant; the program itself reads it only at its start
                                WaitFor(delegate { Settings saved = Settings.Load(environment.SettingsFile); return saved != null && saved.GetOption("pillLocked", 0) == 1; }, "saved");
                            });
                        }
                }
            });
            Test("whole program: the pill shows a received text, opens the window above it, and stays off when switched off", delegate
            {
                using (FakeBar.Taskbar())
                using (FakeTelegram fake = new FakeTelegram())
                {
                    AppEnvironment environment = TestEnvironment(fake);
                    environment.HasPill = true;
                    new Launches(environment);
                    new Settings(environment.SettingsFile, FakeTelegram.Token, FakeTelegram.Me).Save();
                    foreach (bool second in new bool[] { false, true })
                        using (TestTray app = new TestTray(environment, Settings.Load(environment.SettingsFile)))
                        {
                            app.Start();
                            Alongside(delegate { Application.Run(app); }, delegate
                            {
                                Native.SetThreadDpiAwarenessContext(new IntPtr(-4));
                                WaitFor(delegate { return fake.Polls > 0; }, "running program");
                                if (second)
                                {
                                    Thread.Sleep(1200);
                                    Check(PillWindow() == IntPtr.Zero, "still off after a restart");
                                    OnWindow(delegate { Choose(app, "Show on the taskbar"); });
                                    WaitFor(delegate { return PillWindow() != IntPtr.Zero; }, "on again");
                                    fake.RateLimitNext = 1; // the upload now waits for 3 seconds
                                    OnWindow(delegate { app.SendFiles(new string[] { environment.ExeFile }); });
                                    WaitFor(delegate { return fake.RateLimitNext == 0; }, "sending");
                                    OnWindow(delegate { Choose(app, "Show on the taskbar"); });
                                    OnWindow(delegate { Choose(app, "Show on the taskbar"); });
                                    WaitFor(delegate { return PillWords(app) == "Phone Sent"; }, "the end of the transfer on the new pill, but: " + PillWords(app));
                                    return;
                                }
                                WaitFor(delegate { return PillWindow() != IntPtr.Zero && PillWords(app) == "Phone Ready"; }, "ready");
                                fake.AddText(FakeTelegram.Me, "for the pill");
                                WaitFor(delegate { return PillWords(app) == "Text Ctrl+V"; }, "news");
                                PressPill(PillWindow(), 0x0201);
                                WaitFor(delegate { return OpenWindow() != null; }, "window by a click on the pill");
                                WaitFor(delegate { return PillWords(app) == "Phone Ready"; }, "seen");
                                PressPill(PillWindow(), 0x0201);
                                WaitFor(delegate { return OpenWindow() == null; }, "closed by a second click");
                                OnWindow(delegate { app.SendFiles(new string[] { environment.ExeFile }); });
                                WaitFor(delegate { return PillWords(app) == "Phone Sent"; }, "sent");
                                OnWindow(delegate { Choose(app, "Show on the taskbar"); });
                                WaitFor(delegate { return PillWindow() == IntPtr.Zero; }, "switched off");
                            });
                        }
                    Check(!File.Exists(environment.ErrorFile), "no unexpected problem");
                }
            });
        }

        private static Pill PillOf(TrayApp app)
        {
            return (Pill)typeof(TrayApp).GetField("pill", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(app);
        }

        private static string PillWords(TrayApp app)
        {
            Pill pill = PillOf(app);
            return pill == null ? "" : pill.Words;
        }

        // ------------------------------------------------ Private desktop

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct StartupInfo
        {
            public int Size; public string Reserved; public string Desktop; public string Title;
            public int X, Y, XSize, YSize, XChars, YChars, Fill, Flags; public short Show, Reserved2;
            public IntPtr Reserved3, Input, Output, Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInfo { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowStation(string name, int flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetProcessWindowStation(IntPtr station);
        [DllImport("user32.dll")]
        private static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder text, int size, out int needed);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcess(string app, StringBuilder command, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr environment, string folder, ref StartupInfo startup, out ProcessInfo info);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr process, out int code);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr process, uint code);

        // Starts one process for each group. Each has its own desktop, so that it finds only its own windows.
        private static int RunOnPrivateDesktops()
        {
            IntPtr original = GetProcessWindowStation();
            IntPtr station = CreateWindowStation(null, 0, 0x000F037F, IntPtr.Zero);
            if (station == IntPtr.Zero || !SetProcessWindowStation(station)) throw new Exception("No private window station");
            foreach (string name in Groups)
                if (CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x000F01FF, IntPtr.Zero) == IntPtr.Zero) throw new Exception("No private desktop");
            StringBuilder stationName = new StringBuilder(256);
            int needed;
            if (!GetUserObjectInformation(station, 2, stationName, 512, out needed)) throw new Exception("No station name");
            SetProcessWindowStation(original);

            ProcessInfo[] processes = new ProcessInfo[Groups.Length];
            for (int i = 0; i < Groups.Length; i++)
            {
                StartupInfo startup = new StartupInfo();
                startup.Size = Marshal.SizeOf(typeof(StartupInfo));
                startup.Desktop = stationName + "\\" + Groups[i];
                string command = "\"" + Application.ExecutablePath + "\" --inside " + Groups[i] + (only == null ? "" : " \"" + only + "\"");
                if (!CreateProcess(null, new StringBuilder(command), IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, null, ref startup, out processes[i]))
                    throw new Exception("Could not start the tests: " + Marshal.GetLastWin32Error());
            }

            int result = 0;
            DateTime end = DateTime.UtcNow.AddMinutes(3);
            for (int i = 0; i < Groups.Length; i++)
            {
                int code;
                double left = Math.Max(0, (end - DateTime.UtcNow).TotalMilliseconds);
                if (WaitForSingleObject(processes[i].Process, (uint)left) != 0)
                {
                    TerminateProcess(processes[i].Process, 99);
                    WaitForSingleObject(processes[i].Process, 10000);
                    Console.WriteLine("FAIL  the group \"" + Groups[i] + "\" did not finish within 3 minutes");
                }
                GetExitCodeProcess(processes[i].Process, out code);
                if (code != 0) result = code;
                if (File.Exists(LogFile(Groups[i]))) Console.WriteLine(File.ReadAllText(LogFile(Groups[i])));
                else if (code == 0) result = 98; // a group without results is a failure
            }
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree("Software\\PhoneSendTests", false);
            return result;
        }

        private static string LogFile(string name) { return Path.Combine(Root, "results-" + name + ".txt"); }

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static int Main(string[] args)
        {
            SetProcessDPIAware(); // as the program does
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException); // no window that waits for a click
            AppDomain.CurrentDomain.UnhandledException += delegate(object source, UnhandledExceptionEventArgs e) 
            {
                if (log == null) Console.WriteLine(e.ExceptionObject);
                else lock (log) { log.WriteLine("CRASH " + e.ExceptionObject); log.Flush(); }
                Environment.Exit(97);
            };
            Root = Path.GetDirectoryName(Application.ExecutablePath);
            if (args.Length == 2 && args[0] == "--render")
            {
                RenderSetup(args[1]);
                return 0;
            }
            if (args.Length == 2 && args[0].StartsWith("--demo"))
            {
                Demo(args[1], args[0] == "--demo-window");
                return 0;
            }
            // Without arguments everything. "--only <group> [start of the name]" is for work on one part.
            if (args.Length > 1 && args[0] == "--only")
            {
                Groups = new string[] { args[1] };
                if (args.Length > 2) only = args[2];
            }
            if (args.Length == 0 || args[0] == "--only")
            {
                int code = RunOnPrivateDesktops();
                Console.WriteLine(code == 0 ? (args.Length == 0 ? "ALL TESTS PASSED" : "THESE TESTS PASSED") : "TESTS FAILED (exit code " + code + ")");
                return code;
            }
            group = args[1];
            if (args.Length > 2) only = args[2];
            using (log = new StreamWriter(LogFile(group), false, new UTF8Encoding(false)))
            {
                RunAll();
                log.WriteLine(group + ": " + passed + " passed, " + failed + " failed");
            }
            return failed == 0 && passed > 0 ? 0 : 1;
        }

        private static void RunAll()
        {
            TelegramTests();
            SenderTests();
            ReceiverTests();
            SetupTests();
            ProgramTests();
            SafetyTests();
            PillTests();
        }
    }
}
