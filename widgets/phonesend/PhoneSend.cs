// PhoneSend: moves text, images and files between this PC and a phone through your own Telegram bot.
// C# 5 only: this file is built with the compiler included in Windows.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using IDataObject = System.Windows.Forms.IDataObject;

[assembly: AssemblyTitle("PhoneSend")]
[assembly: AssemblyProduct("PhoneSend")]
[assembly: AssemblyDescription("Moves text, images and files between this PC and your phone through your own Telegram bot")]
[assembly: AssemblyVersion("2.5.1.0")]
// Without this line the program would use SSL3/TLS 1.0 and could not connect to Telegram.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: InternalsVisibleTo("PhoneSendTests")]

namespace PhoneSend
{
    // --------------------------------------------------------------- Problems

    // Unexpected problems end up in a file next to the settings, without the token, and PhoneSend goes on.
    internal static class ErrorLog
    {
        private const long Largest = 200 * 1024;
        private static readonly object Gate = new object();
        private static volatile string file;

        public static event Action Written; // can come from any thread

        public static void Use(string path) { file = path; }

        public static void Write(Exception problem)
        {
            string text = "----- " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + ", version "
                + Assembly.GetExecutingAssembly().GetName().Version + "\r\n" + Clean(problem.ToString()) + "\r\n\r\n";
            lock (Gate)
            {
                try
                {
                    if (file != null)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(file));
                        if (File.Exists(file) && new FileInfo(file).Length > Largest) File.Delete(file);
                        File.AppendAllText(file, text);
                    }
                }
                catch (IOException e) { Debug.WriteLine(e.Message); } // a log that cannot be written must not cause a problem itself
                catch (UnauthorizedAccessException e) { Debug.WriteLine(e.Message); }
            }
            Action written = Written;
            if (written != null) written();
        }

        // Telegram's addresses contain the token.
        public static string Clean(string text)
        {
            return Regex.Replace(text, "[0-9]{6,}(:|%3[Aa])[A-Za-z0-9_-]{30,}", "(token)");
        }

        // Windows Forms asks each thread with windows separately.
        public static void WatchThisThread() { Application.ThreadException += OnThreadProblem; }
        public static void LeaveThisThread() { Application.ThreadException -= OnThreadProblem; }

        private static void OnThreadProblem(object source, ThreadExceptionEventArgs e) { Write(e.Exception); }
    }

    // ---------------------------------------------------------------- Telegram

    internal static class Json
    {
        private static JavaScriptSerializer NewSerializer()
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 64 * 1024 * 1024;
            return serializer;
        }

        public static string Write(object value)
        {
            return NewSerializer().Serialize(value);
        }

        public static object Parse(string text)
        {
            // Telegram writes "/" as "\/", and the serializer would turn a text that starts with
            // "\/Date(" into a date. Writing the slash plainly keeps it a text.
            return NewSerializer().DeserializeObject(text.Replace("\"\\/Date(", "\"/Date("));
        }

        public static object Get(object source, string name)
        {
            IDictionary<string, object> map = source as IDictionary<string, object>;
            object value;
            return map != null && map.TryGetValue(name, out value) ? value : null;
        }

        public static string GetText(object source, string name)
        {
            return Get(source, name) as string;
        }

        public static long GetNumber(object source, string name)
        {
            object value = Get(source, name);
            return value is int || value is long || value is decimal
                ? Convert.ToInt64(value, CultureInfo.InvariantCulture)
                : 0;
        }

        public static IList GetList(object source, string name)
        {
            return Get(source, name) as IList ?? new object[0];
        }
    }

    internal enum TelegramError
    {
        Network,
        ServerProblem,
        RateLimited,
        BadToken,
        Conflict,
        TooBig,
        Rejected
    }

    // The message never contains the request address, because the address contains the token.
    internal sealed class TelegramException : Exception
    {
        public readonly TelegramError Error;
        public readonly int RetryAfterSeconds;

        public TelegramException(TelegramError error, string message, int retryAfterSeconds)
            : base(message)
        {
            Error = error;
            RetryAfterSeconds = retryAfterSeconds;
        }

        public bool IsTemporary
        {
            get
            {
                return Error == TelegramError.Network || Error == TelegramError.ServerProblem
                    || Error == TelegramError.RateLimited;
            }
        }

        public string Friendly
        {
            get
            {
                switch (Error)
                {
                    case TelegramError.Network: return "Cannot reach Telegram. Check the internet, and that your antivirus or firewall does not block PhoneSend.";
                    case TelegramError.ServerProblem: return "Telegram has a problem right now. Try again in a minute.";
                    case TelegramError.RateLimited: return "Too many messages. Telegram asks to wait " + RetryAfterSeconds + " seconds.";
                    case TelegramError.BadToken: return "Telegram does not accept the bot token.";
                    case TelegramError.Conflict: return "This bot is already used by another PC or service. Each PC needs its own bot.";
                    case TelegramError.TooBig: return "The file is too big for Telegram bots.";
                    default: return "Telegram refused it: " + Message;
                }
            }
        }
    }

    // A problem with a file on this PC, as opposed to a problem with Telegram.
    internal sealed class LocalFileException : Exception
    {
        public LocalFileException(string message, Exception inner) : base(message, inner) { }
    }

    internal sealed class TelegramClient
    {
        public const string RealServer = "https://api.telegram.org";
        public const long MaxUpload = 50L * 1024 * 1024;
        public const long MaxDownload = 20L * 1024 * 1024;
        private const int CallTimeout = 30000;
        private const int TransferTimeout = 120000;

        private readonly string server;
        private readonly string token;
        private volatile HttpWebRequest poll;
        private volatile bool closed;

        public Action<double> Progress; // told how much of an upload is done, from 0 to 1

        static TelegramClient()
        {
            ServicePointManager.DefaultConnectionLimit = 10;
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.MaxServicePointIdleTime = 20000;
        }

        public TelegramClient(string server, string token)
        {
            this.server = server;
            this.token = token;
        }

        public object Call(string method, Dictionary<string, object> arguments)
        {
            return Post(method, arguments, CallTimeout, false);
        }

        // Waits up to waitSeconds for new messages. An offset above 0 tells Telegram that everything
        // before it was handled.
        public IList GetUpdates(long offset, int waitSeconds)
        {
            Dictionary<string, object> arguments = new Dictionary<string, object>();
            if (offset > 0) arguments["offset"] = offset;
            arguments["timeout"] = waitSeconds;
            arguments["allowed_updates"] = new string[] { "message" };
            IList updates = Post("getUpdates", arguments, waitSeconds * 1000 + 15000, true) as IList;
            if (updates == null) throw UnexpectedAnswer();
            return updates;
        }

        // Ends a waiting GetUpdates at once, so that it can reconnect.
        public void AbortPoll()
        {
            HttpWebRequest current = poll;
            if (current != null) current.Abort();
        }

        public void Close()
        {
            closed = true;
            AbortPoll();
        }

        private object Post(string method, Dictionary<string, object> arguments, int timeout, bool isPoll)
        {
            byte[] body = Encoding.UTF8.GetBytes(Json.Write(arguments));
            HttpWebRequest request = NewRequest("/bot" + token + "/" + method, timeout);
            request.Method = "POST";
            request.ContentType = "application/json; charset=utf-8";
            request.ContentLength = body.Length;
            if (isPoll) poll = request;
            try
            {
                if (closed) throw new TelegramException(TelegramError.Network, "Closed.", 0);
                using (Stream stream = request.GetRequestStream()) stream.Write(body, 0, body.Length);
                return ReadAnswer(request);
            }
            catch (WebException e) { throw Translate(e); }
            catch (IOException) { throw ConnectionLost(); }
            finally { if (isPoll) poll = null; }
        }

        public object Upload(string method, Dictionary<string, string> fields, string fileField,
            string fileName, Stream content, long length)
        {
            string boundary = "PhoneSend" + Guid.NewGuid().ToString("N");
            StringBuilder start = new StringBuilder();
            foreach (KeyValuePair<string, string> field in fields)
            {
                start.Append("--").Append(boundary).Append("\r\nContent-Disposition: form-data; name=\"")
                    .Append(field.Key).Append("\"\r\n\r\n").Append(field.Value).Append("\r\n");
            }
            start.Append("--").Append(boundary).Append("\r\nContent-Disposition: form-data; name=\"")
                .Append(fileField).Append("\"; filename=\"").Append(fileName.Replace("\"", "_"))
                .Append("\"\r\nContent-Type: application/octet-stream\r\n\r\n");
            byte[] head = Encoding.UTF8.GetBytes(start.ToString());
            byte[] tail = Encoding.UTF8.GetBytes("\r\n--" + boundary + "--\r\n");

            HttpWebRequest request = NewRequest("/bot" + token + "/" + method, TransferTimeout);
            request.Method = "POST";
            request.ContentType = "multipart/form-data; boundary=" + boundary;
            request.AllowWriteStreamBuffering = false;
            request.ContentLength = head.Length + length + tail.Length;
            try
            {
                // Not in a "using": closing an incomplete upload throws, which would hide the real problem.
                Stream stream = request.GetRequestStream();
                stream.Write(head, 0, head.Length);
                CopyExactly(content, stream, length);
                stream.Write(tail, 0, tail.Length);
                stream.Close();
                return ReadAnswer(request);
            }
            catch (LocalFileException)
            {
                request.Abort();
                throw;
            }
            catch (WebException e) { throw Translate(e); }
            catch (IOException) { throw ConnectionLost(); }
        }

        private void CopyExactly(Stream source, Stream target, long length)
        {
            byte[] buffer = new byte[81920];
            long whole = length;
            while (length > 0)
            {
                int count;
                try { count = source.Read(buffer, 0, (int)Math.Min(buffer.Length, length)); }
                catch (IOException e) { throw new LocalFileException("The file could not be read.", e); }
                if (count == 0) throw new LocalFileException("The file changed while it was being sent.", null);
                target.Write(buffer, 0, count);
                length -= count;
                if (Progress != null) Progress(1 - (double)length / whole);
            }
        }

        // Returns the server-side path of a received file.
        public string GetFilePath(string fileId)
        {
            Dictionary<string, object> arguments = new Dictionary<string, object>();
            arguments["file_id"] = fileId;
            string path = Json.GetText(Call("getFile", arguments), "file_path");
            if (string.IsNullOrEmpty(path)) throw UnexpectedAnswer();
            return path;
        }

        public void Download(string filePath, Stream target)
        {
            string[] parts = filePath.Split('/');
            for (int i = 0; i < parts.Length; i++) parts[i] = Uri.EscapeDataString(parts[i]);
            HttpWebRequest request = NewRequest("/file/bot" + token + "/" + string.Join("/", parts), CallTimeout);
            try
            {
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                using (Stream stream = response.GetResponseStream())
                {
                    if (response.StatusCode != HttpStatusCode.OK) throw UnexpectedAnswer();
                    byte[] buffer = new byte[81920];
                    long total = 0;
                    int count;
                    while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        try { target.Write(buffer, 0, count); }
                        catch (IOException e) { throw new LocalFileException("The file could not be saved. Is the disk full?", e); }
                        total += count;
                    }
                    // A connection that breaks early can look like a normal end.
                    if (response.ContentLength >= 0 && total != response.ContentLength) throw ConnectionLost();
                }
            }
            catch (WebException e)
            {
                TelegramException error = Translate(e);
                if (error.Error == TelegramError.BadToken)
                    error = new TelegramException(TelegramError.Rejected, "The file is no longer available.", 0);
                throw error;
            }
            catch (IOException) { throw ConnectionLost(); }
        }

        private HttpWebRequest NewRequest(string path, int timeout)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(server + path);
            request.Timeout = timeout;
            request.ReadWriteTimeout = timeout;
            request.AllowAutoRedirect = false; // never hand the token to another address
            return request;
        }

        private static object ReadAnswer(HttpWebRequest request)
        {
            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                return ReadResult(response);
        }

        private static object ReadResult(HttpWebResponse response)
        {
            object answer;
            try
            {
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    answer = Json.Parse(reader.ReadToEnd());
            }
            catch (ArgumentException) { answer = null; }
            catch (InvalidOperationException e)
            {
                if (e is WebException) throw;
                answer = null;
            }

            object ok = Json.Get(answer, "ok");
            if (ok is bool && (bool)ok) return Json.Get(answer, "result");

            int code = (int)Json.GetNumber(answer, "error_code");
            if (code == 0) code = (int)response.StatusCode;
            string description = Json.GetText(answer, "description");
            // Not an answer from Telegram, for example the login page of a hotel network.
            if (description == null && code < 500 && code != 413) throw UnexpectedAnswer();
            if (description == null) description = "Error " + code;
            int wait = (int)Json.GetNumber(Json.Get(answer, "parameters"), "retry_after");
            throw new TelegramException(Classify(code, description), description, wait);
        }

        private static TelegramError Classify(int code, string description)
        {
            if (code == 401 || code == 404) return TelegramError.BadToken;
            if (code == 409) return TelegramError.Conflict;
            if (code == 429) return TelegramError.RateLimited;
            if (code >= 500) return TelegramError.ServerProblem;
            if (code == 413 || description.IndexOf("too big", StringComparison.OrdinalIgnoreCase) >= 0)
                return TelegramError.TooBig;
            return TelegramError.Rejected;
        }

        private static TelegramException Translate(WebException e)
        {
            HttpWebResponse response = e.Response as HttpWebResponse;
            if (response == null) return ConnectionLost();
            try
            {
                using (response) ReadResult(response);
            }
            catch (TelegramException error) { return error; }
            catch (WebException) { return ConnectionLost(); }
            catch (IOException) { return ConnectionLost(); }
            return UnexpectedAnswer();
        }

        private static TelegramException ConnectionLost()
        {
            return new TelegramException(TelegramError.Network, "The connection to Telegram was lost.", 0);
        }

        private static TelegramException UnexpectedAnswer()
        {
            return new TelegramException(TelegramError.Network, "The answer did not come from Telegram.", 0);
        }
    }

    internal static class Retry
    {
        private const int Attempts = 4;
        private const int LongestWaitSeconds = 120;

        // Tries again after temporary problems. "pause" waits for a number of milliseconds.
        public static T Run<T>(Func<T> action, Action<int> pause)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { return action(); }
                catch (TelegramException e)
                {
                    if (attempt == Attempts || !e.IsTemporary || e.RetryAfterSeconds > LongestWaitSeconds) throw;
                    pause(e.Error == TelegramError.RateLimited
                        ? Math.Max(1, e.RetryAfterSeconds) * 1000
                        : attempt * 2000);
                }
            }
        }
    }

    // ------------------------------------------------------------ PC to phone

    // One thing to send: files, a text or a picture.
    internal sealed class Outgoing
    {
        public string[] Files;
        public string Text;
        public byte[] Picture; // PNG
        public Action<Report> Done; // gets the report instead of a notification

        public static Outgoing FromFiles(string[] files)
        {
            Outgoing item = new Outgoing();
            item.Files = files;
            return item;
        }

        // Files first, then text, then a picture. Returns null when there is nothing to send.
        public static Outgoing FromData(IDataObject data)
        {
            if (data == null) return null;
            Outgoing item = new Outgoing();

            string[] files = data.GetData(DataFormats.FileDrop, true) as string[];
            if (files != null && files.Length > 0)
            {
                item.Files = files;
                return item;
            }

            string text = data.GetData(DataFormats.UnicodeText, true) as string;
            if (text != null) text = text.Replace("\0", "");
            if (!string.IsNullOrWhiteSpace(text))
            {
                item.Text = text;
                return item;
            }

            item.Picture = ReadPicture(data);
            return item.Picture == null ? null : item;
        }

        private static byte[] ReadPicture(IDataObject data)
        {
            // Browsers and screenshot tools also offer a ready PNG, which keeps transparency.
            MemoryStream png = data.GetData("PNG", false) as MemoryStream;
            if (png != null)
            {
                byte[] bytes = png.ToArray();
                try
                {
                    using (Image.FromStream(new MemoryStream(bytes))) return bytes;
                }
                catch (ArgumentException) { } // not a valid PNG: use the plain bitmap below
            }

            Image image = data.GetData(DataFormats.Bitmap, true) as Image;
            if (image == null) return null;
            using (MemoryStream result = new MemoryStream())
            {
                image.Save(result, ImageFormat.Png);
                return result.ToArray();
            }
        }
    }

    internal static class TextSplitter
    {
        // Cuts at the end of a line if possible, else at a space, else anywhere that does not break a character.
        public static List<string> Split(string text, int limit)
        {
            List<string> parts = new List<string>();
            int start = 0;
            while (start < text.Length)
            {
                int end = text.Length;
                int next = end;
                if (end - start > limit)
                {
                    int earliest = start + limit / 2;
                    int cut = text.LastIndexOf('\n', start + limit, limit - limit / 2);
                    if (cut < 0) cut = text.LastIndexOf(' ', start + limit, limit - limit / 2);
                    if (cut >= 0)
                    {
                        end = cut;
                        next = cut + 1;
                    }
                    else
                    {
                        end = start + limit;
                        while (end > earliest && BreaksCharacter(text, end)) end--;
                        next = end;
                    }
                }
                string part = text.Substring(start, end - start);
                if (!string.IsNullOrWhiteSpace(part)) parts.Add(part); // Telegram refuses blank messages
                start = next;
            }
            return parts;
        }

        private static bool BreaksCharacter(string text, int index)
        {
            if (char.IsLowSurrogate(text[index]) || text[index] == '\u200D' || text[index - 1] == '\u200D') return true;
            UnicodeCategory category = char.GetUnicodeCategory(text, index);
            return category == UnicodeCategory.NonSpacingMark || category == UnicodeCategory.EnclosingMark
                || category == UnicodeCategory.SpacingCombiningMark
                || category == UnicodeCategory.ModifierSymbol && char.IsHighSurrogate(text[index]); // skin tones
        }
    }

    // What to tell the user after a transfer.
    internal sealed class Report
    {
        public readonly string Title;
        public readonly string Text;
        public readonly bool IsProblem;
        public readonly string News; // two words for the pill when something arrived, else null

        public Report(string title, string text, bool isProblem, string news = null)
        {
            News = news;
            Title = title;
            Text = text;
            IsProblem = isProblem;
        }
    }

    internal sealed class Sender
    {
        public const int MaxText = 4096;
        public const int MaxTextParts = 20;
        private const long MaxPhotoBytes = 10L * 1024 * 1024;
        private const int MillisecondsBetweenMessages = 1000;

        private readonly TelegramClient client;
        private readonly long chatId;
        private readonly Action<int> pause;
        private readonly Stopwatch sinceLast = new Stopwatch();
        private int fileNumber, fileCount = 1;

        public Action<double> Progress; // of everything that is sent together, from 0 to 1

        public Sender(TelegramClient client, long chatId, Action<int> pause)
        {
            client.Progress = delegate(double part) { if (Progress != null) Progress((fileNumber + part) / fileCount); };
            this.client = client;
            this.chatId = chatId;
            this.pause = pause;
        }

        // Sends one item and says how it went. Never throws for problems the user can meet.
        public Report Send(Outgoing item)
        {
            if (item == null) return new Report("Nothing to send", "Copy a text, a picture or a file first.", true);
            if (item.Files != null) return SendFiles(item.Files);
            fileNumber = 0;
            fileCount = 1;
            try
            {
                if (item.Text != null) return SendText(item.Text);
                SendPicture(item.Picture);
                return new Report("Sent to phone", "Picture", false);
            }
            catch (TelegramException e) { return new Report("Not sent", e.Friendly, true); }
            catch (LocalFileException e) { return new Report("Not sent", e.Message, true); }
        }

        private Report SendText(string text)
        {
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            List<string> parts = TextSplitter.Split(text, MaxText);
            if (parts.Count > MaxTextParts)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                if (bytes.Length > TelegramClient.MaxUpload)
                    return new Report("Not sent", "The text is too long. Telegram allows up to 50 MB.", true);
                Upload("sendDocument", "document", "text.txt", bytes);
                return new Report("Sent to phone", "Long text, sent as the file text.txt", false);
            }

            for (int i = 0; i < parts.Count; i++)
            {
                try { SendMessage(parts[i], true); }
                catch (TelegramException e)
                {
                    if (i == 0) throw;
                    return new Report("Only part of the text was sent",
                        i + " of " + parts.Count + " messages arrived. " + e.Friendly, true);
                }
            }
            return new Report("Sent to phone", parts.Count == 1 ? "Text" : "Text, in " + parts.Count + " messages", false);
        }

        // Text marked as code is copied with one tap in Telegram.
        public void SendMessage(string text, bool tapToCopy)
        {
            Dictionary<string, object> arguments = new Dictionary<string, object>();
            arguments["chat_id"] = chatId;
            if (tapToCopy)
            {
                arguments["text"] = "<code>" + text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;") + "</code>";
                arguments["parse_mode"] = "HTML";
            }
            else arguments["text"] = text;
            Paced(delegate { return client.Call("sendMessage", arguments); });
        }

        private void SendPicture(byte[] png)
        {
            if (FitsPhotoLimits(png))
            {
                try
                {
                    Upload("sendPhoto", "photo", "picture.png", png);
                    return;
                }
                catch (TelegramException e)
                {
                    if (e.Error != TelegramError.Rejected && e.Error != TelegramError.TooBig) throw;
                    // Telegram did not want it as a photo: send it as a file instead.
                }
            }
            if (png.Length > TelegramClient.MaxUpload)
                throw new LocalFileException("The picture is too big. Telegram allows up to 50 MB.", null);
            Upload("sendDocument", "document", "picture.png", png);
        }

        private static bool FitsPhotoLimits(byte[] png)
        {
            if (png.Length > MaxPhotoBytes) return false;
            using (Image image = Image.FromStream(new MemoryStream(png)))
            {
                int longSide = Math.Max(image.Width, image.Height);
                int shortSide = Math.Min(image.Width, image.Height);
                return longSide + shortSide <= 10000 && longSide <= 20 * shortSide;
            }
        }

        private Report SendFiles(string[] files)
        {
            List<string> sent = new List<string>();
            List<string> problems = new List<string>();
            fileCount = files.Length;
            for (fileNumber = 0; fileNumber < files.Length; fileNumber++)
            {
                string file = files[fileNumber];
                string name = Path.GetFileName(file.TrimEnd('\\'));
                try
                {
                    SendFile(file, name);
                    sent.Add(name);
                }
                catch (LocalFileException e) { problems.Add(name + ": " + e.Message); }
                catch (TelegramException e) { problems.Add(name + ": " + e.Friendly); }
            }
            string sentText = sent.Count == 1 ? sent[0] : sent.Count + " files";
            if (problems.Count == 0) return new Report("Sent to phone", sentText, false);
            string text = string.Join("\n", problems);
            if (sent.Count > 0) text = "Sent: " + sentText + ".\n" + text;
            return new Report(sent.Count == 0 ? "Not sent" : "Some files were not sent", text, true);
        }

        private void SendFile(string file, string name)
        {
            if (Directory.Exists(file)) throw new LocalFileException("Folders cannot be sent. Make a zip file of it first.", null);
            if (!File.Exists(file)) throw new LocalFileException("The file was not found.", null);
            Paced(delegate
            {
                FileStream stream;
                try { stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
                catch (UnauthorizedAccessException e) { throw new LocalFileException("Windows does not allow reading this file.", e); }
                catch (IOException e) { throw new LocalFileException("The file could not be opened. Is another program using it?", e); }
                using (stream)
                {
                    if (stream.Length == 0) throw new LocalFileException("The file is empty.", null);
                    if (stream.Length > TelegramClient.MaxUpload)
                        throw new LocalFileException("The file is too big. Telegram allows up to 50 MB.", null);
                    return client.Upload("sendDocument", UploadFields("sendDocument"), "document", name, stream, stream.Length);
                }
            });
        }

        private void Upload(string method, string field, string name, byte[] bytes)
        {
            Paced(delegate
            {
                return client.Upload(method, UploadFields(method), field, name, new MemoryStream(bytes), bytes.Length);
            });
        }

        private Dictionary<string, string> UploadFields(string method)
        {
            Dictionary<string, string> fields = new Dictionary<string, string>();
            fields["chat_id"] = chatId.ToString(CultureInfo.InvariantCulture);
            // Keeps a file exactly as it is, instead of turning it into a video or animation.
            if (method == "sendDocument") fields["disable_content_type_detection"] = "true";
            return fields;
        }

        // Telegram asks for at most about one message per second in a chat.
        private void Paced(Func<object> action)
        {
            if (sinceLast.IsRunning && sinceLast.ElapsedMilliseconds < MillisecondsBetweenMessages)
                pause(MillisecondsBetweenMessages - (int)sinceLast.ElapsedMilliseconds);
            try { Retry.Run<object>(action, pause); }
            finally { sinceLast.Restart(); }
        }
    }

    // ------------------------------------------------------------ Phone to PC

    // One thing that arrived. Exactly one of Text, PictureFile and File is set.
    internal sealed class Incoming
    {
        public string Text;
        public string PictureFile;
        public string File;
        public string Caption;
    }

    // Must be used on a thread that Windows calls "STA", such as the main thread.
    internal static class ClipboardAccess
    {
        private const int Tries = 10;
        private const int PauseBetweenTries = 100;

        public static Outgoing Read()
        {
            for (int attempt = 1; ; attempt++)
            {
                try { return Outgoing.FromData(Clipboard.GetDataObject()); }
                catch (ExternalException)
                {
                    // Another program is using the clipboard at this moment.
                    if (attempt == Tries) throw;
                    Thread.Sleep(PauseBetweenTries);
                }
            }
        }

        public static void Write(Incoming item)
        {
            DataObject data = new DataObject();
            if (item.Text != null) data.SetText(item.Text.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            else if (item.PictureFile == null || !AddPicture(data, item.PictureFile))
            {
                StringCollection files = new StringCollection();
                files.Add(item.PictureFile ?? item.File);
                data.SetFileDropList(files);
            }
            Clipboard.SetDataObject(data, true, Tries, PauseBetweenTries);
        }

        private static bool AddPicture(DataObject data, string file)
        {
            try
            {
                using (Image image = Image.FromStream(new MemoryStream(File.ReadAllBytes(file))))
                    data.SetImage(new Bitmap(image));
                return true;
            }
            catch (ArgumentException) { return false; } // not a picture Windows can show: offer the file
            catch (IOException) { return false; }
        }
    }

    internal static class FileSaver
    {
        private const string UnfinishedEnding = ".phonesend-part";
        private const int LongestName = 120;

        // Makes a name from the phone safe: no folders, no characters or names that Windows reserves.
        public static string SafeName(string name)
        {
            name = name ?? "";
            name = name.Substring(name.LastIndexOfAny(new char[] { '/', '\\' }) + 1);
            StringBuilder safe = new StringBuilder();
            foreach (char c in name)
            {
                // These invisible characters can make "exe.jpg" out of a program.
                if (c >= '\u202A' && c <= '\u202E' || c >= '\u2066' && c <= '\u2069') continue;
                safe.Append(c < ' ' || c == '\u007F' || Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            }
            name = safe.ToString().Trim().TrimEnd('.', ' ');
            if (name.Length == 0) name = "file";

            string ending = Path.GetExtension(name);
            if (ending.Length > 20) ending = "";
            string stem = name.Substring(0, name.Length - ending.Length);
            if (stem.Length + ending.Length > LongestName)
            {
                int length = LongestName - ending.Length;
                if (char.IsHighSurrogate(stem[length - 1])) length--;
                stem = stem.Substring(0, length).TrimEnd('.', ' ');
            }

            string first = stem.Split('.')[0].Trim().ToUpperInvariant();
            bool reserved = first == "CON" || first == "PRN" || first == "AUX" || first == "NUL"
                || first == "CONIN$" || first == "CONOUT$"
                || first.Length == 4 && (first.StartsWith("COM", StringComparison.Ordinal) || first.StartsWith("LPT", StringComparison.Ordinal))
                    && "0123456789\u00B9\u00B2\u00B3".IndexOf(first[3]) >= 0;
            return (reserved ? "_" : "") + stem + ending;
        }

        // Saves under the given name, or "name (2)" and so on if it exists. Returns the full path.
        public static string Save(string folder, string name, Action<Stream> write)
        {
            string unfinished = Path.Combine(folder, Guid.NewGuid().ToString("N") + UnfinishedEnding);
            try
            {
                Directory.CreateDirectory(folder);
                using (FileStream stream = new FileStream(unfinished, FileMode.CreateNew)) write(stream);
                return MoveToFreeName(unfinished, folder, SafeName(name));
            }
            catch (UnauthorizedAccessException e)
            {
                throw new LocalFileException("Windows does not allow saving in " + folder + ".", e);
            }
            catch (IOException e)
            {
                throw new LocalFileException("The file could not be saved. Is the disk full?", e);
            }
            finally { TryDelete(unfinished); }
        }

        private static string MoveToFreeName(string source, string folder, string name)
        {
            string ending = Path.GetExtension(name);
            string stem = name.Substring(0, name.Length - ending.Length);
            for (int number = 1; ; number++)
            {
                string target = Path.Combine(folder, number == 1 ? name : stem + " (" + number + ")" + ending);
                if (File.Exists(target) || Directory.Exists(target)) continue;
                try
                {
                    File.Move(source, target); // never replaces an existing file
                    return target;
                }
                catch (IOException)
                {
                    if (!File.Exists(target)) throw; // else the name was taken just now: try the next one
                }
            }
        }

        // Removes what an interrupted download may have left behind.
        public static void DeleteUnfinished(string folder)
        {
            string[] files;
            try
            {
                if (!Directory.Exists(folder)) return;
                files = Directory.GetFiles(folder, "*" + UnfinishedEnding);
            }
            catch (IOException) { return; } // saving the next file will report a folder that does not work
            catch (UnauthorizedAccessException) { return; }
            foreach (string file in files) TryDelete(file);
        }

        private static void TryDelete(string file)
        {
            try { File.Delete(file); }
            catch (IOException) { } // only a leftover: DeleteUnfinished removes it at the next start
            catch (UnauthorizedAccessException) { }
        }
    }

    // A file that only this Windows account on this PC can read.
    internal static class EncryptedFile
    {
        // Returns null when there is no file, or when it is damaged or from another account.
        public static object Read(string file)
        {
            byte[] encrypted;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    encrypted = File.ReadAllBytes(file);
                    break;
                }
                catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
                catch (IOException)
                {
                    // For example a virus scanner is reading the file at this moment.
                    if (attempt == 10) throw;
                    Thread.Sleep(200);
                }
            }
            try { return Json.Parse(Encoding.UTF8.GetString(ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser))); }
            catch (CryptographicException) { return null; }
            catch (ArgumentException) { return null; }
        }

        public static void Write(string file, object data, string problem)
        {
            byte[] bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Write(data)), null, DataProtectionScope.CurrentUser);
            string temporary = file + ".new";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllBytes(temporary, bytes);
                // Replace in one step, so that a power cut cannot leave half a file.
                SafeFile.Swap(temporary, file);
            }
            catch (IOException e) { throw new LocalFileException(problem, e); }
            catch (UnauthorizedAccessException e) { throw new LocalFileException(problem, e); }
        }
    }

    internal sealed class SavedText
    {
        private static readonly DateTime Start = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public readonly long Date; // seconds since 1970, as Telegram counts
        public readonly string Text;

        public SavedText(long date, string text)
        {
            Date = date;
            Text = text;
        }

        public DateTime Time { get { return ToTime(Date); } }

        public static DateTime ToTime(long date) { return Start.AddSeconds(date).ToLocalTime(); }
        public static long ToDate(DateTime time) { return (long)(time.ToUniversalTime() - Start).TotalSeconds; }
    }

    // The newest texts from the phone, encrypted, newest first.
    internal sealed class TextHistory
    {
        public const int MostTexts = 1000;
        private const string SaveProblem = "The text could not be saved in the list of texts.";
        private const string PlainFileProblem = "The old file \"Texts from phone.txt\" in FromPhone is not encrypted and could not be removed. "
            + "Close it in other programs, then start PhoneSend again.";

        private readonly object gate = new object();
        private readonly string file;
        private List<SavedText> texts = new List<SavedText>();
        private bool closed;
        private bool unreadable; // the file must then not be overwritten

        public event Action Changed; // can come from any thread

        public TextHistory(string file) { this.file = file; }

        public SavedText[] All() { lock (gate) return texts.ToArray(); }

        // Reads the saved texts, and takes over the plain file of version 1.1. Returns null, or what to tell the user.
        public string Load(string plainFile)
        {
            lock (gate)
            {
                try
                {
                    string problem = null;
                    object data = EncryptedFile.Read(file);
                    if (data == null && File.Exists(file))
                    {
                        // Kept, in case Windows can read it again later.
                        File.Delete(file + ".unreadable");
                        File.Move(file, file + ".unreadable");
                        problem = "Windows could not decrypt your saved texts. A new list starts now.";
                    }
                    texts = Parse(data);
                    return TakeOver(plainFile) ?? problem;
                }
                catch (LocalFileException e) { return e.Message; }
                catch (IOException) { unreadable = true; }
                catch (UnauthorizedAccessException) { unreadable = true; }
                return "Your saved texts cannot be read at the moment. Exit PhoneSend and start it again.";
            }
        }

        private static List<SavedText> Parse(object data)
        {
            List<SavedText> result = new List<SavedText>();
            foreach (object entry in Json.GetList(data, "texts"))
                result.Add(new SavedText(Json.GetNumber(entry, "date"), Json.GetText(entry, "text") ?? ""));
            return result;
        }

        private string TakeOver(string plainFile)
        {
            if (!File.Exists(plainFile)) return null;
            try { TakeOver(plainFile, File.ReadAllText(plainFile)); }
            catch (IOException) { return PlainFileProblem; }
            catch (UnauthorizedAccessException) { return PlainFileProblem; }
            return null;
        }

        private void TakeOver(string plainFile, string plain)
        {
            MatchCollection heads = Regex.Matches(plain, @"^----- (\d{4}-\d\d-\d\d \d\d:\d\d) -----\r?\n", RegexOptions.Multiline);
            if (heads.Count == 0 || heads[0].Index != 0) return; // some other file with this name
            for (int i = 0; i < heads.Count; i++)
            {
                int start = heads[i].Index + heads[i].Length;
                int end = i + 1 < heads.Count ? heads[i + 1].Index : plain.Length;
                string text = plain.Substring(start, end - start).TrimEnd('\r', '\n').Replace("\r\n", "\n");
                DateTime time;
                if (!DateTime.TryParseExact(heads[i].Groups[1].Value, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
                    time = File.GetLastWriteTime(plainFile);
                long date = SavedText.ToDate(time);
                // It is already here when the plain file could not be deleted last time.
                if (!texts.Exists(delegate(SavedText t) { return t.Date / 60 == date / 60 && t.Text == text; })) texts.Add(new SavedText(date, text));
            }
            texts = new List<SavedText>(System.Linq.Enumerable.OrderByDescending(texts, delegate(SavedText t) { return t.Date; }));
            Save();
            // The readable copy goes only when the encrypted one is certainly complete.
            if (Parse(EncryptedFile.Read(file)).Count == texts.Count) File.Delete(plainFile);
        }

        public void Add(long date, string text)
        {
            try
            {
                lock (gate)
                {
                    if (closed) return;
                    texts.Insert(0, new SavedText(date, text));
                    if (unreadable) throw new LocalFileException(SaveProblem, null);
                    Save(); // when this fails, the text is saved together with the next one
                }
            }
            finally { RaiseChanged(); }
        }

        private void Save()
        {
            if (texts.Count > MostTexts) texts.RemoveRange(MostTexts, texts.Count - MostTexts);
            Dictionary<string, object> data = new Dictionary<string, object>();
            data["texts"] = texts.ConvertAll<object>(delegate(SavedText t)
            {
                Dictionary<string, object> entry = new Dictionary<string, object>();
                entry["date"] = t.Date;
                entry["text"] = t.Text;
                return entry;
            });
            EncryptedFile.Write(file, data, SaveProblem);
        }

        public void Clear()
        {
            lock (gate)
            {
                try
                {
                    if (Directory.Exists(Path.GetDirectoryName(file)))
                        foreach (string ending in new string[] { "", ".new", ".unreadable" }) File.Delete(file + ending);
                }
                catch (IOException e) { throw new LocalFileException("The saved texts could not be deleted. Try again.", e); }
                catch (UnauthorizedAccessException e) { throw new LocalFileException("The saved texts could not be deleted. Try again.", e); }
                texts.Clear();
                unreadable = false;
            }
            RaiseChanged();
        }

        // Waits for a save that is under way. Later texts are not saved.
        public void Close() { lock (gate) closed = true; }

        private void RaiseChanged()
        {
            Action changed = Changed;
            if (changed != null) changed();
        }
    }

    // Remembers which messages were handled but not yet confirmed to Telegram, so that a restart
    // does not handle them twice.
    internal interface IHandledMessages
    {
        bool Contains(long id);
        void Add(long id);
        void Clear();
        void Save();
    }

    // What the receiver needs from the rest of the program.
    internal interface IReceiverHost
    {
        void SetClipboard(Incoming item); // throws ExternalException when the clipboard stays busy
        void Notify(Report report);
        void SetStatus(string text);
        void TokenRefused();
    }

    internal sealed class Receiver
    {
        public const string Connected = "Connected";
        private const int PollSeconds = 50;
        private const int BatchSize = 100; // the most messages Telegram returns at once
        private const int TriesPerMessage = 3;
        private static readonly int[] DelaySeconds = { 1, 2, 5, 10, 30 };

        private readonly TelegramClient client;
        private readonly long owner;
        private readonly string folder;
        private readonly IHandledMessages handled;
        private readonly IReceiverHost host;
        private readonly TextHistory history;
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private volatile bool stopped;
        private volatile bool kicked;

        private long confirm;          // the offset for the next call, or 0
        private Incoming forClipboard; // the newest item that is not on the clipboard yet
        private readonly List<Incoming> unannounced = new List<Incoming>();
        private long failingMessage;
        private int failures;

        public Receiver(TelegramClient client, long owner, string folder, IHandledMessages handled, IReceiverHost host, TextHistory history)
        {
            this.client = client;
            this.owner = owner;
            this.folder = folder;
            this.handled = handled;
            this.host = host;
            this.history = history;
        }

        public void Stop()
        {
            stopped = true;
            client.Close();
            wake.Set();
        }

        // Reconnects at once, for example after sleep.
        public void Kick()
        {
            kicked = true;
            client.AbortPoll();
            wake.Set();
        }

        public void Run()
        {
            FileSaver.DeleteUnfinished(folder);
            int problems = 0;
            string lastProblem = null;
            bool firstPoll = true;
            while (!stopped)
            {
                string problem;
                try
                {
                    PollOnce(firstPoll ? 0 : PollSeconds);
                    firstPoll = false;
                    host.SetStatus(Connected);
                    problems = 0;
                    lastProblem = null;
                    continue;
                }
                catch (TelegramException e)
                {
                    if (stopped) return;
                    if (e.Error == TelegramError.BadToken)
                    {
                        host.TokenRefused();
                        return;
                    }
                    host.SetStatus(e.Error == TelegramError.Network ? "No connection. Trying again..." : e.Friendly);
                    // After a reconnect Telegram can report a conflict with our own old connection for a moment.
                    problem = e.Error == TelegramError.Conflict && problems >= 4 ? e.Friendly : null;
                    if (e.RetryAfterSeconds > 0) wake.WaitOne(Math.Min(e.RetryAfterSeconds, 300) * 1000);
                }
                catch (LocalFileException e) { problem = e.Message; }
                catch (ExternalException) { problem = "Another program is blocking the clipboard. Trying again..."; }

                if (stopped) return;
                if (problem != null && problem != lastProblem)
                {
                    lastProblem = problem;
                    host.Notify(new Report("Cannot receive", problem, true));
                }
                if (kicked)
                {
                    kicked = false;
                    problems = 0;
                    continue;
                }
                wake.WaitOne(DelaySeconds[Math.Min(problems, DelaySeconds.Length - 1)] * 1000);
                problems++;
                firstPoll = true; // show "Connected" as soon as the connection is back
            }
        }

        // Asks for messages once and handles them all. Only the newest one goes to the clipboard.
        internal void PollOnce(int waitSeconds)
        {
            IList updates = client.GetUpdates(confirm, forClipboard == null ? waitSeconds : 0);
            if (confirm > 0)
            {
                // Telegram has now forgotten the confirmed messages. The number is not kept: after a quiet
                // week Telegram continues with a random one, and an old number could discard new messages.
                confirm = 0;
                handled.Clear();
                handled.Save();
            }

            Exception interrupted = null;
            foreach (object update in updates)
            {
                long id = Json.GetNumber(update, "update_id");
                if (!handled.Contains(id))
                {
                    try
                    {
                        Incoming item = Handle(Json.Get(update, "message"), id);
                        handled.Add(id);
                        if (item != null)
                        {
                            unannounced.Add(item);
                            forClipboard = item;
                            if (item.Text == null) handled.Save(); // a text is safe only once it is on the clipboard
                        }
                    }
                    catch (TelegramException e) { interrupted = e; }
                    catch (LocalFileException e) { interrupted = e; }
                    catch (Exception e)
                    {
                        // One strange message must not keep all later ones from arriving.
                        ErrorLog.Write(e);
                        handled.Add(id);
                        host.Notify(new Report("Not received", "Something unexpected happened with one message. Send it again.", true));
                    }
                    if (interrupted != null) break;
                }
                confirm = id + 1;
            }

            bool moreWaiting = interrupted == null && updates.Count == BatchSize;
            if (forClipboard != null && !moreWaiting)
            {
                try { host.SetClipboard(forClipboard); }
                catch (ExternalException) { throw; } // in use by another program: tried again
                catch (Exception e)
                {
                    // It would fail the same way each time, and nothing after it would arrive.
                    ErrorLog.Write(e);
                    unannounced.Remove(forClipboard);
                    host.Notify(new Report("Received, but not copied", forClipboard.Text != null
                        ? "Click the PhoneSend icon and copy the text there." : "It is saved in the FromPhone folder. Open it from there.", true));
                }
                forClipboard = null;
            }
            handled.Save();
            if (unannounced.Count > 0 && !moreWaiting)
            {
                host.Notify(Describe(unannounced));
                unannounced.Clear();
            }
            if (interrupted != null) ExceptionDispatchInfo.Capture(interrupted).Throw();
        }

        private static Report Describe(List<Incoming> items)
        {
            if (items.Count > 1)
            {
                bool files = items.Exists(delegate(Incoming i) { return i.Text == null; });
                bool texts = items.Exists(delegate(Incoming i) { return i.Text != null; });
                return new Report(items.Count + " items from phone",
                    "The newest is ready to paste." + (files ? " Files are in the FromPhone folder." : "")
                    + (texts ? " Click the PhoneSend icon to see all texts." : ""), false, items.Count > 99 ? "99+" : items.Count + " new");
            }
            Incoming item = items[0];
            if (item.Text != null) return new Report("Text from phone", "Press Ctrl+V to paste it. Click the PhoneSend icon to see all texts.", false, "Text");
            string note = string.IsNullOrEmpty(item.Caption) ? "" : "\nNote: " + item.Caption;
            if (item.PictureFile != null)
                return new Report("Photo from phone", "Press Ctrl+V to paste it. Also saved in FromPhone." + note, false, "Photo");
            return new Report("File from phone", Path.GetFileName(item.File) + "\nSaved in FromPhone and ready to paste." + note, false, "File");
        }

        // Returns null when the message is not for us or has nothing to receive.
        private Incoming Handle(object message, long id)
        {
            object chat = Json.Get(message, "chat");
            if (Json.GetText(chat, "type") != "private" || Json.GetNumber(chat, "id") != owner
                || Json.GetNumber(Json.Get(message, "from"), "id") != owner) return null;

            string text = Json.GetText(message, "text");
            if (text == "/start") return null; // sent by Telegram's Start button
            if (text != null)
            {
                // A problem with the list must not keep the text from the clipboard.
                try { history.Add(Json.GetNumber(message, "date"), text); }
                catch (LocalFileException e) { host.Notify(new Report("Text not saved", e.Message, true)); }
                Incoming item = new Incoming();
                item.Text = text;
                return item;
            }

            string name;
            object file = FindFile(message, out name);
            if (file == null)
            {
                host.Notify(new Report("Not received", "Only text, photos and files can be received.", true));
                return null;
            }
            bool isPhoto = Json.Get(message, "photo") != null;
            try
            {
                if (Json.GetNumber(file, "file_size") > TelegramClient.MaxDownload)
                    throw new TelegramException(TelegramError.TooBig, "too big", 0);
                string serverPath = client.GetFilePath(Json.GetText(file, "file_id"));
                if (Json.GetText(file, "file_name") == null)
                    name += Path.GetExtension(FileSaver.SafeName(serverPath));
                string saved = FileSaver.Save(folder, name, delegate(Stream stream) { client.Download(serverPath, stream); });
                Incoming item = new Incoming();
                if (isPhoto) item.PictureFile = saved;
                else item.File = saved;
                item.Caption = Json.GetText(message, "caption");
                return item;
            }
            catch (TelegramException e)
            {
                if (e.IsTemporary || e.Error == TelegramError.BadToken || e.Error == TelegramError.Conflict) throw;
                if (failingMessage != id)
                {
                    failingMessage = id;
                    failures = 0;
                }
                if (e.Error != TelegramError.TooBig && ++failures < TriesPerMessage) throw;
                GiveUp(name, e.Error == TelegramError.TooBig
                    ? "it is over 20 MB, the limit for Telegram bots."
                    : "Telegram did not hand it over. Send it again.");
                return null;
            }
        }

        // Says it on the PC and in the chat, because the user is probably looking at the phone.
        private void GiveUp(string name, string reason)
        {
            host.Notify(new Report("Not received", name + ": " + reason, true));
            Dictionary<string, object> arguments = new Dictionary<string, object>();
            arguments["chat_id"] = owner;
            arguments["text"] = "Not received on the PC: " + name + ": " + reason;
            try { client.Call("sendMessage", arguments); }
            catch (TelegramException e)
            {
                // The notification on the PC already told the user, so only a lost connection matters here.
                host.SetStatus(e.Friendly);
            }
        }

        private static object FindFile(object message, out string name)
        {
            string time = SavedText.ToTime(Json.GetNumber(message, "date")).ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);

            IList sizes = Json.GetList(message, "photo");
            if (sizes.Count > 0)
            {
                name = "Photo " + time;
                object best = sizes[0];
                foreach (object size in sizes)
                    if (Json.GetNumber(size, "width") * Json.GetNumber(size, "height") > Json.GetNumber(best, "width") * Json.GetNumber(best, "height"))
                        best = size;
                return best;
            }
            string[] kinds = { "document", "video", "audio", "voice", "video_note", "animation" };
            string[] names = { "File ", "Video ", "Audio ", "Voice ", "Video ", "Animation " };
            for (int i = 0; i < kinds.Length; i++)
            {
                object file = Json.Get(message, kinds[i]);
                if (file == null) continue;
                name = Json.GetText(file, "file_name") ?? names[i] + time;
                return file;
            }
            name = null;
            return null;
        }
    }

    // ------------------------------------------------- Settings and first run

    // Every place outside the program that it touches. The tests use other places.
    internal sealed class AppEnvironment
    {
        public string Server;
        public string ExeFile;         // the running program
        public string SettingsFolder;
        public string SendToFolder;
        public string DownloadsFolder;
        public string RunKey;          // under HKEY_CURRENT_USER
        public string InstanceName;    // one running program for each name
        public bool InHub;             // Pill Hub started it, and looks after starting with Windows
        public string QuitSignal;      // the name of the event with which Pill Hub ends the program
        public bool HasPill;           // may show the pill on the taskbar
        public Action<string, string> Launch; // starts a program with arguments
        public Action<string> ShowMessage;

        public string HistoryFile { get { return Path.Combine(SettingsFolder, "history.dat"); } }
        public string PlainHistoryFile { get { return Path.Combine(ReceiveFolder, "Texts from phone.txt"); } } // of version 1.1
        public string ErrorFile { get { return Path.Combine(SettingsFolder, "errors.log"); } }
        public string SettingsFile { get { return Path.Combine(SettingsFolder, "settings.dat"); } }
        // What the user chose in Pill Hub. The hub writes plain text, so nothing secret is in it.
        // what Ctrl+Alt+C types on the keyboards of this PC; null for nothing
        public Func<string> LetterOfShortcut = Keyboards.LetterOfShortcut;
        public string HubOptionsFile { get { return InHub && ExeFile != null ? Path.Combine(Path.GetDirectoryName(ExeFile), "options.ini") : null; } }
        public string SendToLink { get { return Path.Combine(SendToFolder, "Phone.lnk"); } }
        public string ReceiveFolder { get { return Path.Combine(DownloadsFolder, "FromPhone"); } }
    }

    // Stored encrypted; only this Windows account on this PC can read it.
    internal sealed class Settings : IHandledMessages
    {
        private readonly object gate = new object();
        private readonly string file;
        private readonly List<long> handled = new List<long>();
        private readonly Dictionary<string, object> options = new Dictionary<string, object>();
        private bool changed = true;
        private bool closed;

        public readonly string Token;
        public readonly long Owner;

        public Settings(string file, string token, long owner)
        {
            this.file = file;
            Token = token;
            Owner = owner;
        }

        // Returns null when there are no usable settings, which means that setup is needed.
        public static Settings Load(string file)
        {
            object data = EncryptedFile.Read(file);
            string token = Json.GetText(data, "token");
            long owner = Json.GetNumber(data, "owner");
            if (string.IsNullOrEmpty(token) || owner == 0) return null;
            Settings settings = new Settings(file, token, owner);
            foreach (object id in Json.GetList(data, "handled"))
                settings.handled.Add(Convert.ToInt64(id, CultureInfo.InvariantCulture));
            IDictionary<string, object> options = Json.Get(data, "options") as IDictionary<string, object>;
            if (options != null)
                foreach (string name in options.Keys) settings.options[name] = Json.GetNumber(options, name);
            settings.changed = false;
            return settings;
        }

        public bool Contains(long id) { lock (gate) return handled.Contains(id); }

        // Small choices of the user, such as whether the pill is shown.
        public long GetOption(string name, long usual)
        {
            lock (gate) return options.ContainsKey(name) ? Json.GetNumber(options, name) : usual;
        }

        // Null forgets the choice. Throws LocalFileException when it cannot be saved.
        public void SetOption(string name, long? value)
        {
            lock (gate)
            {
                if (value == null) options.Remove(name);
                else options[name] = value.Value;
                changed = true;
                Save();
            }
        }

        public void Add(long id)
        {
            lock (gate)
            {
                handled.Add(id);
                changed = true;
            }
        }

        public void Clear()
        {
            lock (gate)
            {
                changed |= handled.Count > 0;
                handled.Clear();
            }
        }

        public void Save()
        {
            lock (gate)
            {
                if (!changed || closed) return;
                Dictionary<string, object> data = new Dictionary<string, object>();
                data["token"] = Token;
                data["owner"] = Owner;
                data["handled"] = handled;
                data["options"] = options;
                EncryptedFile.Write(file, data, "PhoneSend could not save its settings.");
                changed = false;
            }
        }

        // Waits for a save that is under way, so that the end of the program cannot cut it off. A later Save does nothing.
        public void Close() { lock (gate) closed = true; }

        // For good: the receiver cannot bring the token back.
        public void Delete()
        {
            lock (gate)
            {
                closed = true;
                File.Delete(file);
            }
        }
    }

    internal interface IPairingView
    {
        void ShowCode(string botName, string botUser, string code);
        void ShowStatus(string text);
        void TooManyWrongCodes();
        void Failed(string message);
        void Paired(long owner, IList<long> handled);
    }

    // Finds out who the owner is: the person who sends the code on the screen to the bot.
    internal sealed class Pairing
    {
        public const int WrongCodesAllowed = 5;

        private readonly TelegramClient client;
        private readonly IPairingView view;
        private readonly string code;
        private readonly ManualResetEvent cancelled = new ManualResetEvent(false);

        public Pairing(TelegramClient client, IPairingView view, string code)
        {
            this.client = client;
            this.view = view;
            this.code = code;
        }

        public static string NewCode()
        {
            byte[] bytes = new byte[4];
            using (RandomNumberGenerator random = RandomNumberGenerator.Create())
            {
                uint value;
                do
                {
                    random.GetBytes(bytes);
                    value = BitConverter.ToUInt32(bytes, 0);
                } while (value >= uint.MaxValue / 10000 * 10000); // keeps all codes equally likely
                return (value % 10000).ToString("0000", CultureInfo.InvariantCulture);
            }
        }

        // Finds the token in what was pasted, even if it is the whole message from BotFather.
        public static string FindToken(string pasted)
        {
            Match match = Regex.Match(pasted ?? "", "[0-9]{6,}:[A-Za-z0-9_-]{30,}");
            return match.Success ? match.Value : null;
        }

        public void Cancel()
        {
            cancelled.Set();
            client.Close();
        }

        public void Run()
        {
            try
            {
                object bot = client.Call("getMe", new Dictionary<string, object>());
                long confirm = 0;
                IList old;
                while ((old = client.GetUpdates(confirm, 0)).Count > 0) // forget messages from before
                    confirm = Json.GetNumber(old[old.Count - 1], "update_id") + 1;
                if (IsCancelled) return;
                view.ShowCode(Json.GetText(bot, "first_name"), Json.GetText(bot, "username"), code);
                WaitForCode();
            }
            catch (TelegramException e)
            {
                if (!IsCancelled) view.Failed(e.Friendly);
            }
        }

        private bool IsCancelled { get { return cancelled.WaitOne(0); } }

        private void WaitForCode()
        {
            long confirm = 0;
            int wrong = 0;
            while (!IsCancelled)
            {
                IList updates;
                try
                {
                    updates = client.GetUpdates(confirm, 25);
                    view.ShowStatus("Waiting for the code...");
                }
                catch (TelegramException e)
                {
                    if (!e.IsTemporary) throw;
                    view.ShowStatus("No connection. Trying again...");
                    cancelled.WaitOne(Math.Max(2, Math.Min(e.RetryAfterSeconds, 60)) * 1000);
                    continue;
                }

                confirm = 0;
                List<long> handled = new List<long>();
                foreach (object update in updates)
                {
                    long id = Json.GetNumber(update, "update_id");
                    handled.Add(id);
                    confirm = id + 1;
                    object message = Json.Get(update, "message");
                    object chat = Json.Get(message, "chat");
                    long sender = Json.GetNumber(Json.Get(message, "from"), "id");
                    string text = Json.GetText(message, "text");
                    if (Json.GetText(chat, "type") != "private" || sender == 0 || Json.GetNumber(chat, "id") != sender) continue;
                    if (text == null || text.StartsWith("/", StringComparison.Ordinal)) continue; // the Start button

                    if (PlainDigits(text) == code)
                    {
                        Answer(sender, "Connected to " + Environment.MachineName + ". Send me text, photos or files.");
                        view.Paired(sender, handled);
                        return;
                    }
                    wrong++;
                    Answer(sender, "Wrong code. Look at the code on the PC.");
                    if (wrong == WrongCodesAllowed)
                    {
                        view.TooManyWrongCodes();
                        return;
                    }
                }
            }
        }

        private void Answer(long chat, string text)
        {
            Dictionary<string, object> arguments = new Dictionary<string, object>();
            arguments["chat_id"] = chat;
            arguments["text"] = text;
            try { client.Call("sendMessage", arguments); }
            catch (TelegramException e) { view.ShowStatus(e.Friendly); } // the answer is only a courtesy
        }

        // Accepts digits typed on an Arabic or other keyboard, and spaces.
        private static string PlainDigits(string text)
        {
            StringBuilder digits = new StringBuilder();
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c)) continue;
                digits.Append(char.IsDigit(c) ? ((int)char.GetNumericValue(c)).ToString(CultureInfo.InvariantCulture) : c.ToString());
            }
            return digits.ToString();
        }
    }

    internal sealed class SetupForm : Form, IPairingView
    {
        private const int TextWidth = 420;
        private readonly AppEnvironment environment;
        private readonly TableLayoutPanel tokenPage = NewPage();
        private readonly TableLayoutPanel codePage = NewPage();
        private readonly TextBox tokenBox = new TextBox();
        private readonly Label tokenStatus = NewLabel("", Look.Gray);
        private readonly CheckBox startBox = new CheckBox();
        private readonly RoundButton continueButton = new RoundButton("Continue", ButtonKind.Main);
        private readonly Label chatLabel = NewLabel("", Look.Ink);
        private readonly Label codeLabel = NewLabel("", Look.Blue);
        private readonly Label codeStatus = NewLabel("", Look.Gray);
        private readonly RoundButton newCodeButton = new RoundButton("New code", ButtonKind.Main);
        private Pairing pairing;
        private string token;

        // Stays null when the user closes the window without finishing.
        public Settings Result { get; private set; }
        public bool StartWithWindows { get { return startBox.Checked; } }

        public SetupForm(AppEnvironment environment, string notice)
        {
            this.environment = environment;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 10);
            Text = "PhoneSend setup";
            BackColor = Look.Page;
            ForeColor = Look.Ink;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Icon = AppIcon.Load(SystemInformation.IconSize);

            tokenPage.Controls.Add(NewTitle("Connect your phone"));
            tokenPage.Controls.Add(NewLabel("PhoneSend uses a free Telegram bot that is only yours. You set it up once, in about 2 minutes.", Look.Gray));
            tokenPage.Controls.Add(NewLabel("1.  Get Telegram on your phone, if you do not have it. Then open @BotFather, Telegram's helper that makes bots:", Look.Ink));
            RoundButton botFather = new RoundButton("Open @BotFather in Telegram", "\uE8A7", ButtonKind.Plain, false);
            botFather.Margin = new Padding(20, 2, 3, 6);
            botFather.Click += delegate { environment.Launch("explorer.exe", "https://t.me/BotFather"); };
            tokenPage.Controls.Add(botFather);
            tokenPage.Controls.Add(NewLabel("2.  Send it:  /newbot", Look.Ink));
            tokenPage.Controls.Add(NewLabel("3.  It asks for a name, for example My PC. Then for a username that ends in \"bot\", for example sam_pc_bot. Each PC needs its own bot.", Look.Ink));
            tokenPage.Controls.Add(NewLabel("4.  It answers with a long code, the token. Copy it and paste it here:", Look.Ink));
            tokenBox.Width = TextWidth;
            tokenBox.UseSystemPasswordChar = true;
            tokenBox.BorderStyle = BorderStyle.FixedSingle;
            tokenBox.BackColor = Look.Card;
            tokenBox.ForeColor = Look.Ink;
            tokenBox.AccessibleName = "Bot token";
            tokenBox.Margin = new Padding(3, 4, 3, 4);
            tokenPage.Controls.Add(tokenBox);
            tokenPage.Controls.Add(tokenStatus);
            startBox.Text = "Start with Windows";
            startBox.Checked = true;
            startBox.AutoSize = true;
            startBox.Margin = new Padding(4, 8, 3, 8);
            if (!environment.InHub) tokenPage.Controls.Add(startBox);
            continueButton.Anchor = newCodeButton.Anchor = AnchorStyles.Right;
            tokenPage.Controls.Add(continueButton);
            SetStatus(tokenStatus, notice ?? "Keep the token to yourself. It is stored encrypted on this PC.", notice != null);

            codePage.Controls.Add(NewTitle("Send this code to your bot"));
            codePage.Controls.Add(chatLabel);
            codeLabel.Font = new Font("Segoe UI", 44, FontStyle.Bold);
            codeLabel.Anchor = AnchorStyles.None;
            codeLabel.UseMnemonic = false;
            codePage.Controls.Add(codeLabel);
            codePage.Controls.Add(codeStatus);
            codePage.Controls.Add(newCodeButton);
            codePage.Visible = false;

            Controls.Add(tokenPage);
            Controls.Add(codePage);
            AcceptButton = continueButton;
            continueButton.Click += delegate { CheckToken(); };
            newCodeButton.Click += delegate { StartPairing(); };
            ResumeLayout(true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Look.MatchTitleBar(this);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (environment.InHub) // Pill Hub started it, behind its own window perhaps: this one has to be seen
            {
                TopMost = true;
                TopMost = false;
                Activate();
            }
            if (tokenBox.Visible) tokenBox.Focus();
        }

        private static TableLayoutPanel NewPage()
        {
            TableLayoutPanel page = new TableLayoutPanel();
            page.ColumnCount = 1;
            page.AutoSize = true;
            page.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            page.Padding = new Padding(24, 18, 24, 20);
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, TextWidth + 8));
            return page;
        }

        private static Label NewLabel(string text, Color color)
        {
            Label label = new Label();
            label.Text = text;
            label.ForeColor = color;
            label.AutoSize = true;
            label.MaximumSize = new Size(TextWidth, 0);
            label.Margin = new Padding(3, 4, 3, 4);
            label.UseMnemonic = false;
            return label;
        }

        private static Label NewTitle(string text)
        {
            Label label = NewLabel(text, Look.Blue);
            label.Font = new Font("Segoe UI", 16, FontStyle.Bold);
            label.Margin = new Padding(0, 0, 3, 10);
            return label;
        }

        private static void SetStatus(Label label, string text, bool isProblem)
        {
            label.Text = text;
            label.ForeColor = isProblem ? Look.Red : Look.Gray;
        }

        private void CheckToken()
        {
            token = Pairing.FindToken(tokenBox.Text);
            if (token == null)
            {
                SetStatus(tokenStatus, "This is not a token. It looks like 123456789:ABC... Copy it again from BotFather.", true);
                return;
            }
            StartPairing();
        }

        private void StartPairing()
        {
            continueButton.Enabled = false;
            tokenBox.Enabled = false;
            newCodeButton.Enabled = false;
            SetStatus(tokenStatus, "Checking the token...", false);
            SetStatus(codeStatus, "Getting a new code...", false);
            pairing = new Pairing(new TelegramClient(environment.Server, token), this, Pairing.NewCode());
            Thread thread = new Thread(pairing.Run);
            thread.IsBackground = true;
            thread.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (pairing != null) pairing.Cancel();
            base.OnFormClosed(e);
        }

        // The pairing works on another thread; the window may only be changed on its own.
        private void OnWindow(MethodInvoker action)
        {
            try
            {
                if (InvokeRequired) BeginInvoke(action);
                else action();
            }
            catch (InvalidOperationException) { } // the window was closed in the meantime
        }

        public void ShowCode(string botName, string botUser, string code)
        {
            OnWindow(delegate
            {
                chatLabel.Text = "On your phone, open the chat with " + botName + " (@" + botUser + "), tap Start, and send:";
                codeLabel.Text = code;
                codeLabel.ForeColor = Look.Blue;
                SetStatus(codeStatus, "Waiting for the code...", false);
                newCodeButton.Visible = false;
                tokenPage.Visible = false;
                codePage.Visible = true;
            });
        }

        public void ShowStatus(string text)
        {
            OnWindow(delegate { SetStatus(codeStatus, text, false); });
        }

        public void TooManyWrongCodes()
        {
            OnWindow(delegate
            {
                codeLabel.ForeColor = Look.Line;
                SetStatus(codeStatus, "Too many wrong codes. This code no longer works.", true);
                newCodeButton.Visible = true;
                newCodeButton.Enabled = true;
                newCodeButton.Focus();
            });
        }

        public void Failed(string message)
        {
            OnWindow(delegate
            {
                codePage.Visible = false;
                tokenPage.Visible = true;
                continueButton.Enabled = true;
                tokenBox.Enabled = true;
                SetStatus(tokenStatus, message, true);
            });
        }

        public void Paired(long owner, IList<long> handled)
        {
            OnWindow(delegate
            {
                Settings settings = new Settings(environment.SettingsFile, token, owner);
                foreach (long id in handled) settings.Add(id);
                Result = settings;
                Close();
            });
        }
    }

    internal static class AppIcon
    {
        public static Icon Load(Size size)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PhoneSend.ico"))
                return new Icon(stream, size);
        }
    }

    // ----------------------------------------- Send to menu and Windows start

    // PhoneSend runs from where the user keeps it. It never copies, starts or deletes a program file,
    // because virus scanners block programs that do.
    internal static class WindowsEntries
    {
        private const string RunValue = "PhoneSend";

        // Adds or removes both entries, and corrects them when PhoneSend.exe was moved. "start" is null to keep
        // the choice the user made before. Returns null, or what to tell the user when Windows refused something.
        public static string Refresh(AppEnvironment environment, bool? start)
        {
            List<string> refused = new List<string>();
            if (!environment.InHub && IsRefused(delegate { RefreshStart(environment, start); })) refused.Add("\"Start with Windows\"");
            if (IsRefused(delegate { RefreshSendTo(environment); })) refused.Add("\"Send to > Phone\"");
            if (refused.Count == 0) return null;
            return string.Join(" and ", refused) + " could not be set. Your antivirus may be protecting an old entry. "
                + "Restart the PC, then start PhoneSend again.";
        }

        private static bool IsRefused(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
            catch (SecurityException) { return true; }
            catch (COMException) { return true; }
        }

        // Writes only when something is different.
        private static void RefreshStart(AppEnvironment environment, bool? start)
        {
            string command = ReadStartCommand(environment);
            bool wanted = start ?? command != null;
            if (command != (wanted ? StartCommand(environment) : null)) SetStartWithWindows(environment, wanted);
        }

        private static void RefreshSendTo(AppEnvironment environment)
        {
            if (!string.Equals(ReadLinkTarget(environment.SendToLink), environment.ExeFile, StringComparison.OrdinalIgnoreCase))
                CreateLink(environment.SendToLink, environment.ExeFile, "--send", "Send to your phone with PhoneSend");
        }

        public static bool StartsWithWindows(AppEnvironment environment)
        {
            return ReadStartCommand(environment) != null;
        }

        public static void SetStartWithWindows(AppEnvironment environment, bool start)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(environment.RunKey))
            {
                if (start) key.SetValue(RunValue, StartCommand(environment));
                else key.DeleteValue(RunValue, false);
            }
        }

        // Removes everything except PhoneSend.exe and the files in FromPhone.
        public static void Remove(AppEnvironment environment, Settings settings, TextHistory history)
        {
            settings.Close(); // the receiver may still be busy; it must not write the token or a text again
            history.Close();
            SetStartWithWindows(environment, false);
            File.Delete(environment.SendToLink);
            if (!Directory.Exists(environment.SettingsFolder)) return;
            settings.Delete();
            File.Delete(environment.SettingsFile + ".new");
            File.Delete(environment.ErrorFile);
            history.Clear();
            if (Directory.GetFileSystemEntries(environment.SettingsFolder).Length == 0)
                Directory.Delete(environment.SettingsFolder);
        }

        private static string StartCommand(AppEnvironment environment)
        {
            return "\"" + environment.ExeFile + "\" --background"; // without opening the window
        }

        private static string ReadStartCommand(AppEnvironment environment)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(environment.RunKey))
            {
                object value = key == null ? null : key.GetValue(RunValue);
                return value == null ? null : value.ToString();
            }
        }

        // Returns null when there is no readable entry, which means that it must be written again.
        private static string ReadLinkTarget(string file)
        {
            if (!File.Exists(file)) return null;
            IShellLink link = (IShellLink)new ShellLink();
            try
            {
                ((IPersistFile)link).Load(file, 0);
                StringBuilder target = new StringBuilder(1024);
                link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
                return target.ToString();
            }
            catch (COMException) { return null; } // damaged
            finally { Marshal.FinalReleaseComObject(link); }
        }

        private static void CreateLink(string file, string target, string arguments, string description)
        {
            IShellLink link = (IShellLink)new ShellLink();
            try
            {
                link.SetPath(target);
                link.SetArguments(arguments);
                link.SetDescription(description);
                link.SetIconLocation(target, 0);
                ((IPersistFile)link).Save(file, true);
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        // Only the order of the methods matters here; the unused ones have no real parameters.
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLink
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, IntPtr data, uint flags);
            void GetIDList();
            void SetIDList();
            void GetDescription();
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory();
            void SetWorkingDirectory();
            void GetArguments();
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetHotkey();
            void SetHotkey();
            void GetShowCmd();
            void SetShowCmd();
            void GetIconLocation();
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath();
            void Resolve();
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }
    }

    // Lets a second start of the program hand its work to the one that is already running.
    // By default Windows lets only the same user write to the pipe.
    internal sealed class InstanceLink
    {
        private readonly string name;
        private readonly Action<string, string[]> receive;
        private volatile bool stopped;

        public InstanceLink(string name, Action<string, string[]> receive)
        {
            this.name = name;
            this.receive = receive;
        }

        public void Start()
        {
            Thread thread = new Thread(Listen);
            thread.IsBackground = true;
            thread.Start();
        }

        public void Stop()
        {
            stopped = true;
            Send(name, "stop", new string[0], 1000); // wakes up the waiting thread
        }

        private void Listen()
        {
            while (!stopped)
            {
                try
                {
                    using (NamedPipeServerStream pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1))
                    {
                        pipe.WaitForConnection();
                        StreamReader reader = new StreamReader(pipe, Encoding.UTF8);
                        object request = Json.Parse(reader.ReadLine() ?? "null");
                        string command = Json.GetText(request, "command");
                        IList list = Json.GetList(request, "files");
                        string[] files = new string[list.Count];
                        for (int i = 0; i < files.Length; i++) files[i] = list[i] as string ?? "";
                        if (command != null) receive(command, files);
                        pipe.WriteByte(1);
                        pipe.WaitForPipeDrain();
                    }
                }
                catch (IOException) { Thread.Sleep(200); } // the other side went away
                catch (UnauthorizedAccessException) { Thread.Sleep(1000); } // the name is in use by a program with more rights
                catch (ArgumentException) { Thread.Sleep(200); } // not a valid request
                catch (Exception e)
                {
                    // "Send to" must keep working whatever one request contained.
                    ErrorLog.Write(e);
                    Thread.Sleep(1000);
                }
            }
        }

        // Returns false when no running program answers.
        public static bool Send(string name, string command, string[] files, int timeout)
        {
            Dictionary<string, object> request = new Dictionary<string, object>();
            request["command"] = command;
            request["files"] = files;
            byte[] line = Encoding.UTF8.GetBytes(Json.Write(request) + "\n");
            try
            {
                using (NamedPipeClientStream pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut))
                {
                    pipe.Connect(timeout);
                    pipe.Write(line, 0, line.Length);
                    return pipe.ReadByte() == 1;
                }
            }
            catch (TimeoutException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    // ------------------------------------------------------- PhoneSend window

    // The colors, measures and drawing that the windows and the pill share.
    internal static class Look
    {
        public const string Icons = "Segoe MDL2 Assets"; // comes with Windows 10 and 11
        private static readonly float Scale = ReadScale();

        public static bool IsDark { get; private set; }
        public static Color Page { get; private set; }
        public static Color Card { get; private set; }
        public static Color Raised { get; private set; } // a card or button under the pointer
        public static Color Line { get; private set; }
        public static Color Ink { get; private set; }
        public static Color Gray { get; private set; }
        public static Color Blue { get; private set; }   // text and icons
        public static Color Fill { get; private set; }   // the main button
        public static Color FillOver { get; private set; }
        public static Color OnFill { get; private set; }
        public static Color Red { get; private set; }
        public static Color Green { get; private set; }
        public static Color Orange { get; private set; }

        private static readonly StringFormat IconFormat = NewIconFormat();

        static Look() { Follow(); }

        private static StringFormat NewIconFormat()
        {
            StringFormat format = (StringFormat)StringFormat.GenericTypographic.Clone();
            format.Alignment = format.LineAlignment = StringAlignment.Center;
            format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            return format;
        }

        // Without the colored edges that Windows gives to letters.
        public static void DrawIcon(Graphics graphics, string glyph, Font font, Rectangle place, Color color)
        {
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (SolidBrush brush = new SolidBrush(color)) graphics.DrawString(glyph, font, brush, place, IconFormat);
            graphics.TextRenderingHint = TextRenderingHint.SystemDefault; // the letters after it
        }

        // Takes the colors that Windows uses now. Returns false when nothing changed.
        public static bool Follow()
        {
            Color before = Page, inkBefore = Ink;
            if (SystemInformation.HighContrast)
            {
                IsDark = SystemColors.Window.GetBrightness() < 0.5;
                Page = Card = SystemColors.Window;
                Raised = Page;
                Line = Ink = Gray = Blue = Red = Green = Orange = SystemColors.WindowText;
                Fill = FillOver = SystemColors.Highlight;
                OnFill = SystemColors.HighlightText;
            }
            else Use(UsesDark("AppsUseLightTheme"));
            return Page != before || Ink != inkBefore;
        }

        public static void Use(bool dark)
        {
            IsDark = dark;
            OnFill = Color.White;
            Fill = dark ? Color.FromArgb(36, 107, 226) : Color.FromArgb(28, 100, 210);
            FillOver = dark ? Color.FromArgb(56, 124, 240) : Color.FromArgb(20, 82, 180);
            Page = dark ? Color.FromArgb(28, 28, 31) : Color.FromArgb(244, 246, 249);
            Card = dark ? Color.FromArgb(41, 41, 46) : Color.White;
            Raised = dark ? Color.FromArgb(52, 52, 59) : Color.FromArgb(232, 240, 252);
            Line = dark ? Color.FromArgb(62, 62, 69) : Color.FromArgb(214, 219, 227);
            Ink = dark ? Color.FromArgb(240, 240, 243) : Color.FromArgb(32, 36, 44);
            Gray = dark ? Color.FromArgb(165, 166, 175) : Color.FromArgb(90, 96, 106);
            Blue = dark ? Color.FromArgb(110, 176, 255) : Color.FromArgb(28, 100, 210);
            Red = dark ? Color.FromArgb(255, 128, 120) : Color.FromArgb(190, 30, 30);
            Green = dark ? Color.FromArgb(92, 214, 138) : Color.FromArgb(20, 125, 60);
            Orange = dark ? Color.FromArgb(255, 184, 92) : Color.FromArgb(168, 88, 0);
        }

        // "AppsUseLightTheme" is for windows, "SystemUsesLightTheme" for the taskbar.
        public static bool UsesDark(string name)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object value = key == null ? null : key.GetValue(name);
                return value is int && (int)value == 0;
            }
        }

        private static float ReadScale()
        {
            using (Graphics graphics = Graphics.FromHwnd(IntPtr.Zero)) return graphics.DpiX / 96;
        }

        public static int Px(float size) { return (int)Math.Round(size * Scale); }

        public static GraphicsPath Round(RectangleF bounds, float radius)
        {
            float size = Math.Max(1, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, size, size, 180, 90);
            path.AddArc(bounds.Right - size, bounds.Top, size, size, 270, 90);
            path.AddArc(bounds.Right - size, bounds.Bottom - size, size, size, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - size, size, size, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics graphics, RectangleF bounds, float radius, Color color)
        {
            using (GraphicsPath path = Round(bounds, radius))
            using (SolidBrush brush = new SolidBrush(color)) graphics.FillPath(brush, path);
        }

        // A thin line just inside the bounds.
        public static void DrawRound(Graphics graphics, RectangleF bounds, float radius, Color color, float width)
        {
            bounds.Inflate(-width / 2, -width / 2);
            using (GraphicsPath path = Round(bounds, radius - width / 2))
            using (Pen pen = new Pen(color, width)) graphics.DrawPath(pen, path);
        }

        public static Color Mix(Color from, Color to, float part)
        {
            return Color.FromArgb(Between(from.A, to.A, part), Between(from.R, to.R, part), Between(from.G, to.G, part), Between(from.B, to.B, part));
        }

        private static int Between(int from, int to, float part) { return Math.Max(0, Math.Min(255, (int)Math.Round(from + (to - from) * part))); }

        // A dark title bar for a dark window. Older Windows versions do not know it and keep the light one.
        public static void MatchTitleBar(Form form)
        {
            int dark = IsDark ? 1 : 0;
            Native.DwmSetWindowAttribute(form.Handle, 20, ref dark, 4);
        }

        // Arabic and Hebrew texts are shown from the right.
        public static bool IsRightToLeft(string text)
        {
            foreach (char c in text)
            {
                if (c >= '\u0590' && c <= '\u08FF' || c >= '\uFB1D' && c <= '\uFDFF' || c >= '\uFE70' && c <= '\uFEFC') return !char.IsDigit(c);
                if (char.IsLetter(c)) return false;
            }
            return false;
        }
    }

    // Runs a step about 60 times a second until the step says that it is finished. Costs nothing while it rests.
    internal sealed class Motion : IDisposable
    {
        private const double LongestStep = 0.05; // after a pause nothing jumps
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly Stopwatch clock = new Stopwatch();
        private bool isOver;

        public Motion(Func<double, bool> step)
        {
            timer.Interval = 15;
            timer.Tick += delegate
            {
                double seconds = Math.Min(LongestStep, clock.Elapsed.TotalSeconds);
                clock.Restart();
                if (!step(seconds)) timer.Stop();
            };
        }

        // Windows has a setting for people who do not want moving things.
        public static bool IsWanted
        {
            get
            {
                bool wanted;
                return !Native.SystemParametersInfo(0x1042, 0, out wanted, 0) || wanted;
            }
        }

        public bool IsMoving { get { return timer.Enabled; } }

        public void Start()
        {
            if (isOver || timer.Enabled) return; // a timer that was thrown away would run again
            clock.Restart();
            timer.Start();
        }

        public void Stop() { timer.Stop(); }

        public void Dispose()
        {
            isOver = true;
            timer.Dispose();
        }

        // Moves quickly at first and then gently. "near" is the distance that nobody sees.
        public static float Approach(float value, float target, double seconds, double speed, float near)
        {
            float next = value + (target - value) * (float)(1 - Math.Exp(-seconds * speed));
            return Math.Abs(target - next) <= near ? target : next;
        }
    }

    // A panel with round corners.
    internal class CardPanel : Panel
    {
        public Color Edge = Color.Empty;

        public CardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Look.Card;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Look.Page : Parent.BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Look.FillRound(e.Graphics, ClientRectangle, Look.Px(8), BackColor);
            Look.DrawRound(e.Graphics, ClientRectangle, Look.Px(8), Edge.IsEmpty ? Look.Line : Edge, 1);
        }
    }

    internal enum ButtonKind { Main, Plain, Quiet }

    internal sealed class RoundButton : Button
    {
        private readonly ButtonKind kind;
        private readonly string glyph;
        private readonly bool iconOnly;
        private Font icons = new Font(Look.Icons, 11);
        private readonly Motion motion;
        private bool isInside, isDown, isOn;
        private float over;
        private Color special = Color.Empty;

        // With iconOnly the text is only said by screen readers.
        public RoundButton(string text, string glyph, ButtonKind kind, bool iconOnly)
        {
            this.kind = kind;
            this.glyph = glyph;
            this.iconOnly = iconOnly;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 9.5f);
            motion = new Motion(delegate(double seconds)
            {
                over = Motion.Approach(over, isInside ? 1 : 0, seconds, 18, 0.02f);
                Invalidate();
                return over != (isInside ? 1 : 0);
            });
            Text = text;
        }

        public RoundButton(string text, ButtonKind kind) : this(text, null, kind, false) { }

        // A switch that is on, such as the pin.
        public bool IsOn
        {
            get { return isOn; }
            set
            {
                isOn = value;
                Invalidate();
            }
        }

        public void SetIconSize(float size)
        {
            icons.Dispose();
            icons = new Font(Look.Icons, size);
        }

        // Empty for the usual color.
        public Color Special
        {
            set
            {
                special = value;
                Invalidate();
            }
        }

        protected override void OnTextChanged(EventArgs e)
        {
            int height = Look.Px(32), width = height;
            if (!iconOnly)
                width = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width
                    + Look.Px(glyph == null ? 28 : 46);
            Size = new Size(iconOnly ? width : Math.Max(width, Look.Px(kind == ButtonKind.Main ? 78 : 0)), height);
            base.OnTextChanged(e);
        }

        // The size already fits the screen; a window that scales its content must not do it again.
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified) { base.ScaleControl(new SizeF(1, 1), specified); }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); isInside = true; motion.Start(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); isInside = isDown = false; motion.Start(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); isDown = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); isDown = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            Color behind = Parent == null ? Look.Page : Parent.BackColor;
            graphics.Clear(behind);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Color back, ink;
            if (kind == ButtonKind.Main)
            {
                back = Look.Mix(Look.Fill, Look.FillOver, over);
                ink = Look.OnFill;
            }
            else
            {
                Color rest = kind == ButtonKind.Plain ? Look.Card : behind;
                back = Look.Mix(rest, rest == Look.Raised ? Look.Line : Look.Raised, over);
                ink = !special.IsEmpty ? special : isOn ? Look.Blue : kind == ButtonKind.Quiet ? Look.Mix(Look.Gray, Look.Ink, over) : Look.Ink;
                if (isOn) back = Look.Mix(back, Look.Blue, 0.18f);
            }
            if (isDown) back = Look.Mix(back, behind, 0.25f);
            if (!Enabled)
            {
                back = Look.Mix(back, behind, 0.55f);
                ink = Look.Mix(ink, behind, 0.55f);
            }
            Look.FillRound(graphics, ClientRectangle, Look.Px(6), back);
            if (kind == ButtonKind.Plain) Look.DrawRound(graphics, ClientRectangle, Look.Px(6), Look.Line, 1);
            if (Focused && ShowFocusCues) Look.DrawRound(graphics, ClientRectangle, Look.Px(6), kind == ButtonKind.Main ? Look.OnFill : Look.Blue, Look.Px(2));

            Rectangle room = ClientRectangle;
            if (glyph != null)
            {
                Rectangle place = iconOnly ? room : new Rectangle(room.Left + Look.Px(10), room.Top, Look.Px(18), room.Height);
                Look.DrawIcon(graphics, glyph, icons, new Rectangle(place.Left, place.Top + Look.Px(1), place.Width, place.Height), ink);
                room = Rectangle.FromLTRB(place.Right + Look.Px(4), room.Top, room.Right - Look.Px(8), room.Bottom);
            }
            if (!iconOnly)
                TextRenderer.DrawText(graphics, Text, Font, room, ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                motion.Dispose();
                icons.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // A text box that says what it is for while it is empty.
    internal sealed class HintBox : TextBox
    {
        private const int PaintMessage = 0x000F, PrintMessage = 0x0318;
        private readonly string hint;

        public HintBox(string hint)
        {
            this.hint = hint;
            AccessibleName = hint;
            BorderStyle = BorderStyle.None;
            BackColor = Look.Card;
            ForeColor = Look.Ink;
        }

        public int LineCount { get { return IsHandleCreated ? Native.SendMessage(Handle, 0x00BA, IntPtr.Zero, IntPtr.Zero).ToInt32() : 1; } }
        public int FirstLine { get { return IsHandleCreated ? Native.SendMessage(Handle, 0x00CE, IntPtr.Zero, IntPtr.Zero).ToInt32() : 0; } }

        public void ScrollLines(int lines) { if (IsHandleCreated) Native.SendMessage(Handle, 0x00B6, IntPtr.Zero, (IntPtr)lines); }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != PaintMessage && m.Msg != PrintMessage || hint.Length == 0 || TextLength > 0) return; // TextLength itself sends a message
            using (Graphics graphics = m.Msg == PaintMessage ? CreateGraphics() : Graphics.FromHdc(m.WParam))
                TextRenderer.DrawText(graphics, hint, Font, new Rectangle(3, 0, ClientSize.Width - 4, ClientSize.Height),
                    Look.Gray, BackColor, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    // A slim scroll bar. It is only there while there is something to scroll.
    internal sealed class ScrollStrip : Control
    {
        private float whole, visible, place;
        private bool isInside;
        private int dragFrom = -1;
        private float dragPlace;

        public event Action<float> Moved;

        public ScrollStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.ScrollBar;
            Width = Look.Px(10);
        }

        public void Set(float whole, float visible, float place)
        {
            if (this.whole == whole && this.visible == visible && this.place == place) return;
            this.whole = whole;
            this.visible = visible;
            this.place = place;
            Invalidate();
        }

        private bool IsNeeded { get { return whole > visible + 1; } }
        private float ThumbLength { get { return Math.Min(Height, Math.Max(Look.Px(28), Height * visible / whole)); } }
        private float ThumbTop { get { return (Height - ThumbLength) * Math.Max(0, Math.Min(1, place / (whole - visible))); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Look.Page : Parent.BackColor);
            if (!IsNeeded) return;
            bool wide = isInside || dragFrom >= 0;
            float width = Look.Px(wide ? 6 : 3);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Look.FillRound(e.Graphics, new RectangleF(Width - width - 1, ThumbTop, width, ThumbLength - 1), width / 2, wide ? Look.Gray : Look.Mix(Look.Gray, Look.Page, 0.45f));
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); isInside = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); isInside = false; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !IsNeeded) return;
            if (e.Y < ThumbTop || e.Y > ThumbTop + ThumbLength) MoveTo((e.Y - ThumbLength / 2) / (Height - ThumbLength) * (whole - visible));
            dragFrom = e.Y;
            dragPlace = place;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragFrom >= 0 && Height > ThumbLength) MoveTo(dragPlace + (e.Y - dragFrom) * (whole - visible) / (Height - ThumbLength));
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragFrom = -1; Invalidate(); }

        private void MoveTo(float wanted)
        {
            place = Math.Max(0, Math.Min(wanted, whole - visible));
            Invalidate();
            if (Moved != null) Moved(place);
        }
    }

    // The texts from the phone, newest first. A click copies one; Show all is there when it is longer than its card.
    internal sealed class TextList : Control
    {
        private const int Lines = 3;
        private const int LongestPreview = 400;
        private const TextFormatFlags OneLine = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;

        private sealed class Row
        {
            public SavedText Saved;
            public string Preview;
            public bool IsCut;
            public int Top, Height, Width; // Width: what it was measured for
        }

        private readonly Font small = new Font("Segoe UI", 8.5f);
        private readonly Font icons = new Font(Look.Icons, 9);
        private readonly System.Windows.Forms.Timer copiedTimer = new System.Windows.Forms.Timer();
        private readonly ScrollStrip strip = new ScrollStrip();
        private readonly Motion motion;
        private List<Row> rows = new List<Row>();
        private Dictionary<SavedText, Row> known = new Dictionary<SavedText, Row>(); // measuring takes time, so it is done once
        private SavedText copied;
        private string emptyText = "";
        private int length, over = -1, selected = -1, mostHeight;
        private bool overShowAll;
        private float place, wantedPlace;

        public event Action<SavedText> CopyWanted;
        public event Action<SavedText> ShowWanted;

        public TextList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Look.Page;
            Font = new Font("Segoe UI", 9.75f);
            AccessibleName = "Texts from your phone";
            AccessibleRole = AccessibleRole.List;
            strip.Dock = DockStyle.Right;
            strip.Moved += delegate(float to)
            {
                place = wantedPlace = to;
                Invalidate();
            };
            Controls.Add(strip);
            motion = new Motion(delegate(double seconds)
            {
                place = Motion.Approach(place, wantedPlace, seconds, 16, 0.5f);
                ShowPlace();
                return place != wantedPlace;
            });
            copiedTimer.Interval = 1500;
            copiedTimer.Tick += delegate { ShowCopied(null); };
        }

        public static string DateLabel(DateTime time, DateTime now)
        {
            string clock = time.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (time.Date == now.Date) return "Today " + clock;
            if (time.Date == now.Date.AddDays(-1)) return "Yesterday " + clock;
            return time.ToString("d MMM yyyy", CultureInfo.InvariantCulture) + ", " + clock;
        }

        public int Count { get { return rows.Count; } }
        public string Describe(int index) { return DateLabel(rows[index].Saved.Time, DateTime.Now) + ": " + rows[index].Preview; }
        public SavedText SelectedText { get { return selected < 0 ? null : rows[selected].Saved; } }
        public int SelectedIndex { get { return selected; } }

        public void Fill(IList<SavedText> texts, string textWhenEmpty)
        {
            SavedText before = SelectedText;
            emptyText = textWhenEmpty;
            selected = over = -1;
            rows = new List<Row>(texts.Count);
            Dictionary<SavedText, Row> measured = new Dictionary<SavedText, Row>(texts.Count);
            length = 0;
            int width = RowWidth;
            mostHeight = TextRenderer.MeasureText("A" + new string('\n', Lines - 1) + "A", Font, new Size(width, int.MaxValue), FormatOf("A")).Height + 1;
            foreach (SavedText text in texts)
            {
                Row row;
                if (!known.TryGetValue(text, out row)) row = NewRow(text);
                if (row.Width != width) Measure(row, width);
                row.Top = length;
                length += row.Height + Look.Px(6);
                if (text == before) selected = rows.Count;
                rows.Add(row);
                measured[text] = row;
            }
            foreach (KeyValuePair<SavedText, Row> old in known) // a search leaves some out, but they come back
                if (!measured.ContainsKey(old.Key) && measured.Count < TextHistory.MostTexts) measured.Add(old.Key, old.Value);
            known = measured;
            if (length > 0) length -= Look.Px(6);
            wantedPlace = Limit(wantedPlace);
            place = Limit(place);
            ShowPlace();
        }

        // Says "Copied" on the card for a moment.
        public void ShowCopied(SavedText text)
        {
            copied = text;
            copiedTimer.Stop();
            if (text != null) copiedTimer.Start();
            Invalidate();
        }

        public void ScrollToTop() { ScrollTo(0); }

        private void ScrollTo(float to)
        {
            wantedPlace = Limit(to);
            if (Motion.IsWanted) motion.Start();
            else
            {
                place = wantedPlace;
                ShowPlace();
            }
        }

        private float Limit(float to) { return Math.Max(0, Math.Min(to, length - Height)); }

        private void ShowPlace()
        {
            strip.Set(length, Height, place);
            if (IsHandleCreated) SetOver(PointToClient(MousePosition));
            Invalidate();
        }

        private int RowWidth { get { return Math.Max(Look.Px(80), Width - strip.Width - Look.Px(2)); } }
        private int TextWidth { get { return RowWidth - 2 * Look.Px(12); } }
        private int HeadHeight { get { return small.Height + Look.Px(4); } }

        private static TextFormatFlags FormatOf(string text)
        {
            TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.EndEllipsis
                | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            return Look.IsRightToLeft(text) ? flags | TextFormatFlags.RightToLeft | TextFormatFlags.Right : flags;
        }

        private static Row NewRow(SavedText saved)
        {
            Row row = new Row();
            row.Saved = saved;
            row.Preview = saved.Text.Trim();
            if (row.Preview.Length > LongestPreview)
            {
                int length = LongestPreview;
                if (char.IsHighSurrogate(row.Preview[length - 1])) length--;
                row.Preview = row.Preview.Substring(0, length);
                row.IsCut = true;
            }
            return row;
        }

        private void Measure(Row row, int width)
        {
            int full = TextRenderer.MeasureText(row.Preview, Font, new Size(TextWidth, int.MaxValue), FormatOf(row.Preview)).Height;
            row.IsCut = row.Preview.Length < row.Saved.Text.Trim().Length || full > mostHeight + 2;
            row.Height = Look.Px(9) + HeadHeight + Look.Px(3) + Math.Min(full, mostHeight) + Look.Px(11);
            row.Width = width;
        }

        public Rectangle BoundsOf(int index)
        {
            return new Rectangle(0, rows[index].Top - (int)Math.Round(place), RowWidth, rows[index].Height);
        }

        public Rectangle ShowAllBounds(int index)
        {
            Rectangle bounds = BoundsOf(index);
            int copyWidth = TextRenderer.MeasureText("Copied", small, Size.Empty, OneLine).Width + Look.Px(22);
            int width = TextRenderer.MeasureText("Show all", small, Size.Empty, OneLine).Width + Look.Px(14);
            return new Rectangle(bounds.Right - Look.Px(12) - copyWidth - width, bounds.Top + Look.Px(5), width, HeadHeight + Look.Px(8));
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (rows.Count > 0 && rows[0].Width != RowWidth) Fill(rows.ConvertAll<SavedText>(delegate(Row r) { return r.Saved; }), emptyText);
            else ShowPlace();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            graphics.Clear(BackColor);
            if (rows.Count == 0)
            {
                TextRenderer.DrawText(graphics, emptyText, Font, Rectangle.Inflate(ClientRectangle, -Look.Px(28), -Look.Px(28)), Look.Gray,
                    TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
                return;
            }
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            for (int i = FirstVisible(); i < rows.Count && BoundsOf(i).Top < Height; i++) DrawRow(graphics, i);
        }

        private int FirstVisible()
        {
            int low = 0, high = rows.Count - 1;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (rows[middle].Top + rows[middle].Height < place) low = middle + 1;
                else high = middle;
            }
            return low;
        }

        private void DrawRow(Graphics graphics, int index)
        {
            Row row = rows[index];
            Rectangle bounds = BoundsOf(index);
            bool isOver = index == over, isCopied = row.Saved == copied;
            Color back = isOver ? Look.Raised : Look.Card;
            Look.FillRound(graphics, bounds, Look.Px(8), back);
            if (index == selected && Focused) Look.DrawRound(graphics, bounds, Look.Px(8), Look.Blue, Look.Px(1.5f));
            else Look.DrawRound(graphics, bounds, Look.Px(8), Look.Line, 1);

            Rectangle inside = new Rectangle(bounds.Left + Look.Px(12), bounds.Top + Look.Px(9), TextWidth, HeadHeight);
            TextRenderer.DrawText(graphics, DateLabel(row.Saved.Time, DateTime.Now), small, inside, Look.Gray, OneLine);

            string word = isCopied ? "Copied" : "Copy";
            Color color = isCopied ? Look.Green : isOver && !overShowAll ? Look.Blue : Look.Gray;
            int width = TextRenderer.MeasureText(word, small, Size.Empty, OneLine).Width;
            TextRenderer.DrawText(graphics, word, small, new Rectangle(inside.Right - width, inside.Top, width, inside.Height), color, OneLine);
            Look.DrawIcon(graphics, isCopied ? "\uE73E" : "\uE8C8", icons,
                new Rectangle(inside.Right - width - Look.Px(19), inside.Top + Look.Px(1), Look.Px(15), inside.Height), color);
            if (row.IsCut)
                TextRenderer.DrawText(graphics, "Show all", small, ShowAllBounds(index), isOver && overShowAll ? Look.Ink : Look.Blue,
                    OneLine | TextFormatFlags.HorizontalCenter);

            int top = inside.Bottom + Look.Px(3);
            TextRenderer.DrawText(graphics, row.Preview, Font, new Rectangle(inside.Left, top, TextWidth, Math.Min(mostHeight, bounds.Bottom - top)),
                Look.Ink, FormatOf(row.Preview));
        }

        private int RowAt(Point point)
        {
            if (rows.Count == 0 || !ClientRectangle.Contains(point)) return -1;
            for (int i = FirstVisible(); i < rows.Count && BoundsOf(i).Top <= point.Y; i++)
                if (BoundsOf(i).Contains(point)) return i;
            return -1;
        }

        private void SetOver(Point point)
        {
            int index = RowAt(point);
            bool showAll = index >= 0 && rows[index].IsCut && ShowAllBounds(index).Contains(point);
            if (index == over && showAll == overShowAll) return;
            over = index;
            overShowAll = showAll;
            Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); SetOver(e.Location); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetOver(new Point(-1, -1)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            selected = RowAt(e.Location);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int index = RowAt(e.Location);
            if (e.Button != MouseButtons.Left || index < 0 || index != selected) return; // moved off it: nothing is meant
            if (rows[index].IsCut && ShowAllBounds(index).Contains(e.Location)) ShowWanted(rows[index].Saved);
            else CopyWanted(rows[index].Saved);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollTo(wantedPlace - e.Delta / 120f * Look.Px(80));
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (selected < 0 && rows.Count > 0 && MouseButtons == MouseButtons.None) selected = 0;
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override bool IsInputKey(Keys key)
        {
            return key == Keys.Up || key == Keys.Down || key == Keys.Home || key == Keys.End || key == Keys.PageUp || key == Keys.PageDown
                || key == Keys.Enter || base.IsInputKey(key);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (rows.Count == 0) return;
            switch (e.KeyData)
            {
                case Keys.Up: Select(selected - 1); break;
                case Keys.Down: Select(selected + 1); break;
                case Keys.PageUp: Select(selected - 4); break;
                case Keys.PageDown: Select(selected + 4); break;
                case Keys.Home: Select(0); break;
                case Keys.End: Select(rows.Count - 1); break;
                case Keys.Enter: if (SelectedText != null) ShowWanted(SelectedText); break;
                case Keys.Space:
                case Keys.Control | Keys.C: if (SelectedText != null) CopyWanted(SelectedText); break;
                default: return;
            }
            e.Handled = true;
        }

        public void Select(int index)
        {
            selected = Math.Max(0, Math.Min(index, rows.Count - 1));
            Row row = rows[selected];
            if (row.Top < wantedPlace) ScrollTo(row.Top);
            else if (row.Top + row.Height > wantedPlace + Height) ScrollTo(row.Top + row.Height - Height);
            AccessibilityNotifyClients(AccessibleEvents.Focus, selected);
            Invalidate();
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new ListReader(this); }

        // What a screen reader is told.
        private sealed class ListReader : ControlAccessibleObject
        {
            private readonly TextList list;
            public ListReader(TextList list) : base(list) { this.list = list; }
            public override int GetChildCount() { return list.rows.Count; }
            public override AccessibleObject GetChild(int index) { return index >= 0 && index < list.rows.Count ? new RowReader(list, index) : null; }
            public override AccessibleObject GetFocused() { return list.Focused && list.selected >= 0 ? GetChild(list.selected) : null; }
        }

        private sealed class RowReader : AccessibleObject
        {
            private readonly TextList list;
            private readonly int index;
            public RowReader(TextList list, int index)
            {
                this.list = list;
                this.index = index;
            }
            private bool IsThere { get { return index < list.rows.Count; } }
            public override string Name { get { return IsThere ? list.Describe(index) : ""; } set { } }
            public override AccessibleRole Role { get { return AccessibleRole.ListItem; } }
            public override AccessibleObject Parent { get { return list.AccessibilityObject; } }
            public override Rectangle Bounds { get { return IsThere ? list.RectangleToScreen(list.BoundsOf(index)) : Rectangle.Empty; } }
            public override string DefaultAction { get { return "Copy"; } }
            public override void DoDefaultAction() { if (IsThere) list.CopyWanted(list.rows[index].Saved); }
            public override AccessibleStates State
            {
                get
                {
                    AccessibleStates state = AccessibleStates.Selectable | AccessibleStates.Focusable;
                    return index == list.selected ? state | AccessibleStates.Selected | (list.Focused ? AccessibleStates.Focused : 0) : state;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                motion.Dispose();
                copiedTimer.Dispose();
                small.Dispose();
                icons.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // What the window needs from the rest of the program.
    internal interface IWindowHost
    {
        void SendText(string text, Action<Report> done); // "done" is called on the main thread
        void SendClipboard();
        void ChooseFiles();
        void OpenFolder();
        bool IsPinned { get; set; }
        bool HasShortcut { get; }
    }

    // The panel above the pill. Closing only hides it, so that it opens at once and keeps what was typed.
    internal sealed class MainWindow : Form
    {
        private const double OpenSeconds = 0.16, CloseSeconds = 0.10;
        private const int MostLines = 6;

        private readonly TextHistory history;
        private readonly IWindowHost host;
        private readonly Shade shade = new Shade();
        private readonly Motion motion;
        private readonly ToolTip tips = new ToolTip();
        private readonly System.Windows.Forms.Timer clearTimer = new System.Windows.Forms.Timer();

        private readonly Label title = NewLabel("PhoneSend", Look.Ink, 11.5f, FontStyle.Bold);
        private readonly Label connectionLabel = NewLabel("", Look.Gray, 9, FontStyle.Regular);
        private readonly RoundButton pinButton = new RoundButton("Keep open", "\uE718", ButtonKind.Quiet, true);
        private readonly RoundButton closeButton = new RoundButton("Close", "\uE8BB", ButtonKind.Quiet, true);
        private readonly CardPanel sendCard = new CardPanel();
        private readonly HintBox textBox = new HintBox("Type a text for your phone");
        private readonly RoundButton filesButton = new RoundButton("Send files", "\uE723", ButtonKind.Quiet, true);
        private readonly RoundButton clipboardButton = new RoundButton("Send clipboard", "\uE77F", ButtonKind.Quiet, false);
        private readonly RoundButton sendButton = new RoundButton("Send", ButtonKind.Main);
        private readonly Label resultLabel = NewLabel("", Look.Gray, 9, FontStyle.Regular);
        private readonly Label listTitle = NewLabel("From your phone", Look.Ink, 10.5f, FontStyle.Bold);
        private readonly CardPanel searchCard = new CardPanel();
        private readonly HintBox searchBox = new HintBox("Search");
        private readonly TextList list = new TextList();
        private readonly RoundButton folderButton = new RoundButton("Open files", "\uED25", ButtonKind.Quiet, false);
        private readonly RoundButton clearButton = new RoundButton("Clear all", "\uE74D", ButtonKind.Quiet, false);

        // Shown over the list for one long text.
        private readonly Panel reader = new Panel();
        private readonly RoundButton backButton = new RoundButton("Back", "\uE72B", ButtonKind.Quiet, false);
        private readonly RoundButton copyButton = new RoundButton("Copy", ButtonKind.Main);
        private readonly CardPanel readerCard = new CardPanel();
        private readonly HintBox readerBox = new HintBox("");
        private readonly ScrollStrip readerStrip = new ScrollStrip();
        private SavedText readerText;

        private Rectangle rest;   // where it is once it is open
        private float shown;      // 0: closed, 1: open
        private bool isOpening, isStale;
        private readonly Stopwatch sinceLeft = new Stopwatch(); // runs since a click elsewhere closed it
        private int held;         // above 0 while a dialog of its own is open

        public MainWindow(TextHistory history, IWindowHost host, string connection)
        {
            this.history = history;
            this.host = host;
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None; // everything here is measured with Look.Px
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            Text = "PhoneSend";
            Icon = AppIcon.Load(SystemInformation.IconSize);
            BackColor = Look.Page;
            Font = new Font("Segoe UI", 10);
            Size = new Size(Look.Px(384), Look.Px(590));

            textBox.Multiline = true;
            textBox.AcceptsReturn = true;
            connectionLabel.AutoEllipsis = true;
            connectionLabel.AutoSize = false;
            resultLabel.AccessibleRole = AccessibleRole.StatusBar;
            sendCard.Controls.AddRange(new Control[] { textBox, filesButton, clipboardButton, sendButton });
            searchCard.Controls.Add(searchBox);

            readerBox.Multiline = true;
            readerBox.ReadOnly = true;
            readerBox.MaxLength = 0;
            readerBox.AccessibleName = "Text from your phone";
            readerStrip.BackColor = Look.Card;
            readerCard.Controls.AddRange(new Control[] { readerBox, readerStrip });
            reader.BackColor = Look.Page;
            reader.Visible = false;
            reader.Controls.AddRange(new Control[] { backButton, copyButton, readerCard });

            Controls.AddRange(new Control[] { reader, sendCard, resultLabel, listTitle, searchCard, list, folderButton, clearButton, title, connectionLabel, pinButton, closeButton });

            closeButton.SetIconSize(8);
            tips.SetToolTip(sendButton, "Ctrl+Enter");
            tips.SetToolTip(filesButton, "Send files");
            tips.SetToolTip(clipboardButton, host.HasShortcut ? "Sends what you copied. Ctrl+Alt+C does the same in every program." : "Sends what you copied.");
            tips.SetToolTip(folderButton, "Opens the folder with the photos and files from your phone");
            tips.SetToolTip(pinButton, "Keep this window open");
            tips.SetToolTip(closeButton, "Close (Esc)");

            sendButton.Click += delegate { Send(); };
            clipboardButton.Click += delegate { host.SendClipboard(); };
            filesButton.Click += delegate
            {
                held++;
                try { host.ChooseFiles(); }
                finally { held--; }
            };
            folderButton.Click += delegate { host.OpenFolder(); };
            clearButton.Click += delegate { ClearAll(); };
            closeButton.Click += delegate { Dismiss(); };
            pinButton.Click += delegate
            {
                host.IsPinned = !host.IsPinned;
                pinButton.IsOn = host.IsPinned;
            };
            backButton.Click += delegate { CloseReader(); };
            copyButton.Click += delegate
            {
                Copy(readerText);
                CloseReader();
            };
            readerStrip.Moved += delegate(float to) { readerBox.ScrollLines((int)Math.Round(to) - readerBox.FirstLine); };
            readerBox.MouseWheel += delegate { BeginInvoke((MethodInvoker)ShowReaderPlace); };
            readerBox.KeyUp += delegate { ShowReaderPlace(); };
            searchBox.TextChanged += delegate { ShowTexts(); };
            list.CopyWanted += Copy;
            list.ShowWanted += OpenReader;
            textBox.TextChanged += delegate { Arrange(); };
            textBox.KeyDown += delegate(object source, KeyEventArgs e)
            {
                if (e.KeyData != (Keys.Control | Keys.Enter)) return;
                e.SuppressKeyPress = true;
                Send();
            };
            foreach (Control part in new Control[] { this, title, connectionLabel }) part.MouseDown += DragWindow;
            clearTimer.Interval = 4000;
            clearTimer.Tick += delegate { AskClear(false); };

            motion = new Motion(Step);
            pinButton.IsOn = host.IsPinned;
            clipboardButton.TabIndex = 1;
            ShowConnection(connection);
            ResumeLayout(false);
            Arrange();
            ShowTexts();
        }

        private static Label NewLabel(string text, Color color, float size, FontStyle style)
        {
            Label label = new Label();
            label.Text = text;
            label.ForeColor = color;
            label.Font = new Font("Segoe UI", size, style);
            label.AutoSize = true;
            label.UseMnemonic = false;
            return label;
        }

        // ---- layout

        private void Arrange()
        {
            int edge = Look.Px(14), inner = ClientSize.Width - 2 * edge;
            title.Location = new Point(edge - Look.Px(2), Look.Px(11));
            closeButton.Location = new Point(ClientSize.Width - Look.Px(8) - closeButton.Width, Look.Px(10));
            pinButton.Location = new Point(closeButton.Left - pinButton.Width - Look.Px(2), closeButton.Top);
            connectionLabel.SetBounds(edge - Look.Px(2), title.Bottom, pinButton.Left - edge, connectionLabel.Font.Height + Look.Px(2));

            int line = textBox.Font.Height, lines = Math.Max(2, Math.Min(MostLines, textBox.LineCount));
            int pad = Look.Px(11), boxHeight = lines * line + Look.Px(2);
            sendCard.SetBounds(edge, connectionLabel.Bottom + Look.Px(10), inner, pad + boxHeight + Look.Px(6) + sendButton.Height + Look.Px(7));
            textBox.SetBounds(pad, pad, inner - 2 * pad, boxHeight);
            sendButton.Location = new Point(inner - Look.Px(7) - sendButton.Width, sendCard.Height - Look.Px(7) - sendButton.Height);
            filesButton.Location = new Point(Look.Px(5), sendButton.Top);
            clipboardButton.Location = new Point(filesButton.Right + Look.Px(2), sendButton.Top);

            resultLabel.MaximumSize = new Size(inner, resultLabel.Font.Height * 4);
            resultLabel.Location = new Point(edge - Look.Px(1), sendCard.Bottom + Look.Px(6));
            int top = Math.Max(resultLabel.Text.Length > 0 ? resultLabel.Bottom : 0, sendCard.Bottom + Look.Px(6)) + Look.Px(10);

            int searchHeight = searchBox.PreferredHeight + Look.Px(12);
            searchCard.SetBounds(ClientSize.Width - edge - Look.Px(150), top, Look.Px(150), searchHeight);
            searchBox.SetBounds(Look.Px(10), Look.Px(6), searchCard.Width - Look.Px(20), searchBox.PreferredHeight);
            listTitle.Location = new Point(edge - Look.Px(2), top + (searchHeight - listTitle.Height) / 2);

            int bottom = ClientSize.Height - Look.Px(8) - folderButton.Height;
            folderButton.Location = new Point(Look.Px(8), bottom);
            clearButton.Location = new Point(ClientSize.Width - Look.Px(8) - clearButton.Width, bottom);
            int listTop = searchCard.Bottom + Look.Px(9);
            list.SetBounds(edge, listTop, inner + Look.Px(10), Math.Max(Look.Px(60), bottom - Look.Px(8) - listTop));

            reader.SetBounds(0, sendCard.Top, ClientSize.Width, ClientSize.Height - sendCard.Top);
            backButton.Location = new Point(Look.Px(8), 0);
            copyButton.Location = new Point(reader.Width - edge - copyButton.Width, 0);
            readerCard.SetBounds(edge, backButton.Bottom + Look.Px(8), inner, reader.Height - backButton.Bottom - Look.Px(8) - edge);
            readerStrip.SetBounds(inner - Look.Px(13), Look.Px(8), Look.Px(10), readerCard.Height - Look.Px(16));
            readerBox.SetBounds(Look.Px(12), Look.Px(10), readerStrip.Left - Look.Px(16), readerCard.Height - Look.Px(20));
        }

        // ---- opening and closing

        public bool IsOpen { get { return Visible && isOpening; } }
        public bool WasJustLeft { get { return sinceLeft.IsRunning && sinceLeft.ElapsedMilliseconds < 400; } }
        public bool HasDraft { get { return textBox.TextLength > 0; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= Native.LayeredStyle | Native.ToolStyle; // see-through while it fades; not in Alt+Tab
                return parameters;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetOpacity(shown);
            Native.SetOwner(Handle, shade.Handle); // keeps the shadow right behind this window
        }

        // The corners have a color of their own that Windows leaves out, so the round shape behind them is seen.
        // It is almost the color of the page, so that no edge shows.
        private static Color Corner { get { return Color.FromArgb(Look.Page.R, Look.Page.G, Look.Page.B ^ 1); } }

        private void SetOpacity(float part)
        {
            Native.SetLayeredWindowAttributes(Handle, ColorTranslator.ToWin32(Corner), (byte)Math.Round(part * 255), 3);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Corner);
            using (SolidBrush page = new SolidBrush(BackColor))
            using (GraphicsPath outline = Look.Round(new RectangleF(0, 0, Width, Height), Look.Px(12) - 1)) e.Graphics.FillPath(page, outline);
        }

        // Opens above (or beside) the pill, or near the clock when "from" is empty.
        public void OpenFrom(Rectangle from)
        {
            Rectangle area = from.IsEmpty ? Screen.FromPoint(Cursor.Position).WorkingArea : Screen.FromRectangle(from).WorkingArea;
            int gap = Look.Px(12);
            int x = from.IsEmpty ? area.Right - Width - gap : from.Left + (from.Width - Width) / 2;
            int y = Math.Min(from.IsEmpty ? area.Bottom : from.Top, area.Bottom) - Height - gap;
            if (!from.IsEmpty && from.Top < area.Top + area.Height / 2) y = Math.Max(area.Top, from.Bottom) + gap; // a bar at the top
            rest = new Rectangle(Math.Max(area.Left + gap, Math.Min(x, area.Right - Width - gap)),
                Math.Max(area.Top, Math.Min(y, area.Bottom - Height - gap)), Width, Height);
            if (isStale) FillList();
            isOpening = true;
            if (!Visible)
            {
                shown = Motion.IsWanted ? 0 : 1;
                Place();
                shade.Show(Size);
                Show();
                Update(); // everything is drawn before the first of it is seen
            }
            Activate();
            if (!reader.Visible) textBox.Focus();
            motion.Start();
        }

        public void Dismiss()
        {
            if (!Visible) return;
            isOpening = false;
            if (Motion.IsWanted) motion.Start();
            else Finish();
        }

        private bool Step(double seconds)
        {
            shown = Math.Max(0, Math.Min(1, shown + (float)(isOpening ? seconds / OpenSeconds : -seconds / CloseSeconds)));
            Place();
            if (shown == 0) Finish();
            return shown != (isOpening ? 1 : 0);
        }

        private void Finish()
        {
            shown = 0;
            Hide();
            shade.Hide();
            if (sendButton.Enabled) ShowResult("", Look.Gray); // old news the next time
            AskClear(false);
            CloseReader();
        }

        private void Place()
        {
            float eased = 1 - (1 - shown) * (1 - shown) * (1 - shown);
            Location = new Point(rest.X, rest.Y + (int)Math.Round((1 - eased) * Look.Px(12)));
            if (IsHandleCreated) SetOpacity(eased);
            shade.Place(Location, (byte)Math.Round(eased * 255));
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (shown == 1) shade.Place(Location, 255); // dragged
        }

        private void DragWindow(object source, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            Native.ReleaseCapture();
            Native.SendMessage(Handle, 0x00A1, (IntPtr)2, IntPtr.Zero); // as if it had a title bar
            rest.Location = Location;
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (held > 0 || host.IsPinned || !IsOpen) return;
            sinceLeft.Restart();
            Dismiss();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) // Alt+F4
            {
                e.Cancel = true;
                Dismiss();
            }
            base.OnFormClosing(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyData != Keys.Escape) return;
            e.SuppressKeyPress = true;
            if (reader.Visible) CloseReader();
            else Dismiss();
        }

        // ---- content

        public void ShowConnection(string text)
        {
            connectionLabel.Text = "\u25CF  " + text;
            connectionLabel.ForeColor = text == Receiver.Connected ? Look.Green : Look.Orange;
            tips.SetToolTip(connectionLabel, text);
        }

        public void ShowTexts()
        {
            isStale = !Visible && list.Count > 0; // then it is done when the window opens
            if (!isStale) FillList();
        }

        private void FillList()
        {
            isStale = false;
            SavedText[] all = history.All();
            string wanted = searchBox.Text.Trim();
            SavedText[] found = Array.FindAll(all, delegate(SavedText t) { return t.Text.IndexOf(wanted, StringComparison.CurrentCultureIgnoreCase) >= 0; });
            list.Fill(found, all.Length == 0 ? "No texts yet. Send one to your bot in Telegram and it appears here." : "No text contains \"" + wanted + "\".");
            clearButton.Enabled = all.Length > 0;
        }

        public void ShowReport(Report report)
        {
            ShowResult(report.IsProblem ? report.Title + ". " + report.Text : report.Title, report.IsProblem ? Look.Red : Look.Green);
        }

        private void ShowResult(string text, Color color)
        {
            resultLabel.Text = text;
            resultLabel.ForeColor = color;
            Arrange();
        }

        private void Send()
        {
            if (!sendButton.Enabled) return; // still sending
            if (string.IsNullOrWhiteSpace(textBox.Text))
            {
                ShowResult("Type a text first.", Look.Red);
                textBox.Focus();
                return;
            }
            sendButton.Enabled = false;
            textBox.ReadOnly = true;
            textBox.BackColor = Look.Card; // a box that cannot be written in would turn gray
            ShowResult("Sending...", Look.Gray);
            host.SendText(textBox.Text, ShowSent);
        }

        // The text stays in the box when it could not be sent.
        private void ShowSent(Report report)
        {
            sendButton.Enabled = true;
            textBox.ReadOnly = false;
            if (!report.IsProblem) textBox.Clear();
            ShowReport(report);
        }

        private void Copy(SavedText text)
        {
            Incoming item = new Incoming();
            item.Text = text.Text;
            try
            {
                ClipboardAccess.Write(item);
                list.ShowCopied(text);
            }
            catch (ExternalException) { ShowResult("Another program is blocking the clipboard. Try again.", Look.Red); }
        }

        private void OpenReader(SavedText text)
        {
            readerText = text;
            readerBox.RightToLeft = Look.IsRightToLeft(text.Text) ? RightToLeft.Yes : RightToLeft.No;
            readerBox.BackColor = Look.Card;
            readerBox.Text = text.Text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            readerBox.Select(0, 0);
            ShowReader(true);
            copyButton.Focus();
            ShowReaderPlace();
        }

        // Instead of the rest, so that the Tab key does not wander to something that is covered.
        private void ShowReader(bool show)
        {
            SuspendLayout();
            foreach (Control part in new Control[] { sendCard, resultLabel, listTitle, searchCard, list, folderButton, clearButton }) part.Visible = !show;
            reader.Visible = show;
            ResumeLayout(false);
        }

        private void ShowReaderPlace()
        {
            readerStrip.Set(readerBox.LineCount, readerBox.Height / (float)readerBox.Font.Height, readerBox.FirstLine);
        }

        private void CloseReader()
        {
            if (!reader.Visible) return;
            ShowReader(false);
            readerBox.Clear();
            readerText = null;
            list.Focus();
        }

        // The first click asks, the second one within a few seconds deletes.
        private void ClearAll()
        {
            if (!clearTimer.Enabled)
            {
                AskClear(true);
                return;
            }
            AskClear(false);
            try
            {
                history.Clear();
                searchBox.Clear();
                ShowResult("All saved texts are deleted. They are still in the Telegram chat.", Look.Green);
            }
            catch (LocalFileException e) { ShowResult(e.Message, Look.Red); }
            ShowTexts();
        }

        private void AskClear(bool ask)
        {
            clearTimer.Enabled = ask;
            clearButton.Text = ask ? "Delete all? Click again" : "Clear all";
            clearButton.Special = ask ? Look.Red : Color.Empty;
            Arrange();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                motion.Dispose();
                clearTimer.Dispose();
                tips.Dispose();
            }
            base.Dispose(disposing);
            if (disposing) shade.Dispose();
        }

        // The round edge and the soft shadow, on a see-through window of its own behind the panel.
        private sealed class Shade : LayeredWindow
        {
            private LayeredSurface surface;

            public Shade() : base("PhoneSend shadow", true) { }

            private static int Around { get { return Look.Px(18); } }

            public void Show(Size size)
            {
                if (surface == null)
                {
                    surface = new LayeredSurface(size.Width + 2 * Around + 2, size.Height + 2 * Around + 2);
                    RectangleF body = new RectangleF(Around, Around, size.Width + 2, size.Height + 2);
                    for (int i = Around - Look.Px(3); i > 0; i--)
                    {
                        float strength = 1 - i / (float)(Around - Look.Px(3));
                        RectangleF ring = RectangleF.Inflate(body, i, i);
                        ring.Offset(0, Look.Px(3));
                        using (GraphicsPath path = Look.Round(ring, Look.Px(12) + i))
                        using (Pen pen = new Pen(Color.FromArgb((int)(46 * strength * strength), 0, 0, 0), 2)) surface.Graphics.DrawPath(pen, path);
                    }
                    Look.FillRound(surface.Graphics, body, Look.Px(12), Look.Page);
                    Look.DrawRound(surface.Graphics, body, Look.Px(12), Look.Line, 1);
                }
                SetShown(true);
            }

            public new void Hide() { SetShown(false); }

            public void Place(Point window, byte opacity)
            {
                if (surface != null) Present(surface, new Point(window.X - Around - 1, window.Y - Around - 1), opacity);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && surface != null) surface.Dispose();
                base.Dispose(disposing);
            }
        }
    }

    // ----------------------------------------------------------- Taskbar pill

    internal static class Native
    {
        public const int LayeredStyle = 0x00080000, ToolStyle = 0x80, TopmostStyle = 0x8, NoActivateStyle = 0x08000000, ClickThroughStyle = 0x20;
        public const uint NoSize = 0x1, NoMove = 0x2, NoOrder = 0x4, NoActivate = 0x10, DoNotWait = 0x4000;
        public static readonly IntPtr Topmost = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        public struct Box
        {
            public int Left, Top, Right, Bottom;
            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
            public Rectangle Rectangle { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Pair { public int X, Y; public Pair(int x, int y) { X = x; Y = y; } }

        [StructLayout(LayoutKind.Sequential)]
        private struct ScreenFacts { public int Size; public Box Whole, Work; public uint Flags; }

        [StructLayout(LayoutKind.Sequential)]
        public struct PointerWatch { public int Size; public uint Flags; public IntPtr Window; public uint RestTime; }

        [DllImport("user32.dll")]
        public static extern bool TrackMouseEvent(ref PointerWatch watch);

        [StructLayout(LayoutKind.Sequential)]
        public struct Blend { public byte Operation, Flags, Opacity, Format; }

        [StructLayout(LayoutKind.Sequential)]
        public struct BitmapHead
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
        }

        public delegate bool WindowFound(IntPtr window, IntPtr data);
        public delegate void WindowEvent(IntPtr hook, uint what, IntPtr window, int item, int child, uint thread, uint time);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string type, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string title);
        [DllImport("user32.dll")] public static extern bool EnumWindows(WindowFound found, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int size);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Box box);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint which);
        [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr window);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr window, uint which);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] public static extern int SetWindowLong(IntPtr window, int index, int value);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int how);
        [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr window, ref Pair point);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Pair point, uint otherwise);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr screen, ref ScreenFacts facts);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr window, int message, IntPtr a, IntPtr b);
        [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr window, int key, byte opacity, int flags);
        [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Pair place, ref Pair size, IntPtr source, ref Pair from, int key, ref Blend blend, int flags);
        [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, IntPtr place, ref Pair size, IntPtr source, ref Pair from, int key, ref Blend blend, int flags);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint from, uint to, IntPtr module, WindowEvent happened, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] public static extern bool SystemParametersInfo(uint action, uint number, out bool value, uint change);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr context);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr context);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr context);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr context, IntPtr thing);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr thing);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr context, ref BitmapHead head, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);

        public static string ClassOf(IntPtr window)
        {
            StringBuilder text = new StringBuilder(256);
            GetClassName(window, text, text.Capacity);
            return text.ToString();
        }

        // Shown, together with the windows that it lies in. Windows' own answer also asks for the desktop, and that one
        // is never shown on the hidden desktop of the tests.
        public static bool IsWindowVisible(IntPtr window)
        {
            const int VisibleStyle = 0x10000000;
            IntPtr desktop = GetDesktopWindow();
            for (int depth = 0; window != IntPtr.Zero && window != desktop && depth < 50; depth++)
            {
                if ((GetWindowLong(window, -16) & VisibleStyle) == 0) return false;
                window = GetAncestor(window, 1);
            }
            return true;
        }

        // The main screen, or its part without the taskbar, in the measure of this thread. Windows Forms keeps one answer
        // for all threads, which is wrong for the pill after a change of the scaling.
        public static Rectangle MainScreen(bool withoutBar)
        {
            ScreenFacts facts = new ScreenFacts();
            facts.Size = Marshal.SizeOf(typeof(ScreenFacts));
            GetMonitorInfo(MonitorFromPoint(new Pair(0, 0), 1), ref facts);
            return (withoutBar ? facts.Work : facts.Whole).Rectangle;
        }

        public static bool TryGetBox(IntPtr window, out Box box)
        {
            box = new Box();
            return window != IntPtr.Zero && GetWindowRect(window, out box) && box.Width > 0 && box.Height > 0;
        }

        // The file name of the program that a window belongs to, without its ending.
        public static string ProgramOf(IntPtr window)
        {
            uint id;
            GetWindowThreadProcessId(window, out id);
            IntPtr process = OpenProcess(0x1000, false, id); // may only ask for the name
            if (process == IntPtr.Zero) return "";
            try
            {
                int size = 1024;
                StringBuilder name = new StringBuilder(size);
                return QueryFullProcessImageName(process, 0, name, ref size) ? Path.GetFileNameWithoutExtension(name.ToString()) : "";
            }
            finally { CloseHandle(process); }
        }

        public static void SetOwner(IntPtr window, IntPtr owner)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr(window, -8, owner);
            else SetWindowLong(window, -8, owner.ToInt32());
        }
    }

    // A picture in which every point has its own transparency.
    internal sealed class LayeredSurface : IDisposable
    {
        public readonly int Width, Height;
        public readonly Graphics Graphics;
        public readonly Bitmap Bitmap;
        internal readonly IntPtr Context;
        internal readonly IntPtr Points; // the picture itself, four bytes each
        private readonly IntPtr picture, before;

        public LayeredSurface(int width, int height)
        {
            Width = width;
            Height = height;
            Native.BitmapHead head = new Native.BitmapHead();
            head.Size = 40;
            head.Width = width;
            head.Height = -height;
            head.Planes = 1;
            head.BitCount = 32;
            IntPtr bits;
            Context = Native.CreateCompatibleDC(IntPtr.Zero);
            picture = Native.CreateDIBSection(Context, ref head, 0, out bits, IntPtr.Zero, 0);
            Points = bits;
            if (picture == IntPtr.Zero)
            {
                Native.DeleteDC(Context);
                throw new OutOfMemoryException("Windows has no room for a picture of " + width + " x " + height + ".");
            }
            before = Native.SelectObject(Context, picture);
            Bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits);
            Graphics = Graphics.FromImage(Bitmap);
            Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        public void Dispose()
        {
            Graphics.Dispose();
            Bitmap.Dispose();
            Native.SelectObject(Context, before);
            Native.DeleteObject(picture);
            Native.DeleteDC(Context);
        }
    }

    // A window without a frame that shows a LayeredSurface and never takes the keyboard.
    internal class LayeredWindow : Control
    {
        private readonly bool clickThrough;
        private IntPtr inside; // the window of another program that it lives in, if any
        private bool isShown, isLost;

        public LayeredWindow(string title, bool clickThrough)
        {
            this.clickThrough = clickThrough;
            Text = title;
            SetStyle(ControlStyles.Selectable, false);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.Style = unchecked((int)0x84000000); // a window of its own, not visible yet
                parameters.ExStyle = Native.LayeredStyle | Native.ToolStyle | Native.TopmostStyle | Native.NoActivateStyle
                    | (clickThrough ? Native.ClickThroughStyle : 0);
                parameters.Parent = IntPtr.Zero;
                parameters.X = parameters.Y = parameters.Width = parameters.Height = 0;
                return parameters;
            }
        }

        public bool IsShown { get { return isShown; } }

        // False once Explorer ended: that takes the window along, or leaves it in a taskbar that is no longer there.
        // Asking for Handle then would silently make a new window.
        public bool IsAlive
        {
            get { return !isLost && (!IsHandleCreated || Native.IsWindow(Handle)) && (inside == IntPtr.Zero || Native.IsWindow(inside)); }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            base.OnHandleDestroyed(e);
            isLost = true;
        }


        public void SetShown(bool shown)
        {
            if (shown == isShown) return;
            isShown = shown;
            Native.ShowWindow(Handle, shown ? 8 : 0); // without activating it
        }

        // Moves into a window of another program, such as the taskbar, or with zero out of it. Returns false when Windows refuses.
        public bool LiveIn(IntPtr parent)
        {
            if (parent == inside) return true;
            const int VisibleStyle = 0x10000000;
            int visible = Native.GetWindowLong(Handle, -16) & VisibleStyle;
            int alone = unchecked((int)0x84000000) | visible;
            if (parent != IntPtr.Zero)
            {
                Native.SetWindowLong(Handle, -16, 0x44000000 | visible); // a child that leaves its neighbours alone
                if (Native.SetParent(Handle, parent) == IntPtr.Zero)
                {
                    Native.SetWindowLong(Handle, -16, alone);
                    return false;
                }
            }
            else
            {
                Native.SetParent(Handle, IntPtr.Zero);
                Native.SetWindowLong(Handle, -16, alone);
            }
            inside = parent;
            Native.SetWindowPos(Handle, parent != IntPtr.Zero ? IntPtr.Zero : Native.Topmost, 0, 0, 0, 0, Native.NoMove | Native.NoSize | Native.NoActivate);
            return true;
        }

        // "place" is on the screen, also while it lives in another window.
        public void Present(LayeredSurface surface, Point place, byte opacity)
        {
            surface.Graphics.Flush(FlushIntention.Sync);
            Native.Pair at = new Native.Pair(place.X, place.Y), size = new Native.Pair(surface.Width, surface.Height), from = new Native.Pair(0, 0);
            Native.Blend blend = new Native.Blend();
            blend.Opacity = opacity;
            blend.Format = 1;
            if (inside == IntPtr.Zero)
            {
                Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref at, ref size, surface.Context, ref from, 0, ref blend, 2);
                return;
            }
            if (!BarApi.At(Handle, place.X, place.Y, size.X, size.Y))
            {
                Native.ScreenToClient(inside, ref at);
                Native.SetWindowPos(Handle, IntPtr.Zero, at.X, at.Y, size.X, size.Y, Native.NoOrder | Native.NoActivate);
            }
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, surface.Context, ref from, 0, ref blend, 2);
        }

        // To another place on the screen, without drawing anything.
        public void MoveTo(Point place)
        {
            Native.Pair at = new Native.Pair(place.X, place.Y);
            if (inside != IntPtr.Zero) Native.ScreenToClient(inside, ref at);
            Native.SetWindowPos(Handle, IntPtr.Zero, at.X, at.Y, 0, 0, Native.NoSize | Native.NoOrder | Native.NoActivate);
        }

        protected virtual bool Hear(ref Message m) { return false; }

        // Windows Forms has just asked Windows to say when the pointer rests here. When the pointer only passes by, to
        // another window inside the taskbar, the timer for that never ends, nine times a second. Nobody needs it here.
        protected override void OnMouseEnter(EventArgs e)
        {
            Native.PointerWatch watch = new Native.PointerWatch();
            watch.Size = Marshal.SizeOf(typeof(Native.PointerWatch));
            watch.Flags = 0x80000001; // give up, resting only
            watch.Window = Handle;
            Native.TrackMouseEvent(ref watch);
            base.OnMouseEnter(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (Hear(ref m)) return;
            const int MouseActivate = 0x0021, ContextMenu = 0x007B;
            if (m.Msg == MouseActivate) m.Result = (IntPtr)3; // a click must not take the keyboard from the program in use
            else if (m.Msg == ContextMenu) return; // follows a right click; Windows would hand it on to the taskbar, which then opens its own menu
            else base.WndProc(ref m);
        }
    }

    // One kind of bar that the pill can sit on. All measures are points on the screen.
    internal abstract class PillBar
    {
        public float Scale = 1;

        public int Px(float size) { return (int)Math.Round(size * Scale); }

        public abstract bool IsThere { get; }
        public virtual IntPtr Inside { get { return IntPtr.Zero; } } // the window that the pill lives in
        public virtual bool OnlyRing { get { return false; } }       // no room for words
        public abstract int Height { get; }
        // Where a pill of this width goes. Returns false when there is no room or the bar is hidden.
        public abstract bool Place(BarPlace spot, int width, IntPtr pill, out Point place);
        public virtual void Raise(IntPtr pill) { }

        internal static Func<IntPtr, uint> DpiOfWindow = Native.GetDpiForWindow; // the tests change the scaling with it

        protected static float ScaleOf(IntPtr window)
        {
            try
            {
                uint dpi = DpiOfWindow(window);
                if (dpi > 0) return dpi / 96f;
            }
            catch (EntryPointNotFoundException) { } // before Windows 10 1607
            using (Graphics graphics = Graphics.FromHwnd(IntPtr.Zero)) return graphics.DpiX / 96;
        }

        // A film or a game that fills the screen is not disturbed.
        protected static bool IsFullScreenInFront()
        {
            IntPtr window = Native.GetForegroundWindow();
            if (window == IntPtr.Zero) return false;
            string type = Native.ClassOf(window);
            // The desktop, the bars, and Alt+Tab or Task View, which fill the screen only for a moment.
            if (type == "Progman" || type == "WorkerW" || type == "Shell_TrayWnd" || type == "MultitaskingViewFrame"
                || type == "XamlExplorerHostIslandWindow" || type == "ForegroundStaging" || type.StartsWith("rustyfiles.", StringComparison.Ordinal)) return false;
            const int CaptionStyle = 0x00C00000;
            // With a bar that hides itself an ordinary maximized window covers the whole screen too.
            if (Native.IsZoomed(window) && (Native.GetWindowLong(window, -16) & CaptionStyle) == CaptionStyle) return false;
            Native.Box box;
            Rectangle screen = Native.MainScreen(false);
            return Native.TryGetBox(window, out box) && box.Rectangle.Contains(screen);
        }
    }

    // The taskbar of Windows. On Windows 10 the pill lives inside it and so is always there, whatever the bar does; on
    // Windows 11, and on a bar at the side of the screen, it lies on top. BarPlace finds the place along the bar.
    internal sealed class WindowsTaskbar : PillBar
    {
        private readonly IntPtr tray;
        private Native.Box box; // where it is now; Place reads it again
        // As the pill was drawn for it. The taskbar can change just before a Place, and a look at the box would hide that.
        private readonly bool isUpright;
        private readonly int height;

        private WindowsTaskbar(IntPtr tray)
        {
            this.tray = tray;
            Scale = ScaleOf(tray);
            Native.TryGetBox(tray, out box);
            isUpright = box.Height > box.Width;
            height = isUpright ? Px(40) : BarMap.HeightOn(box.Height, Scale);
        }

        // Null while there is no taskbar.
        public static WindowsTaskbar Find()
        {
            IntPtr tray = BarMap.FindTray();
            Native.Box box;
            return Native.TryGetBox(tray, out box) ? new WindowsTaskbar(tray) : null;
        }

        private bool IsUpright { get { return isUpright; } }
        public override IntPtr Inside { get { return IsUpright || BarMap.Windows11 ? IntPtr.Zero : tray; } }
        public override bool OnlyRing { get { return IsUpright; } }
        public override bool IsThere { get { return Native.IsWindow(tray) && Native.IsWindowVisible(tray); } }
        public override int Height { get { return height; } }
        public Rectangle Box { get { return box.Rectangle; } }

        public override bool Place(BarPlace spot, int width, IntPtr pill, out Point place)
        {
            place = Point.Empty;
            if (!Native.TryGetBox(tray, out box)) return false;
            if (Inside == IntPtr.Zero)
            {
                Rectangle seen = Rectangle.Intersect(box.Rectangle, Native.MainScreen(false)); // it can slide off the screen
                if (seen.Width < box.Width / 2 || seen.Height < box.Height / 2 || IsFullScreenInFront()) return false;
            }
            if (IsUpright)
            {
                Native.Box icons;
                if (!Native.TryGetBox(Native.FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null), out icons) || icons.Top <= box.Top)
                {
                    icons = box; // not known: about its usual room
                    icons.Top = box.Bottom - Px(180);
                }
                place = new Point(box.Left + (box.Width - width) / 2, icons.Top - Height - Px(5));
                return place.Y >= box.Top;
            }
            BarMap map = BarMap.OfTaskbar(Scale);
            if (map == null) return false;
            spot.Find(pill, map, width);
            place = new Point(spot.ShownX, box.Top + (box.Height - Height) / 2);
            return !spot.NoRoom;
        }

        // A click on the taskbar brings it above a pill that lies on it.
        public override void Raise(IntPtr pill)
        {
            if (Inside != IntPtr.Zero)
            {
                BarPlace.KeepOnTop(pill);
                return;
            }
            IntPtr above = pill;
            for (int i = 0; i < 200 && above != IntPtr.Zero; i++)
            {
                above = Native.GetWindow(above, 3);
                if (above != tray) continue;
                Native.SetWindowPos(pill, Native.Topmost, 0, 0, 0, 0, Native.NoMove | Native.NoSize | Native.NoActivate);
                return;
            }
        }
    }

    // The bar of Rusty Files: islands of glass that turn solid under a maximized window. The pill lies next to the
    // right island and looks like one. The measures were taken from the bar at 125% (NetSpeedPill uses the same).
    internal sealed class RustyBar : PillBar
    {
        private static readonly Color Glass = Color.FromArgb(72, 7, 7, 9);

        private readonly IntPtr island;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private Native.Box box;
        private int inset, islandWidth;            // empty points at the left end of the island's window
        private double zoomSince = -1, clearSince = -1, nextRead;
        private bool stripFollows = true, isSolid;
        private Color solid = Color.FromArgb(28, 28, 30), lastRead;

        private RustyBar(IntPtr island)
        {
            this.island = island;
            Scale = ScaleOf(island);
            inset = Px(3.2f);
            Native.TryGetBox(island, out box);
        }

        public static RustyBar Find()
        {
            for (IntPtr h = BarApi.FindWindow(BarMap.DockWindow, null); h != IntPtr.Zero;
                h = BarApi.FindWindowEx(IntPtr.Zero, h, BarMap.DockWindow, null))
                if (Native.IsWindowVisible(h) && IsRightIsland(h) && BarMap.IsOfDock(h)) return new RustyBar(h);
            return null;
        }

        // Low, at the bottom right corner of the main screen.
        private static bool IsRightIsland(IntPtr window)
        {
            Native.Box box;
            Rectangle screen = Native.MainScreen(false);
            return IsIsland(window, out box) && box.Right >= screen.Right - 5 && box.Left >= screen.Left + screen.Width / 2;
        }

        private static bool IsIsland(IntPtr window, out Native.Box box)
        {
            if (!Native.TryGetBox(window, out box)) return false;
            Rectangle screen = Native.MainScreen(false);
            float scale = ScaleOf(window);
            return box.Bottom >= screen.Bottom - 5 && box.Top < screen.Bottom && box.Height <= 88 * scale && box.Width > 32 * scale
                && box.Right > screen.Left && box.Left < screen.Right;
        }

        public override bool IsThere { get { return Native.IsWindow(island) && Native.IsWindowVisible(island) && IsRightIsland(island); } }
        // Another screen became the main one, or its scaling changed: the island stays, but all of the pill's sizes are old.
        public bool IsOutdated { get { return ScaleOf(island) != Scale; } }
        public override int Height { get { return Px(43.2f); } }

        public override bool Place(BarPlace spot, int width, IntPtr pill, out Point place)
        {
            place = Point.Empty;
            if (!Native.TryGetBox(island, out box) || IsFullScreenInFront()) return false;
            if (box.Width != islandWidth)
            {
                islandWidth = box.Width; // icons came or went
                nextRead = Math.Min(nextRead, clock.Elapsed.TotalSeconds + 0.5);
            }
            BarApi.Write(island, BarMap.InsetMark, inset); // for the other pills too
            BarMap map = BarMap.OfDock(Scale);
            if (map == null) return false;
            spot.Find(pill, map, width);
            place = new Point(spot.ShownX, box.Top + Px(3.2f));
            return !spot.NoRoom;
        }

        // Right behind the island, never over it; other pills may lie in between.
        // The bar lays a dark strip next to its island, and a pill in between would end up under it.
        public override void Raise(IntPtr pill)
        {
            IntPtr after = island;
            for (IntPtr next = Native.GetWindow(after, 2); next != IntPtr.Zero && next != pill && (BarApi.Read(next, BarMap.Mark, -1) >= 0 || Native.ClassOf(next) == "NetSpeedPill.Layer"); next = Native.GetWindow(next, 2)) after = next;
            if (Native.GetWindow(after, 2) != pill)
                Native.SetWindowPos(pill, after, 0, 0, 0, 0, Native.NoMove | Native.NoSize | Native.NoActivate);
        }

        // The color behind the words: glass, or the solid color of the island.
        public Color ReadLook()
        {
            double now = clock.Elapsed.TotalSeconds;
            IntPtr strip = Native.FindWindow("rustyfiles.DockBackdropLayered", null);
            bool stripShown = strip != IntPtr.Zero && Native.IsWindowVisible(strip), wanted;
            if (IsAnyMaximized())
            {
                // The bar is solid a moment before its strip shows, so the maximized window is the sign. If the strip
                // does not follow, this bar stays glass, and the next window is not believed.
                if (zoomSince < 0) zoomSince = now;
                clearSince = -1;
                if (stripShown) stripFollows = true;
                else if (now - zoomSince > 1) stripFollows = false;
                wanted = stripShown || stripFollows;
            }
            else
            {
                // The strip goes only after the bar has faded. One that stays is believed after a moment.
                zoomSince = -1;
                if (!stripShown) clearSince = -1;
                else if (clearSince < 0) clearSince = now;
                wanted = stripShown && now - clearSince > 1.5;
            }
            if (wanted != isSolid)
            {
                isSolid = wanted;
                nextRead = now + 0.8;
            }
            if (isSolid && now >= nextRead) ReadIsland(now);
            return isSolid ? solid : Glass;
        }

        private static bool IsAnyMaximized()
        {
            bool any = false;
            Rectangle screen = Native.MainScreen(false);
            Native.EnumWindows(delegate(IntPtr window, IntPtr data)
            {
                if (!Native.IsZoomed(window) || !Native.IsWindowVisible(window) || Native.IsIconic(window)) return true;
                int hidden;
                if (Native.DwmGetWindowAttribute(window, 14, out hidden, 4) == 0 && hidden != 0) return true; // on another virtual desktop
                Native.Box place;
                if (!Native.TryGetBox(window, out place) || !screen.Contains((place.Left + place.Right) / 2, (place.Top + place.Bottom) / 2)
                    || Native.ClassOf(window).StartsWith("rustyfiles.", StringComparison.Ordinal)) return true;
                any = true;
                return false;
            }, IntPtr.Zero);
            return any;
        }

        // Takes the color of the island and the place where it really begins from its own picture. While it is glass there is none.
        private void ReadIsland(double now)
        {
            nextRead = now + 2;
            int row = Px(3.2f) + Height / 2;
            if (clearSince >= 0 || box.Width < 60 || row >= box.Height || Native.IsHungAppWindow(island)) return;
            using (Bitmap picture = new Bitmap(box.Width, box.Height, PixelFormat.Format32bppRgb))
            {
                bool done;
                using (Graphics graphics = Graphics.FromImage(picture))
                {
                    IntPtr context = graphics.GetHdc();
                    done = Native.PrintWindow(island, context, 2);
                    graphics.ReleaseHdc(context);
                }
                if (!done) return;
                int empty = 0, most = Px(32);
                while (empty < most && (picture.GetPixel(empty, row).ToArgb() & 0xFFFFFF) == 0) empty++;
                if (empty >= most || empty + 5 >= picture.Width) return;
                Color read = Color.FromArgb(255, picture.GetPixel(empty + 5, row));
                bool isSteady = read == lastRead; // else the bar may be fading through this color
                lastRead = read;
                if (!isSteady)
                {
                    nextRead = now + 0.5;
                    return;
                }
                inset = empty;
                solid = read;
            }
        }
    }

    // What the pill tells the program. Called on the thread of the pill.
    internal interface IPillHost
    {
        void PillClicked(Rectangle pill);
        void PillMenu(Rectangle pill);
        void PillDropped(Outgoing item);
        void PillMoved(BarPlace spot); // null: back at its usual place
        void PillShows(bool shown);    // it has come to a bar, or left it
    }

    // What the pill shows.
    internal enum PillMood { Connecting, Ready, Offline, Sending, Sent, NotSent, News, Drop }

    // Draws the pill. Knows nothing about windows.
    internal sealed class PillPainter : IDisposable
    {
        private static readonly PointF[] LeftWing = { new PointF(0.84f, 0.17f), new PointF(0.13f, 0.46f), new PointF(0.40f, 0.58f) };
        private static readonly PointF[] RightWing = { new PointF(0.84f, 0.17f), new PointF(0.50f, 0.63f), new PointF(0.70f, 0.82f) };
        private static readonly PointF[] Fold = { new PointF(0.84f, 0.17f), new PointF(0.40f, 0.58f), new PointF(0.42f, 0.84f), new PointF(0.50f, 0.63f) };
        private static readonly StringFormat Format = NewFormat();

        private readonly float scale;
        private readonly int height;
        private readonly bool onlyRing, isIsland;
        private readonly Font first, second;
        private readonly Rectangle firstLetters, secondLetters;
        private readonly BarRows rows; // on the taskbar: the layout that all pills share. On the dock it has a look of its own

        public readonly int Width;

        private readonly BarStyle style;
        public PillPainter(float scale, int height, bool onlyRing, bool isIsland, BarStyle appearance = null)
        {
            style = appearance ?? BarStyle.Default;
            this.scale = scale;
            this.height = height;
            this.onlyRing = onlyRing;
            this.isIsland = isIsland;
            if (!isIsland)
            {
                rows = BarRows.Of(height, scale);
                if (onlyRing) { Width = rows.Ring + 2 * Px(4); return; }
                first = second = style.Font(rows);
                // The pill is as wide as its longest word needs, so it never changes its width.
                int longest = BarRows.Wide("Phone", first);
                foreach (string text in new string[] { "Ready", "Wait...", "Offline", "Sending", "99%", "Failed", "99 new", "Ctrl+V", "to send" })
                    longest = Math.Max(longest, Lead + BarRows.Wide(text, second));
                Width = rows.Pad + rows.Ring + rows.Gap + longest + rows.Pad;
                return;
            }
            // The sizes and distances are those of NetSpeedPill, so that the two read as one set.
            float size = Math.Min(13 * scale, (height - 2) / 2f / 1.33f); // two lines have to fit, however low the taskbar is
            first = new Font("Segoe UI Semibold", size, FontStyle.Regular, GraphicsUnit.Pixel);
            second = new Font("Segoe UI", size * 11 / 13, FontStyle.Regular, GraphicsUnit.Pixel);
            firstLetters = Drawn("E", first);
            secondLetters = Drawn("E", second);
            // All words are about as wide as "Phone": no empty space beside it, and the pill never changes its width.
            int words = Drawn("Phone", first).Right + Px(14);
            foreach (string text in new string[] { "Wait...", "Offline", "Sending", "99%", "Failed", "99 new", "Ctrl+V", "to send" })
                words = Math.Max(words, Drawn(text, second).Right + Px(10));
            Width = Edge + Ring + Px(10) + words;
        }

        public void Dispose()
        {
            if (!isIsland) return; // those belong to all
            first.Dispose();
            second.Dispose();
        }

        private int Px(float size) { return (int)Math.Round(size * scale); }
        private int Ring { get { return rows != null ? rows.Ring : Math.Min(Px(34), height - Px(2)); } }
        private int Edge { get { return isIsland ? (height - Ring) / 2 : onlyRing ? Px(4) : rows.Pad; } } // round ends: the ring has the same distance all around
        private int Lead { get { return rows.Dot + Px(4); } } // the dot before the second line

        private static StringFormat NewFormat()
        {
            StringFormat format = (StringFormat)StringFormat.GenericTypographic.Clone();
            format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            return format;
        }

        // Everything that moves is given as a number, so each moment can be drawn and looked at.
        internal struct Frame
        {
            public PillMood Mood, OldMood;
            public string First, Second, OldFirst, OldSecond;
            public float Change;   // 0: still the old mood, 1: completely the new one
            public float Over;     // 1: the pointer is on it
            public float Progress; // 0 to 1, or below 0 when it is not known
            public float Turn;     // 0 to 1, the place of the turning arc
            public bool HasNews;   // something arrived that was not looked at
            public Color Back, Ink;
            public int Plate;      // how solid the plate behind it is, in percent: see BarTone
        }

        public void Draw(Graphics graphics, Frame frame)
        {
            graphics.Clear(Color.Transparent);
            RectangleF whole = new RectangleF(0, 0, Width, height);
            float radius = isIsland ? height / 2f : 6 * scale;
            bool dark = IsDark(frame.Ink);
            if (!isIsland) BarLook.Plate(graphics, Width, height, radius, !style.LightBar(dark), frame.Plate);
            // On the taskbar it looks like a part of it. One hardly visible point of color still catches the mouse.
            Color back = isIsland ? frame.Back : Color.FromArgb(1, 0, 0, 0);
            Look.FillRound(graphics, whole, radius, back);
            float light = Math.Max(frame.Over * (isIsland ? 0.09f : 0.12f), frame.Mood == PillMood.Drop ? 0.22f : 0);
            if (light > 0) Look.FillRound(graphics, whole, radius, Color.FromArgb((int)(light * 255 * (dark ? 0.7f : 1)), dark ? Color.Black : Color.White));
            if (isIsland && frame.Back.A < 255) Look.DrawRound(graphics, whole, radius, Color.FromArgb(26 * (255 - frame.Back.A) / 183, 255, 255, 255), 1);
            if (frame.Mood == PillMood.Drop) Look.DrawRound(graphics, whole, radius, Tint(PillMood.Drop, frame.Ink), 1.5f * scale);

            float middleX = Edge + Ring / 2f, middleY = height / 2f;
            PixelOffsetMode before = graphics.PixelOffsetMode;
            if (!isIsland) graphics.PixelOffsetMode = PixelOffsetMode.HighQuality; // or all of it lies half a point too high
            if (isIsland) DrawRing(graphics, frame, middleX, middleY); else DrawRingOnBar(graphics, frame);
            if (frame.Change < 1) DrawSign(graphics, frame.OldMood, frame.Ink, middleX, middleY, 1 - Math.Min(1, frame.Change * 2), 1);
            float coming = Math.Max(0, Math.Min(1, frame.Change * 1.6f - 0.6f));
            DrawSign(graphics, frame.Mood, frame.Ink, middleX, middleY, coming, 0.6f + 0.4f * coming);
            if (frame.HasNews) DrawDot(graphics, frame, middleX, middleY);
            graphics.PixelOffsetMode = before;

            if (onlyRing) return;
            int left = Edge + Ring + (isIsland ? Px(10) : rows.Gap);
            if (frame.Change < 1) DrawWords(graphics, frame.OldFirst, frame.OldSecond, frame.OldMood, frame.Ink, left, 1 - Math.Min(1, frame.Change * 2), -frame.Change * 5 * scale);
            DrawWords(graphics, frame.First, frame.Second, frame.Mood, frame.Ink, left, coming, (1 - coming) * 5 * scale);
        }

        internal static bool IsDark(Color color) { return 0.299 * color.R + 0.587 * color.G + 0.114 * color.B < 128; }

        // Quiet moods use the color of the words, as the other icons do. Color is for what just happened.
        private Color Tint(PillMood mood, Color ink)
        {
            bool onLight = IsDark(ink);
            if (!isIsland)
                switch (mood)
                {
                    case PillMood.Sending:
                    case PillMood.News:
                    case PillMood.Drop: return BarInk.Blue(onLight);
                    case PillMood.Sent: return BarInk.Green(onLight);
                    case PillMood.NotSent: return BarInk.Red(onLight);
                    case PillMood.Offline: return BarInk.Orange(onLight);
                    default: return ink;
                }
            switch (mood)
            {
                case PillMood.Sending:
                case PillMood.News:
                case PillMood.Drop: return onLight ? Color.FromArgb(20, 90, 200) : Color.FromArgb(110, 180, 255);
                case PillMood.Sent: return onLight ? Color.FromArgb(15, 120, 60) : Color.FromArgb(96, 222, 144);
                case PillMood.NotSent: return onLight ? Color.FromArgb(190, 30, 30) : Color.FromArgb(255, 138, 128);
                case PillMood.Offline: return onLight ? Color.FromArgb(160, 82, 0) : Color.FromArgb(255, 190, 100);
                default: return ink;
            }
        }

        private void DrawRing(Graphics graphics, Frame frame, float x, float y)
        {
            float weight = 2 * scale, size = Ring - weight;
            RectangleF circle = new RectangleF(x - size / 2, y - size / 2, size, size);
            Color tint = Look.Mix(Tint(frame.OldMood, frame.Ink), Tint(frame.Mood, frame.Ink), frame.Change);
            bool waits = frame.Mood == PillMood.Connecting || frame.Mood == PillMood.Sending && frame.Progress < 0;
            bool isPart = waits || frame.Mood == PillMood.Sending || frame.Mood == PillMood.Offline;
            using (Pen track = new Pen(Color.FromArgb(isPart ? 50 : 0, frame.Ink), weight)) graphics.DrawEllipse(track, circle);
            using (Pen pen = new Pen(Color.FromArgb(235, tint), weight))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                if (waits) graphics.DrawArc(pen, circle, frame.Turn * 360 - 90, 95);
                else if (frame.Mood == PillMood.Sending) graphics.DrawArc(pen, circle, -90, Math.Max(4, 359.9f * frame.Progress));
                else if (frame.Mood != PillMood.Offline) graphics.DrawEllipse(pen, circle);
            }
        }

        // On the taskbar the ring says how things are as those of the other pills do: faint where nothing is, half as strong
        // while all is quiet, and in colour for what just happened.
        private void DrawRingOnBar(Graphics graphics, Frame frame)
        {
            bool waits = frame.Mood == PillMood.Connecting || frame.Mood == PillMood.Sending && frame.Progress < 0;
            Color tint = Look.Mix(OfRing(frame.OldMood, frame.Ink), OfRing(frame.Mood, frame.Ink), frame.Change);
            rows.Arc(graphics, Edge, Color.FromArgb(BarRows.Quiet, frame.Ink), 0, 1);
            if (waits) rows.Arc(graphics, Edge, tint, frame.Turn, 0.26f);
            else if (frame.Mood == PillMood.Sending) rows.Arc(graphics, Edge, tint, 0, Math.Max(0.012f, frame.Progress));
            else if (frame.Mood != PillMood.Offline) rows.Arc(graphics, Edge, tint, 0, 1);
        }

        private Color OfRing(PillMood mood, Color ink) { return mood == PillMood.Ready ? Color.FromArgb(150, ink) : Tint(mood, ink); }

        // the dot before the second line: green for "all is well", with the word beside it, never alone
        private Color OfDot(PillMood mood, Color ink)
        {
            if (mood == PillMood.Connecting) return Color.FromArgb(150, ink);
            return mood == PillMood.Ready ? BarInk.Green(IsDark(ink)) : Tint(mood, ink);
        }

        private void DrawSign(Graphics graphics, PillMood mood, Color ink, float x, float y, float strength, float size)
        {
            if (strength <= 0.01f) return;
            Color color = Color.FromArgb((int)(strength * 255), Tint(mood, ink));
            float unit = size * Ring / 34; // drawn for a ring of 34 points
            using (Pen pen = new Pen(color, isIsland ? 2 * unit : rows.Line))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                switch (mood)
                {
                    case PillMood.Sent:
                        graphics.DrawLines(pen, new PointF[] { new PointF(x - 5.5f * unit, y + 0.3f * unit), new PointF(x - 1.6f * unit, y + 4.2f * unit), new PointF(x + 5.8f * unit, y - 4 * unit) });
                        return;
                    case PillMood.NotSent:
                        graphics.DrawLine(pen, x, y - 5.5f * unit, x, y + 1.2f * unit);
                        graphics.DrawLine(pen, x, y + 5.4f * unit, x, y + 5.5f * unit);
                        return;
                    case PillMood.News:
                    case PillMood.Drop:
                        float way = mood == PillMood.News ? 1 : -1; // arriving: down. Leaving: up.
                        graphics.DrawLine(pen, x, y - 5.5f * unit * way, x, y + 5 * unit * way);
                        graphics.DrawLines(pen, new PointF[] { new PointF(x - 4.6f * unit, y + 0.6f * unit * way), new PointF(x, y + 5.2f * unit * way), new PointF(x + 4.6f * unit, y + 0.6f * unit * way) });
                        return;
                }
            }
            if (mood == PillMood.Offline) color = Color.FromArgb((int)(strength * 150), ink);
            if (!isIsland) // as fine as the sun and the moon of Prayer times
            {
                rows.Plane(graphics, color, x - Ring / 2f, size);
                if (mood != PillMood.Offline) return;
                using (Pen line = rows.Pen(Color.FromArgb((int)(strength * 255), Tint(mood, ink)))) graphics.DrawLine(line, x - 7 * unit, y + 7 * unit, x + 7 * unit, y - 7 * unit);
                return;
            }
            float box = 23 * unit;
            using (SolidBrush wings = new SolidBrush(color))
            using (SolidBrush fold = new SolidBrush(Color.FromArgb(color.A * 6 / 10, color)))
            {
                graphics.FillPolygon(wings, InBox(LeftWing, x, y, box));
                graphics.FillPolygon(wings, InBox(RightWing, x, y, box));
                graphics.FillPolygon(fold, InBox(Fold, x, y, box));
            }
            if (mood == PillMood.Offline)
                using (Pen line = new Pen(Color.FromArgb((int)(strength * 255), Tint(mood, ink)), 2 * unit))
                {
                    line.StartCap = line.EndCap = LineCap.Round;
                    graphics.DrawLine(line, x - 7 * unit, y + 7 * unit, x + 7 * unit, y - 7 * unit);
                }
        }

        // Where the plane looks centered: between the middle of the smallest circle around it (0.539, 0.448), from which its
        // tips are equally far, and the middle of its weight (0.559, 0.477).
        private static PointF[] InBox(PointF[] shape, float x, float y, float box)
        {
            return Array.ConvertAll<PointF, PointF>(shape, delegate(PointF p) { return new PointF(x + (p.X - 0.54f) * box, y + (p.Y - 0.47f) * box); });
        }

        private void DrawDot(Graphics graphics, Frame frame, float x, float y)
        {
            float size = 9 * scale, at = Ring * 0.36f;
            CompositingMode before = graphics.CompositingMode;
            graphics.CompositingMode = CompositingMode.SourceCopy; // a gap in the ring around the dot
            using (SolidBrush hole = new SolidBrush(isIsland ? frame.Back : Color.FromArgb(1, 0, 0, 0)))
                graphics.FillEllipse(hole, x + at - size * 0.72f, y - at - size * 0.72f, size * 1.44f, size * 1.44f);
            graphics.CompositingMode = before;
            using (SolidBrush brush = new SolidBrush(Tint(PillMood.News, frame.Ink))) graphics.FillEllipse(brush, x + at - size / 2, y - at - size / 2, size, size);
        }

        private void DrawWords(Graphics graphics, string upper, string lower, PillMood mood, Color ink, int left, float strength, float shift)
        {
            if (strength <= 0.01f) return;
            if (!isIsland)
            {
                int down = (int)Math.Round(shift);
                rows.Write(graphics, upper, first, Color.FromArgb((int)(strength * 255), ink), left, rows.First + down, style);
                Color dot = OfDot(mood, ink), word = mood == PillMood.Offline ? Tint(mood, ink) : style.Second(ink);
                rows.DrawDot(graphics, Color.FromArgb((int)(strength * dot.A), dot), left, rows.Second + down, second);
                rows.Write(graphics, lower, second, Color.FromArgb((int)(strength * word.A), word), left + Lead, rows.Second + down, style);
                return;
            }
            // The letters count, not the empty room above and below them: from the top of the upper capitals to where the
            // lower letters stand, it is all in the middle.
            int capitals = firstLetters.Height;
            int apart = (int)Math.Round(Math.Min(first.GetHeight(graphics), height - capitals - 3 * scale));
            int stands = (height - apart - capitals) / 2 + capitals, moved = (int)Math.Round(shift);
            PixelOffsetMode before = graphics.PixelOffsetMode;
            graphics.PixelOffsetMode = PixelOffsetMode.Default; // the one for smooth curves moves letters by half a point and blurs them
            using (SolidBrush brush = new SolidBrush(Color.FromArgb((int)(strength * 255), ink))) graphics.DrawString(upper, first, brush, left, stands - firstLetters.Bottom + moved, Format);
            Color quiet = mood == PillMood.Offline ? Tint(mood, ink) : ink;
            using (SolidBrush brush = new SolidBrush(Color.FromArgb((int)(strength * (mood == PillMood.Offline ? 255 : 185)), quiet)))
                graphics.DrawString(lower, second, brush, left, stands + apart - secondLetters.Bottom + moved, Format);
            graphics.PixelOffsetMode = before;
        }

        // Where letters really are when they are drawn at 0: every size of a font is rounded in its own way, so this is
        // looked at, not calculated.
        private static Rectangle Drawn(string text, Font font)
        {
            int size = (int)Math.Ceiling(font.Size * 2), length = size * text.Length;
            using (Bitmap bitmap = new Bitmap(length, size, PixelFormat.Format32bppPArgb))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                graphics.DrawString(text, font, Brushes.White, 0, 0, Format);
                graphics.Flush();
                int left = length, right = 0, top = size, bottom = 0;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < length; x++)
                    {
                        if (bitmap.GetPixel(x, y).A < 128) continue;
                        left = Math.Min(left, x);
                        right = Math.Max(right, x + 1);
                        top = Math.Min(top, y);
                        bottom = y + 1;
                    }
                return Rectangle.FromLTRB(left, top, right, bottom);
            }
        }
    }

    // The pill: finds its bar, follows it, and shows what PhoneSend does. It has a thread of its own, because Windows joins
    // the input of a window inside the taskbar with the taskbar: a wait on this thread would make the taskbar hang.
    internal sealed class Pill : IDisposable
    {
        public const string WindowTitle = "PhoneSend pill";
        private const double TurnSeconds = 1.1, ChangeSeconds = 0.26;
        private const int SentMilliseconds = 2600, NotSentMilliseconds = 8000, NewsMilliseconds = 60000;
        private const int MostProblems = 20;

        private readonly IPillHost host;
        private readonly Thread thread;
        private readonly ManualResetEvent ready = new ManualResetEvent(false);
        private readonly object gate = new object();
        private Rectangle bounds;
        private string words = "";
        private Control post; // takes work for the thread

        // Everything below is used by the thread of the pill only.
        private ApplicationContext context;
        private LayeredWindow window;
        private LayeredSurface surface;
        private PillPainter painter;
        private PillBar bar;
        private Motion motion;
        private System.Windows.Forms.Timer look, settle, moodTimer, tipTimer;
        private BarWatch watch;
        private PillTip tip;
        private Native.WindowEvent happened;
        private readonly List<IntPtr> hooks = new List<IntPtr>();
        private readonly Stopwatch sinceLook = Stopwatch.StartNew();
        private int settleStep, problems;
        private bool isDrawn; // on the bar that is used now
        private PillPainter.Frame frame;
        private Color wantedBack, wantedInk;
        private Point place;
        private string connection = "Connecting...";
        private bool isSending, isOver, isDropping, hasNews;
        private readonly BarPlace spot; // where along the bar, and whether it is locked there
        private volatile bool canMove, canReset;
        private bool isPressed, hasMoved, wasShown;
        public Action SecondPress; // of a double-click on a shared place
        private readonly BarTone tone = new BarTone();
        private double progress = -1;
        private PillMood? momentary;
        private string news;

        private BarStyle style;

        public Pill(IPillHost host, BarPlace spot, BarStyle appearance = null)
        {
            style = appearance ?? BarStyle.Default;
            tone.Sample = style.Back == "auto";
            this.host = host;
            this.spot = spot;
            spot.Changed = delegate { host.PillMoved(spot); };
            spot.Look = LookAgain;
            spot.Open = delegate { return BarMenu.Current != null || BarPlace.OwnWindowInFront(); };
            spot.Face = OnCard;
            spot.LetGo = EndMove;
            spot.LightBar = delegate { return style.LightBar(tone.Light); };
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "Pill";
            thread.SetApartmentState(ApartmentState.STA); // dropping files needs it
        }

        // ---- for the rest of the program, from any thread

        public void Start()
        {
            thread.Start();
            ready.WaitOne();
        }

        // Where it is on the screen. Empty while it is not shown.
        public Rectangle Bounds { get { lock (gate) return bounds; } }

        // False on a taskbar at the side of the screen, where it has a fixed space.
        public bool CanMove { get { return canMove; } }
        // Somewhere else than it was in the beginning.
        public bool CanReset { get { return canReset; } }

        public void SetLocked(bool locked) { Do(delegate { spot.SetLocked(locked); }); }

        // whether it shares its place with other pills, and what the menu offers then
        public bool Shares { get { return spot.Sharing > 1; } }
        public bool ByHand { get { return spot.Stack != 0; } }
        public bool LetsNews { get { return !spot.Quiet; } }
        public void SetNews(bool on) { Do(delegate { spot.SetQuiet(!on); }); }
        public void TakeOut() { Do(delegate { spot.TakeOut(); }); }

        public void Restyle(BarStyle next)
        {
            Do(delegate
            {
                style = next;
                tone.Sample = style.Back == "auto";
                if (!(bar is WindowsTaskbar)) return;
                // Keep the same window, placement and transfer state.
                PrepareDrawing();
                PlaceNow();
            });
        }

        public void ResetPlace() { Do(delegate { spot.Reset(); }); }

        // What can be read on it.
        public string Words { get { lock (gate) return words; } }

        public void ShowConnection(string text) { Do(delegate { connection = text; Decide(); }); }

        // From 0 to 1, or below 0 when it is not known.
        public void ShowSending(double part)
        {
            Do(delegate
            {
                if (!isSending) spot.News(); // at a shared place it comes forward
                isSending = true;
                progress = part;
                Decide();
            });
        }

        public void ShowSent(bool worked)
        {
            Do(delegate
            {
                isSending = false;
                progress = -1;
                ShowFor(worked ? PillMood.Sent : PillMood.NotSent, worked ? SentMilliseconds : NotSentMilliseconds);
                spot.News();
            });
        }

        public void ShowNews(string what)
        {
            Do(delegate
            {
                news = what;
                hasNews = true;
                ShowFor(PillMood.News, NewsMilliseconds);
                spot.News();
            });
        }

        // The user looked at the window.
        public void Seen()
        {
            Do(delegate
            {
                hasNews = false;
                momentary = null;
                Decide();
            });
        }

        public void Dispose()
        {
            Do(delegate { context.ExitThread(); });
            if (!thread.Join(3000)) ErrorLog.Write(new TimeoutException("The pill did not close in time."));
        }

        private void Do(MethodInvoker action)
        {
            try { post.BeginInvoke(action); }
            catch (InvalidOperationException) { Debug.WriteLine("The pill is closed."); } // nothing to show any more
        }

        // ---- the thread

        private void Run()
        {
            try { Native.SetThreadDpiAwarenessContext(new IntPtr(-4)); } // the taskbar is measured in real points as well
            catch (EntryPointNotFoundException) { Debug.WriteLine("Older than Windows 10 1607."); }
            ErrorLog.WatchThisThread();
            Application.ThreadException += CountProblem;
            context = new ApplicationContext();
            post = new Control();
            post.CreateControl(); // on this thread
            motion = new Motion(Step);
            look = NewTimer(1000, LookAgain);
            settle = NewTimer(50, Settle);
            moodTimer = NewTimer(1000, delegate
            {
                moodTimer.Stop();
                momentary = null;
                Decide();
            });
            tipTimer = NewTimer(450, ShowTip);
            tip = new PillTip();
            happened = OnWindowEvent;
            frame.Mood = frame.OldMood = PillMood.Connecting;
            frame.First = frame.OldFirst = "Phone";
            frame.Second = frame.OldSecond = "Wait...";
            frame.Change = 1;
            frame.Progress = -1;
            // Another window in front, the end of a move, minimizing.
            foreach (uint[] range in new uint[][] { new uint[] { 0x0003, 0x0003 }, new uint[] { 0x000B, 0x000B }, new uint[] { 0x0016, 0x0017 } })
                hooks.Add(Native.SetWinEventHook(range[0], range[1], IntPtr.Zero, happened, 0, 0, 2));
            ready.Set();
            try
            {
                watch = new BarWatch(LookAgain, tone,
                    delegate { return bar is WindowsTaskbar && window != null && window.IsShown && !spot.Held && !isOver ? window.Handle : IntPtr.Zero; },
                    delegate { ReadColors(); motion.Start(); });
                look.Start();
                Do(LookAgain);
                Application.Run(context);
            }
            finally { CleanUp(); }
        }

        private static System.Windows.Forms.Timer NewTimer(int milliseconds, MethodInvoker action)
        {
            System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            timer.Interval = milliseconds;
            timer.Tick += delegate { action(); };
            return timer;
        }

        private void CleanUp()
        {
            foreach (IntPtr hook in hooks) Native.UnhookWinEvent(hook);
            motion.Dispose();
            if (watch != null) watch.Dispose();
            UseBar(null);
            DropWindow();
            foreach (System.Windows.Forms.Timer timer in new System.Windows.Forms.Timer[] { look, settle, moodTimer, tipTimer }) timer.Dispose();
            tip.Dispose();
            post.Dispose();
            Application.ThreadException -= CountProblem;
            ErrorLog.LeaveThisThread();
        }

        // The pill is only a convenience: if it keeps failing, it goes, and the icon near the clock still does everything.
        private void CountProblem(object source, ThreadExceptionEventArgs e)
        {
            if (++problems == MostProblems) context.ExitThread();
        }

        // ---- which bar, and where on it

        private void LookAgain()
        {
            sinceLook.Restart();
            // Explorer takes the windows inside its taskbar with it when it ends.
            if (window != null && !window.IsAlive) DropWindow();

            RustyBar used = bar as RustyBar;
            if (used != null && used.IsThere && !used.IsOutdated) { }
            else
            {
                PillBar rusty = RustyBar.Find();
                if (rusty != null) UseBar(rusty);
                else if (bar == null || !bar.IsThere) UseBar(WindowsTaskbar.Find());
                else if (IsOutdated(bar)) UseBar(WindowsTaskbar.Find());
            }
            if (bar == null)
            {
                SetShown(false);
                return;
            }
            ReadColors();
            PlaceNow();
        }

        // The taskbar moved to another edge, or has another height or scaling.
        private bool IsOutdated(PillBar current)
        {
            WindowsTaskbar now = WindowsTaskbar.Find();
            return now == null || now.GetType() != current.GetType() || now.Scale != current.Scale || now.Height != current.Height || now.OnlyRing != current.OnlyRing;
        }

        private void UseBar(PillBar next)
        {
            spot.Leave();
            bar = next;
            if (surface != null) surface.Dispose();
            if (painter != null) painter.Dispose();
            surface = null;
            painter = null;
            isDrawn = false;
            isPressed = false;
            canMove = bar != null && !bar.OnlyRing;
            look.Enabled = bar == null || bar.Inside == IntPtr.Zero; // inside the taskbar BarWatch does it, and more seldom
            if (bar == null)
            {
                SetShown(false);
                if (window != null && window.IsAlive) window.LiveIn(IntPtr.Zero);
                return;
            }
            PrepareDrawing();
        }

        private void PrepareDrawing()
        {
            var next = new PillPainter(bar.Scale, bar.Height, bar.OnlyRing, bar is RustyBar, style);
            var image = new LayeredSurface(next.Width, bar.Height);
            if (painter != null) painter.Dispose();
            if (surface != null) surface.Dispose();
            painter = next;
            surface = image;
            isDrawn = false;
            ReadColors();
            frame.Back = wantedBack; // no fading on arrival
            frame.Ink = wantedInk;
        }

        private void PlaceNow()
        {
            if (spot.Held && window != null) return; // it is in the user's hand
            if (window == null) NewWindow();
            Point before = place;
            if (!window.LiveIn(bar.Inside))
            {
                SetShown(false);
                DropWindow(); // the next look tries it with a new one
                return;
            }
            if (!bar.Place(spot, painter.Width, window.Handle, out place))
            {
                if (spot.Behind) Stand(); else SetShown(false);
                return;
            }
            canReset = spot.HasHome;
            if (spot.Gliding) motion.Start();
            if (place != before || !window.IsShown || !isDrawn) Render();
            SetShown(true);
            bar.Raise(window.Handle);
        }

        // Another pill is seen at its place. It is still on the bar, so the icon beside the clock stays away.
        private void Stand()
        {
            if (window != null && window.IsAlive) window.SetShown(false);
            tip.SetShown(false);
            if (!wasShown) host.PillShows(true);
            wasShown = true;
            isDrawn = false;
            lock (gate) bounds = Rectangle.Empty;
        }

        // the pill as it looks on the card of a shared place
        private Bitmap OnCard(bool light)
        {
            if (painter == null || bar == null) return null;
            PillPainter.Frame shown = frame;
            shown.Ink = BarInk.Text(light);
            shown.Back = Color.Transparent;
            shown.Plate = 0;
            shown.Over = 0;
            shown.Change = 1;
            Bitmap picture = new Bitmap(painter.Width, bar.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics graphics = Graphics.FromImage(picture))
            {
                graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                painter.Draw(graphics, shown);
            }
            return picture;
        }

        private void SetShown(bool shown)
        {
            if (window != null && window.IsAlive) window.SetShown(shown);
            if (!shown) tip.SetShown(false);
            if (shown != wasShown) host.PillShows(shown);
            wasShown = shown;
            lock (gate) bounds = shown ? new Rectangle(place, new Size(painter.Width, bar.Height)) : Rectangle.Empty;
        }

        private void ReadColors()
        {
            RustyBar rusty = bar as RustyBar;
            Color back = rusty == null ? Color.Transparent : rusty.ReadLook();
            bool isBright = rusty == null ? tone.Light
                : back.A == 255 && 0.299 * back.R + 0.587 * back.G + 0.114 * back.B > 140;
            Color ink = rusty == null ? style.Ink(tone.Light) : isBright ? Color.FromArgb(17, 18, 22) : Color.FromArgb(240, 240, 243);
            if (back == wantedBack && ink == wantedInk) return;
            wantedBack = back;
            wantedInk = ink;
            motion.Start();
        }

        private void OnWindowEvent(IntPtr hook, uint what, IntPtr source, int item, int child, uint thread, uint time)
        {
            if (what >= 0x8000 && (item != 0 || child != 0)) return; // windows only, not carets and pointers
            if (bar != null && bar.Inside != IntPtr.Zero) return; // BarWatch looks after that
            // Something moved: look now, and again while the windows finish changing.
            if (sinceLook.ElapsedMilliseconds > 40) LookAgain();
            settleStep = 0;
            settle.Interval = 50;
            settle.Start();
        }

        private void Settle()
        {
            int[] waits = { 100, 250, 600 };
            if (settleStep < waits.Length) settle.Interval = waits[settleStep++];
            else settle.Stop();
            LookAgain();
        }

        // ---- the window

        private void NewWindow()
        {
            window = new PillShape(WindowTitle, spot);
            window.AccessibleName = "PhoneSend";
            window.AccessibleRole = AccessibleRole.PushButton;
            window.AllowDrop = true;
            window.MouseEnter += delegate
            {
                isOver = true;
                tipTimer.Start();
                motion.Start();
            };
            window.MouseLeave += delegate
            {
                isOver = false;
                HideTip();
                motion.Start();
            };
            window.MouseDown += OnMouseDown;
            window.MouseMove += OnMouseMove;
            window.MouseUp += OnMouseUp;
            window.MouseCaptureChanged += delegate { if (window != null && !window.Capture && !BarPlace.ButtonIsDown()) EndMove(); }; // taken, and let go
            window.DragEnter += OnDragEnter;
            window.DragLeave += delegate { SetDropping(false); };
            window.DragDrop += OnDragDrop;
        }

        private void DropWindow()
        {
            if (window == null) return;
            LayeredWindow old = window;
            window = null;
            isOver = isDropping = isDrawn = isPressed = false;
            spot.Leave();
            old.Dispose();
        }

        private void OnMouseDown(object source, MouseEventArgs e)
        {
            HideTip();
            hasMoved = false;
            isPressed = e.Button == MouseButtons.Left;
            if (!isPressed) return;
            spot.Grab(e.X);
            // the second press of a double-click may drag: the window goes first, or its going takes the mouse away
            if (spot.Twice && spot.Sharing > 1 && SecondPress != null) SecondPress();
        }

        private void OnMouseMove(object source, MouseEventArgs e)
        {
            if (isPressed && e.Button == MouseButtons.None) EndMove(); // let go without a word
            if (!isPressed || !window.IsShown || !spot.Drag(e.X, bar.Px(4))) return;
            if (!hasMoved)
            {
                hasMoved = true;
                window.Cursor = Cursors.SizeWE;
                if (bar.Inside == IntPtr.Zero) Native.SetWindowPos(window.Handle, Native.Topmost, 0, 0, 0, 0, Native.NoMove | Native.NoSize | Native.NoActivate); // over the islands on its way
            }
            place.X = spot.X;
            lock (gate) bounds.Location = place;
            window.MoveTo(place); // only moved: nothing is drawn or worked out again on the way
        }

        // Let go: it glides from there to the nearest place where it covers nothing.
        private void EndMove()
        {
            isPressed = false;
            if (window != null) window.Capture = false;
            if (!spot.Held) return;
            window.Cursor = Cursors.Default;
            spot.Drop();
            PlaceNow();
        }

        private void OnMouseUp(object source, MouseEventArgs e)
        {
            EndMove();
            if (hasMoved)
            {
                hasMoved = false;
                return;
            }
            Rectangle pill = Bounds;
            if (pill.IsEmpty || !new Rectangle(Point.Empty, pill.Size).Contains(e.Location)) return;
            if (e.Button == MouseButtons.Left) host.PillClicked(pill);
            else if (e.Button == MouseButtons.Right) host.PillMenu(pill);
        }

        private void OnDragEnter(object source, DragEventArgs e)
        {
            bool fits = e.Data.GetDataPresent(DataFormats.FileDrop, true) || e.Data.GetDataPresent(DataFormats.UnicodeText, true)
                || e.Data.GetDataPresent(DataFormats.Bitmap, true);
            e.Effect = !fits ? DragDropEffects.None
                : (e.AllowedEffect & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : e.AllowedEffect & DragDropEffects.Link;
            SetDropping(e.Effect != DragDropEffects.None);
        }

        private void OnDragDrop(object source, DragEventArgs e)
        {
            SetDropping(false);
            host.PillDropped(Outgoing.FromData(e.Data));
        }

        private void SetDropping(bool dropping)
        {
            isDropping = dropping;
            if (dropping) HideTip();
            Decide();
        }

        private void ShowTip()
        {
            tipTimer.Stop();
            if (!isOver || isDropping || bar == null || spot.Sharing > 1) return; // a shared place shows its card
            tip.Show(Bounds, bar.Scale, connection, hasNews ? news : null, canMove && !spot.Locked);
        }

        private void HideTip()
        {
            tipTimer.Stop();
            tip.SetShown(false);
        }

        // ---- what it shows

        private void ShowFor(PillMood mood, int milliseconds)
        {
            momentary = mood;
            moodTimer.Stop();
            moodTimer.Interval = milliseconds;
            moodTimer.Start();
            Decide();
        }

        private void Decide()
        {
            PillMood mood;
            string upper = "Phone", lower;
            if (isDropping) { mood = PillMood.Drop; upper = "Drop"; lower = "to send"; }
            else if (isSending)
            {
                mood = PillMood.Sending;
                lower = progress < 0 ? "Sending" : (int)Math.Min(99, progress * 100) + "%"; // done only when Telegram says so
            }
            else if (momentary == PillMood.Sent) { mood = PillMood.Sent; lower = "Sent"; }
            else if (momentary == PillMood.NotSent) { mood = PillMood.NotSent; lower = "Failed"; }
            else if (momentary == PillMood.News) 
            {
                mood = PillMood.News;
                if (char.IsDigit(news[0])) lower = news; // "3 new"
                else { upper = news; lower = "Ctrl+V"; }
            }
            else if (connection == Receiver.Connected) { mood = PillMood.Ready; lower = "Ready"; }
            else if (connection.StartsWith("Connecting", StringComparison.Ordinal)) { mood = PillMood.Connecting; lower = "Wait..."; }
            else { mood = PillMood.Offline; lower = "Offline"; }

            if (mood != frame.Mood || mood == PillMood.News && (upper != frame.First || lower != frame.Second))
            {
                frame.OldMood = frame.Mood;
                frame.OldFirst = frame.First;
                frame.OldSecond = frame.Second;
                frame.Change = Motion.IsWanted ? 0 : 1;
                if (mood == PillMood.Sending) frame.Progress = (float)Math.Min(0, progress);
            }
            frame.Mood = mood;
            frame.First = upper;
            frame.Second = lower;
            lock (gate) words = upper + " " + lower;
            if (window != null) window.AccessibleName = "PhoneSend: " + upper + " " + lower;
            frame.HasNews = hasNews && mood != PillMood.News;
            motion.Start();
        }

        // One moment of everything that moves. Returns false when all of it has come to rest.
        private bool Step(double seconds)
        {
            frame.Change = (float)Math.Min(1, frame.Change + seconds / ChangeSeconds);
            frame.Over = Motion.Approach(frame.Over, isOver ? 1 : 0, seconds, 16, 0.02f);
            float target = (float)progress;
            if (target >= 0) frame.Progress = Motion.Approach(Math.Max(0, frame.Progress), target, seconds, 9, 0.002f);
            else frame.Progress = -1;
            bool turns = (frame.Mood == PillMood.Connecting || frame.Mood == PillMood.Sending && frame.Progress < 0) && Motion.IsWanted;
            if (turns) frame.Turn = (float)((frame.Turn + seconds / TurnSeconds) % 1);
            if (spot.Gliding || spot.HasPlace && place.X != spot.X)
            {
                place.X = spot.ShownX;
                lock (gate) if (!bounds.IsEmpty) bounds.Location = place;
            }
            frame.Back = Near(frame.Back, wantedBack, seconds);
            frame.Ink = Near(frame.Ink, wantedInk, seconds);
            Render();
            return turns || spot.Gliding || frame.Change < 1 || frame.Over != (isOver ? 1 : 0) || target >= 0 && frame.Progress != target
                || frame.Back != wantedBack || frame.Ink != wantedInk;
        }

        private static Color Near(Color from, Color to, double seconds)
        {
            Color next = Look.Mix(from, to, (float)(1 - Math.Exp(-seconds * 22)));
            return next.ToArgb() == from.ToArgb() ? to : next;
        }

        private void Render()
        {
            // not while it is not seen: Windows puts what a hidden window draws on the taskbar all the same
            if (painter == null || window == null || !window.IsAlive || spot.NoRoom) return;
            frame.Plate = style.Opacity(tone); // readable on a see-through bar too
            painter.Draw(surface.Graphics, frame);
            window.Present(surface, place, 255);
            isDrawn = true;
        }
    }

    // The pill's window. It also hears what the other pills and Pill Hub have to tell.
    internal sealed class PillShape : LayeredWindow
    {
        private readonly BarPlace spot;
        public PillShape(string title, BarPlace spot) : base(title, false) { this.spot = spot; }
        // messages of the other pills, and the wheel
        protected override bool Hear(ref Message m) { return (m.Msg >= 0xC000 || m.Msg == 0x20A) && spot.Hear((uint)m.Msg, m.WParam, m.LParam); }
    }

    // The small card above the pill while the pointer rests on it.
    internal sealed class PillTip : LayeredWindow
    {
        public PillTip() : base("PhoneSend tip", true) { }

        public void Show(Rectangle pill, float scale, string connection, string news, bool canMove)
        {
            if (pill.IsEmpty) return;
            List<string> lines = new List<string>();
            if (news != null) lines.Add(news + " from your phone. Paste with Ctrl+V.");
            lines.Add("Click to open. Drop a file here to send it.");
            if (canMove) lines.Add("Drag it left or right to move it.");
            Func<float, int> px = delegate(float size) { return (int)Math.Round(size * scale); };
            using (Font bold = new Font("Segoe UI Semibold", 13 * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font plain = new Font("Segoe UI", 12 * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Bitmap probe = new Bitmap(1, 1))
            using (Graphics measure = Graphics.FromImage(probe))
            {
                const string Name = "PhoneSend";
                float nameWidth = measure.MeasureString(Name, bold).Width, width = nameWidth + px(12) + measure.MeasureString(connection, plain).Width;
                foreach (string line in lines) width = Math.Max(width, measure.MeasureString(line, plain).Width);
                int lineHeight = px(19), full = (int)Math.Ceiling(width) + px(24), height = px(18) + px(20) + lines.Count * lineHeight;
                using (LayeredSurface surface = new LayeredSurface(full, height))
                {
                    RectangleF body = new RectangleF(0, 0, full, height);
                    Look.FillRound(surface.Graphics, body, px(8), Look.Page);
                    Look.DrawRound(surface.Graphics, body, px(8), Look.Line, 1);
                    using (SolidBrush ink = new SolidBrush(Look.Ink))
                    using (SolidBrush gray = new SolidBrush(Look.Gray))
                    using (SolidBrush state = new SolidBrush(connection == Receiver.Connected ? Look.Green : Look.Orange))
                    {
                        surface.Graphics.PixelOffsetMode = PixelOffsetMode.Default; // sharp letters
                        surface.Graphics.DrawString(Name, bold, ink, px(12), px(8));
                        surface.Graphics.DrawString(connection, plain, state, px(12) + nameWidth + px(4), px(9));
                        for (int i = 0; i < lines.Count; i++) surface.Graphics.DrawString(lines[i], plain, gray, px(12), px(29) + i * lineHeight);
                    }
                    Rectangle area = Native.MainScreen(true);
                    int x = Math.Max(area.Left + px(8), Math.Min(pill.Left + (pill.Width - full) / 2, area.Right - full - px(8)));
                    int y = Math.Min(pill.Top, area.Bottom) - height - px(8);
                    if (y < area.Top) y = pill.Bottom + px(8);
                    Present(surface, new Point(x, y), 255);
                    SetShown(true);
                }
            }
        }
    }

    // -------------------------------------------------------------- Tray icon

    // On some keyboards, such as the Polish one, Ctrl+Alt+C is the same as the right Alt key with C and types a letter.
    // It has to stay a letter there: whoever writes a word must not send the clipboard with it.
    internal static class Keyboards
    {
        [DllImport("user32.dll")]
        private static extern int GetKeyboardLayoutList(int size, [Out] IntPtr[] layouts);
        [DllImport("user32.dll")]
        private static extern uint MapVirtualKeyEx(uint key, uint kind, IntPtr layout);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ToUnicodeEx(uint key, uint scan, byte[] state, [Out] char[] typed, int size, uint flags, IntPtr layout);

        // the letter on one of the user's keyboards, or null when none types anything
        public static string LetterOfShortcut()
        {
            IntPtr[] layouts = new IntPtr[64];
            int count = GetKeyboardLayoutList(layouts.Length, layouts);
            for (int i = 0; i < count; i++)
            {
                string letter = LetterOf(layouts[i]);
                if (letter != null) return letter;
            }
            return null;
        }

        internal static string LetterOf(IntPtr layout)
        {
            byte[] held = new byte[256];
            foreach (Keys key in new Keys[] { Keys.ControlKey, Keys.Menu, Keys.LControlKey, Keys.RMenu }) held[(int)key] = 0x80;
            char[] typed = new char[8];
            const uint LeaveKeyboardAlone = 4; // else an accent that waits for its letter would be lost
            int count = ToUnicodeEx((uint)Keys.C, MapVirtualKeyEx((uint)Keys.C, 0, layout), held, typed, typed.Length, LeaveKeyboardAlone, layout);
            return count == 0 || char.IsControl(typed[0]) ? null : typed[0].ToString(); // below nought: an accent
        }
    }

    internal class TrayApp : ApplicationContext, IReceiverHost, IWindowHost, IPillHost
    {
        private const int LongestTooltip = 63;
        private const int LongestTitle = 60;
        private const int LongestText = 250;
        private const string PillOption = "pill", PinOption = "pinned", DockOption = "pillPlace", TaskbarOption = "pillTaskbar", LockOption = "pillLocked", StackOption = "pillStack", TurnOption = "pillTurn", QuietOption = "pillQuiet", LetterOption = "letterTold";

        private readonly AppEnvironment environment;
        private readonly Settings settings;
        private readonly NotifyIcon icon = new NotifyIcon();
        private readonly ShortcutWindow window;
        private readonly TextHistory history;
        private MainWindow mainWindow; // null until it is opened for the first time
        private volatile Pill pill;    // null while it is switched off, which can happen in the middle of a transfer
        private Report lastProblem;    // for the window, when the user comes to see what went wrong
        private DateTime problemTold = DateTime.MinValue;
        private readonly BlockingCollection<Outgoing> outbox = new BlockingCollection<Outgoing>();
        private readonly Sender sender;
        private readonly Receiver receiver;
        private readonly Thread receiverThread;
        private readonly InstanceLink link;
        private volatile bool ending;
        private volatile string connection = "Connecting...";
        private volatile bool sending;

        private volatile bool hasNotices;
        private bool wantsShortcut;
        private BarStyle appearance = BarStyle.Default;
        public bool HasShortcut { get; private set; }

        // Only the hub's options file. Read it once, on the main thread.
        private void ReadOptions()
        {
            string file = environment.HubOptionsFile;
            string[] lines;
            try { lines = file != null && File.Exists(file) ? File.ReadAllLines(file) : new string[0]; }
            catch (IOException e) { ErrorLog.Write(e); return; }
            catch (UnauthorizedAccessException e) { ErrorLog.Write(e); return; }

            var next = new BarStyle();
            bool show = settings.GetOption(PillOption, 1) != 0, shortcut = true, notices = true;
            foreach (string line in lines)
            {
                if (next.Read(line)) continue;
                int at = line.IndexOf('=');
                if (at < 1) continue;
                bool on = line.Substring(at + 1).Trim() != "0";
                switch (line.Substring(0, at).Trim().ToLowerInvariant())
                {
                    case "pill": show = on; break;
                    case "shortcut": shortcut = on; break;
                    case "notices": notices = on; break;
                }
            }
            hasNotices = notices;
            appearance = next;
            if (environment.HasPill && show)
            {
                if (pill == null) StartPill(); else pill.Restyle(next);
            }
            else if (pill != null) StopPill();
            ShowIcon();
            if (shortcut == wantsShortcut) return;
            wantsShortcut = shortcut;
            if (!shortcut)
            {
                if (HasShortcut) window.GiveUpShortcut();
                HasShortcut = false;
                return;
            }
            string typed = environment.LetterOfShortcut();
            if (typed != null) { TellAboutLetter(typed); return; }
            HasShortcut = window.RegisterShortcut();
            if (!HasShortcut) Notify(new Report("Ctrl+Alt+C is not available",
                "Another program uses it. Right-click the PhoneSend " + Place + " and choose \"Send clipboard now\".", true));
        }

        // True when Telegram no longer accepts the token.
        public bool NeedsSetup { get; private set; }

        public TrayApp(AppEnvironment environment, Settings settings)
        {
            this.environment = environment;
            this.settings = settings;

            icon.Icon = AppIcon.Load(SystemInformation.SmallIconSize);
            BarMenu.Failed = ErrorLog.Write;
            icon.MouseClick += delegate(object source, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ToggleWindow(); else if (e.Button == MouseButtons.Right) NewMenu().OpenAtPointer(); };
            icon.BalloonTipClicked += delegate { notice = false; ShowWindow(); ShowIcon(); };
            icon.BalloonTipClosed += delegate { notice = false; ShowIcon(); };
            noticeTimer.Interval = 15000; // Windows does not always say that a notice is gone, for example when it shows none
            noticeTimer.Tick += delegate { noticeTimer.Stop(); notice = false; ShowIcon(); };
            ShowState();

            window = new ShortcutWindow(ShortcutPressed);
            iconTimer.Interval = 6000; // long enough for a taskbar that starts again
            iconTimer.Tick += delegate { iconTimer.Stop(); isLost = !hasPlace; ShowIcon(); };
            history = new TextHistory(environment.HistoryFile);
            history.Changed += OnHistoryChanged;
            sender = new Sender(new TelegramClient(environment.Server, settings.Token), settings.Owner, Thread.Sleep);
            sender.Progress = delegate(double part)
            {
                Pill shown = pill;
                if (shown != null) shown.ShowSending(part);
            };
            receiver = new Receiver(new TelegramClient(environment.Server, settings.Token), settings.Owner,
                environment.ReceiveFolder, settings, this, history);
            receiverThread = new Thread(ReceiveAll);
            receiverThread.IsBackground = true;
            link = new InstanceLink(environment.InstanceName, OnCommand);
        }

        public void Start()
        {
            ErrorLog.Written += OnUnexpected;
            if (environment.InHub) HubLink.Listen(delegate { OnMainThread(ReadOptions); });
            ReadOptions();
            string problem = history.Load(environment.PlainHistoryFile);
            if (problem != null) Notify(new Report("Saved texts", problem, true));
            SystemEvents.PowerModeChanged += OnPowerChanged;
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
            NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
            Thread sendThread = new Thread(SendAll);
            sendThread.IsBackground = true;
            sendThread.Start();
            receiverThread.Start();
            link.Start();
            if (!string.IsNullOrEmpty(environment.QuitSignal)) WaitForHub(environment.QuitSignal);
        }

        private void ShortcutPressed()
        {
            string typed = environment.LetterOfShortcut(); // a keyboard may have been added since the start
            if (typed == null) { SendClipboard(); return; }
            window.GiveUpShortcut();
            HasShortcut = false;
            TellAboutLetter(typed);
        }

        private void TellAboutLetter(string typed)
        {
            if (settings.GetOption(LetterOption, 0) != 0) return; // once is enough
            Try(delegate { settings.SetOption(LetterOption, 1); });
            Notify(new Report("Ctrl+Alt+C stays a letter", "On your keyboard it types \"" + typed
                + "\", so PhoneSend does not use it. Right-click the PhoneSend " + Place + " and choose \"Send clipboard now\".", true));
        }

        // Pill Hub ends the program when the user switches it off there, and before it installs an update.
        private void WaitForHub(string signal)
        {
            Thread thread = new Thread(delegate()
            {
                using (EventWaitHandle quit = new EventWaitHandle(false, EventResetMode.ManualReset, signal)) quit.WaitOne();
                OnMainThread(delegate { ExitThread(); });
            });
            thread.IsBackground = true;
            thread.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !ending)
            {
                ending = true;
                ErrorLog.Written -= OnUnexpected;
                SystemEvents.PowerModeChanged -= OnPowerChanged;
                SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
                NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
                receiver.Stop();
                settings.Close();
                history.Close();
                link.Stop();
                outbox.CompleteAdding();
                StopPill();
                if (mainWindow != null) mainWindow.Dispose();
                iconTimer.Dispose();
                noticeTimer.Dispose();
                icon.Visible = false;
                icon.Dispose();
                if (BarMenu.Current != null) BarMenu.Current.Destroy();
                window.Dispose();
            }
            base.Dispose(disposing);
        }

        private void OnPowerChanged(object source, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) receiver.Kick();
        }

        private void OnNetworkChanged(object source, NetworkAvailabilityEventArgs e)
        {
            if (e.IsAvailable) receiver.Kick();
        }

        // Windows changed between dark and light: the next window has the new colors.
        private void OnPreferenceChanged(object source, UserPreferenceChangedEventArgs e)
        {
            OnMainThread(delegate
            {
                if (!Look.Follow()) return;
                if (mainWindow == null || mainWindow.HasDraft) return; // what was typed is worth more than the color
                bool wasOpen = mainWindow.IsOpen;
                mainWindow.Dispose();
                mainWindow = null;
                if (wasOpen) ShowWindow();
            });
        }

        // Something that nobody foresaw. It is in the log; PhoneSend goes on.
        private void OnUnexpected()
        {
            OnMainThread(delegate
            {
                if ((DateTime.UtcNow - problemTold).TotalMinutes < 5) return; // once is enough
                problemTold = DateTime.UtcNow;
                Notify(new Report("Something went wrong", "PhoneSend keeps running. If it does not work as usual, exit it and start it again.", true));
            });
        }

        private void OnHistoryChanged() { OnMainThread(delegate { if (mainWindow != null) mainWindow.ShowTexts(); }); }

        // ---- the icon by the clock

        // It is there only while the pill is not: when it is switched off, or finds no bar. Windows shows a notice only
        // together with an icon, so it also comes for as long as one is on the screen.
        private readonly System.Windows.Forms.Timer iconTimer = new System.Windows.Forms.Timer(), noticeTimer = new System.Windows.Forms.Timer();
        private bool hasPlace, isLost, notice;

        private void ShowIcon()
        {
            if (!ending) icon.Visible = pill == null || isLost || notice;
        }

        public void PillShows(bool shown)
        {
            OnMainThread(delegate
            {
                hasPlace = shown;
                iconTimer.Stop();
                if (shown) isLost = false;
                else iconTimer.Start();
                ShowIcon();
            });
        }

        // what a right-click has to be made on
        private string Place { get { return pill != null && !isLost ? "pill" : "icon by the clock"; } }

        // ---- the pill

        private void StartPill()
        {
            hasPlace = isLost = false;
            iconTimer.Start();
            BarPlace place = new BarPlace();
            place.DockHome = ReadPlace(DockOption);
            place.TaskbarHome = ReadPlace(TaskbarOption);
            place.Locked = IsPillLocked && (place.DockHome >= 0 || place.TaskbarHome >= 0);
            place.Stack = (int)settings.GetOption(StackOption, 0); // with whom it shares its place, and which was in front
            place.Turn = (int)settings.GetOption(TurnOption, 0);
            place.Quiet = settings.GetOption(QuietOption, 0) != 0;
            pill = new Pill(this, place, appearance);
            pill.SecondPress = delegate
            {
                OnMainThread(delegate { if (mainWindow != null && mainWindow.IsOpen) mainWindow.Dismiss(); });
            };
            pill.Start();
            pill.ShowConnection(connection);
        }

        private bool IsPillLocked { get { return settings.GetOption(LockOption, 0) != 0; } }

        private int ReadPlace(string option)
        {
            long place = settings.GetOption(option, -1);
            return place < 0 || place > BarPlace.Whole ? -1 : (int)place;
        }

        public void PillMoved(BarPlace spot)
        {
            int dock = spot.DockHome, taskbar = spot.TaskbarHome;
            bool locked = spot.Locked, quiet = spot.Quiet;
            int stack = spot.Stack, turn = spot.Turn;
            OnMainThread(delegate
            {
                Try(delegate
                {
                    settings.SetOption(DockOption, dock < 0 ? (long?)null : dock);
                    settings.SetOption(TaskbarOption, taskbar < 0 ? (long?)null : taskbar);
                    settings.SetOption(LockOption, locked ? 1 : (long?)null);
                    settings.SetOption(StackOption, stack == 0 ? (long?)null : stack);
                    settings.SetOption(TurnOption, turn == 0 ? (long?)null : turn);
                    settings.SetOption(QuietOption, quiet ? 1 : (long?)null);
                });
            });
        }

        private void StopPill()
        {
            Pill old = pill;
            pill = null;
            if (old != null) old.Dispose();
        }

        private void SwitchPill(bool on)
        {
            if (on) StartPill();
            else StopPill();
            ShowIcon();
            Try(delegate { settings.SetOption(PillOption, on ? (long?)null : 0); });
        }

        public void PillClicked(Rectangle from)
        {
            OnMainThread(ToggleWindow);
        }

        private void ToggleWindow()
        {
            if (mainWindow != null && mainWindow.IsOpen) mainWindow.Dismiss();
            else if (mainWindow == null || !mainWindow.WasJustLeft) ShowWindow(); // the click that left the window also closed it
        }

        // For the pill and for the icon beside the clock.
        private BarMenu NewMenu()
        {
            BarMenu menu = new BarMenu();
            Pill shown = pill;
            menu.Add("\uE724", "Open PhoneSend", shown != null ? "or click the pill" : "or click the icon", ShowWindow);
            menu.Add("\uE77F", "Send clipboard now", HasShortcut ? "or press Ctrl+Alt+C" : null, SendClipboard);
            menu.Add("\uE8B7", "Open FromPhone folder", null, OpenFolder);
            menu.Add("\uE74D", "Remove from this PC", "asks first", delegate { Remove(); });
            PillLines.Place(menu, shown != null && shown.CanMove, IsPillLocked, shown != null && shown.CanReset,
                delegate(bool locked) { if (pill != null) pill.SetLocked(locked); }, delegate { if (pill != null) pill.ResetPlace(); });
            PillLines.Stack(menu, shown != null && shown.Shares, shown != null && shown.ByHand, shown != null && shown.LetsNews,
                delegate(bool on) { if (pill != null) pill.SetNews(on); }, delegate { if (pill != null) pill.TakeOut(); });
            if (!environment.InHub) // else Pill Hub has these
            {
                if (environment.HasPill) menu.Add("\uE7B3", "Show on the taskbar", null, shown != null, delegate { SwitchPill(pill == null); });
                bool starts = false;
                Try(delegate { starts = WindowsEntries.StartsWithWindows(environment); });
                PillLines.Start(menu, starts, delegate { Try(delegate { WindowsEntries.SetStartWithWindows(environment, !WindowsEntries.StartsWithWindows(environment)); }); });
            }
            PillLines.End(menu, "phonesend", "PhoneSend", Exit);
            return menu;
        }

        public void PillMenu(Rectangle from)
        {
            OnMainThread(delegate
            {
                if (BarMenu.Current != null) BarMenu.Current.Destroy(); // the second right-click closes it
                else NewMenu().Open(from);
            });
        }

        public void PillDropped(Outgoing item)
        {
            OnMainThread(delegate
            {
                if (item == null) Notify(sender.Send(null));
                else if (!outbox.IsAddingCompleted) outbox.Add(item);
            });
        }

        private void OnCommand(string command, string[] files)
        {
            if (command == "send") SendFiles(files);
            else if (command == "show") OnMainThread(ShowWindow);
        }

        // ---- sending

        public void SendFiles(string[] files)
        {
            if (files.Length > 0 && !outbox.IsAddingCompleted) outbox.Add(Outgoing.FromFiles(files));
        }

        // For the window. When the window is closed in the meantime, a notification tells the result.
        public void SendText(string text, Action<Report> done)
        {
            MainWindow from = mainWindow;
            Outgoing item = new Outgoing();
            item.Text = text;
            item.Done = delegate(Report report)
            {
                bool isSeen = from != null && !from.IsDisposed && from.IsOpen;
                if (from != null && !from.IsDisposed) done(report);
                if (!isSeen) ShowNotification(report);
            };
            outbox.Add(item);
        }

        public void SendClipboard()
        {
            Outgoing item;
            try { item = ClipboardAccess.Read(); }
            catch (ExternalException)
            {
                Notify(new Report("Not sent", "Another program is blocking the clipboard. Try again.", true));
                return;
            }
            if (item == null) Notify(sender.Send(null));
            else outbox.Add(item);
        }

        private void SendAll()
        {
            foreach (Outgoing item in outbox.GetConsumingEnumerable())
            {
                sending = true;
                ShowState();
                Pill shown = pill;
                if (shown != null) shown.ShowSending(-1);
                Report report;
                try { report = sender.Send(item); }
                catch (Exception e)
                {
                    // Later items must still be sent.
                    ErrorLog.Write(e);
                    report = new Report("Not sent", "Something unexpected happened. Try again.", true);
                }
                sending = false;
                ShowState();
                shown = pill;
                if (shown != null) shown.ShowSent(!report.IsProblem);
                Action<Report> done = item.Done;
                if (done == null) Notify(report);
                else OnMainThread(delegate { done(report); });
            }
        }

        public void ChooseFiles()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Send files to your phone";
                dialog.Multiselect = true;
                dialog.RestoreDirectory = true;
                if (dialog.ShowDialog(mainWindow) == DialogResult.OK) SendFiles(dialog.FileNames);
            }
        }

        public bool IsPinned
        {
            get { return settings.GetOption(PinOption, 0) != 0; }
            set { Try(delegate { settings.SetOption(PinOption, value ? 1 : (long?)null); }); }
        }

        // ---- receiving

        private void ReceiveAll()
        {
            while (!ending)
            {
                try
                {
                    receiver.Run();
                    return; // it was asked to stop
                }
                catch (Exception e)
                {
                    ErrorLog.Write(e);
                    SetStatus("Something went wrong. Trying again...");
                }
                Thread.Sleep(5000);
            }
        }

        public void SetClipboard(Incoming item)
        {
            try { window.Invoke((MethodInvoker)delegate { ClipboardAccess.Write(item); }); }
            catch (InvalidOperationException)
            {
                if (!ending) throw;
                // Not delivered: the item stays unconfirmed and comes again at the next start.
                throw new ExternalException("PhoneSend is closing.");
            }
        }

        public void SetStatus(string text)
        {
            if (connection == text) return;
            connection = text;
            ShowState();
        }

        public void TokenRefused()
        {
            OnMainThread(delegate
            {
                NeedsSetup = true;
                ExitThread();
            });
        }

        // ---- icon and menu

        private void ShowState()
        {
            string text = Shorten("PhoneSend: " + (sending ? "Sending..." : connection), LongestTooltip);
            OnMainThread(delegate
            {
                icon.Text = text;
                if (mainWindow != null) mainWindow.ShowConnection(connection);
                if (pill != null) pill.ShowConnection(connection);
            });
        }

        public void Notify(Report report)
        {
            OnMainThread(delegate { ShowNotification(report); });
        }

        protected virtual void ShowNotification(Report report)
        {
            if (report.IsProblem) lastProblem = report;
            else if (report.News == null) lastProblem = null; // sending works again
            if (report.News != null && pill != null) pill.ShowNews(report.News);
            if (!hasNotices && !report.IsProblem) return; // problems are always told
            notice = true;
            noticeTimer.Stop();
            noticeTimer.Start();
            ShowIcon();
            icon.ShowBalloonTip(5000, Shorten(report.Title, LongestTitle), Shorten(report.Text, LongestText),
                report.IsProblem ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }

        private static string Shorten(string text, int longest)
        {
            if (text.Length <= longest) return text;
            int length = longest - 3;
            if (char.IsHighSurrogate(text[length - 1])) length--;
            return text.Substring(0, length) + "...";
        }

        public void ShowWindow()
        {
            if (mainWindow == null || mainWindow.IsDisposed) mainWindow = new MainWindow(history, this, connection);
            mainWindow.OpenFrom(pill == null ? Rectangle.Empty : pill.Bounds);
            if (lastProblem != null) mainWindow.ShowReport(lastProblem);
            lastProblem = null;
            if (pill != null) pill.Seen();
        }

        public void OpenFolder()
        {
            Try(delegate
            {
                Directory.CreateDirectory(environment.ReceiveFolder);
                environment.Launch("explorer.exe", "\"" + environment.ReceiveFolder + "\"");
            });
        }

        private void Remove()
        {
            if (!ConfirmRemoval()) return;
            Try(delegate
            {
                receiver.Stop();
                WindowsEntries.Remove(environment, settings, history);
                ExitThread();
            });
        }

        protected virtual bool ConfirmRemoval()
        {
            return MessageBox.Show("Remove PhoneSend's settings, saved texts and menu entries from this PC?\n\nThe files in FromPhone stay. "
                + "The bot chat stays on your phone until you delete it there.\n\nAfterwards you can delete PhoneSend.exe.", "PhoneSend",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK;
        }

        // Closes the program and keeps its setup. Telegram keeps new messages for up to 24 hours.
        private void Exit()
        {
            if ((sending || outbox.Count > 0) && !ConfirmExitWhileSending()) return;
            ExitThread();
        }

        protected virtual bool ConfirmExitWhileSending()
        {
            return MessageBox.Show("Something is still being sent to your phone. Exit anyway?", "PhoneSend",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK;
        }

        // Runs something that Windows can refuse, and tells the user when it does.
        private void Try(Action action)
        {
            string problem;
            try
            {
                action();
                return;
            }
            catch (IOException e) { problem = e.Message; }
            catch (UnauthorizedAccessException e) { problem = e.Message; }
            catch (SecurityException e) { problem = e.Message; }
            catch (System.ComponentModel.Win32Exception e) { problem = e.Message; }
            catch (LocalFileException e) { problem = e.Message; }
            Notify(new Report("That did not work", problem, true));
        }

        private void OnMainThread(MethodInvoker action)
        {
            if (ending) return;
            try
            {
                if (window != null && window.InvokeRequired) window.BeginInvoke(action);
                else action();
            }
            catch (InvalidOperationException)
            {
                if (!ending) throw;
            }
        }

        // Invisible; receives the global shortcut and runs work on the main thread.
        private sealed class ShortcutWindow : Form
        {
            private const int HotkeyMessage = 0x0312;
            private const uint AltControlNoRepeat = 0x0001 | 0x0002 | 0x4000;
            private readonly Action pressed;

            [DllImport("user32.dll", SetLastError = true)]
            private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
            [DllImport("user32.dll")]
            private static extern bool UnregisterHotKey(IntPtr window, int id);

            public ShortcutWindow(Action pressed)
            {
                this.pressed = pressed;
                Text = "PhoneSend shortcut";
                CreateHandle();
            }

            // Windows removes the shortcut by itself when the window is gone.
            public bool RegisterShortcut()
            {
                return RegisterHotKey(Handle, 1, AltControlNoRepeat, (uint)Keys.C);
            }

            public void GiveUpShortcut() { UnregisterHotKey(Handle, 1); }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == HotkeyMessage) pressed();
                else base.WndProc(ref m);
            }
        }
    }

    // ----------------------------------------------------------------- Program

    internal static class Program
    {
        private const string SendArgument = "--send"; // followed by files; used by "Send to > Phone"

        private const string BackgroundArgument = "--background"; // used when Windows starts the program

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int process);

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid folder, uint flags, IntPtr token, out IntPtr path);

        [STAThread]
        private static int Main(string[] args)
        {
            SetProcessDPIAware();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException, false); // on every thread
            AppDomain.CurrentDomain.UnhandledException += delegate(object source, UnhandledExceptionEventArgs e)
            {
                Exception problem = e.ExceptionObject as Exception;
                if (problem != null) ErrorLog.Write(problem);
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            return Run(args, RealEnvironment());
        }

        private static AppEnvironment RealEnvironment()
        {
            AppEnvironment environment = new AppEnvironment();
            environment.Server = TelegramClient.RealServer;
            environment.ExeFile = Application.ExecutablePath;
            environment.SettingsFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneSend");
            environment.SendToFolder = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
            environment.DownloadsFolder = FindDownloads();
            environment.RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
            environment.HasPill = true;
            environment.InHub = Environment.GetEnvironmentVariable("PILLHUB") == "1";
            environment.QuitSignal = Environment.GetEnvironmentVariable("PILLHUB_QUIT");
            using (WindowsIdentity user = WindowsIdentity.GetCurrent())
                environment.InstanceName = "PhoneSend-" + user.User.Value;
            environment.Launch = delegate(string program, string arguments)
            {
                ProcessStartInfo start = new ProcessStartInfo(program, arguments);
                start.UseShellExecute = false;
                start.CreateNoWindow = true;
                start.WorkingDirectory = Environment.SystemDirectory; // keeps no other folder in use
                using (Process.Start(start)) { }
            };
            environment.ShowMessage = delegate(string text)
            {
                MessageBox.Show(text, "PhoneSend", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            return environment;
        }

        // The user may have moved the Downloads folder, so Windows is asked where it is.
        private static string FindDownloads()
        {
            IntPtr path;
            int result = SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out path);
            try
            {
                if (result == 0) return Marshal.PtrToStringUni(path);
            }
            finally { Marshal.FreeCoTaskMem(path); }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        internal static int Run(string[] args, AppEnvironment environment)
        {
            string[] files = new string[0];
            if (args.Length > 1 && args[0] == SendArgument)
            {
                files = new string[args.Length - 1];
                Array.Copy(args, 1, files, 0, files.Length);
            }
            bool showWindow = args.Length == 0;

            using (Mutex single = new Mutex(false, @"Global\" + environment.InstanceName))
            {
                if (!Take(single))
                {
                    HandOver(files, showWindow, environment);
                    return 0;
                }
                ErrorLog.Use(environment.ErrorFile);
                ErrorLog.WatchThisThread();
                try { RunOnlyInstance(environment, files, showWindow); }
                finally
                {
                    ErrorLog.LeaveThisThread();
                    single.ReleaseMutex();
                }
            }
            return 0;
        }

        private static bool Take(Mutex mutex)
        {
            try { return mutex.WaitOne(0); }
            catch (AbandonedMutexException) { return true; } // the last program was ended by force
        }

        // Another PhoneSend is running: it gets the files, or shows its window.
        private static void HandOver(string[] files, bool showWindow, AppEnvironment environment)
        {
            if (files.Length == 0 && !showWindow) return;
            const int AnyProcess = -1;
            AllowSetForegroundWindow(AnyProcess); // else Windows would only let its window blink in the taskbar
            if (!InstanceLink.Send(environment.InstanceName, files.Length > 0 ? "send" : "show", files, 5000))
                environment.ShowMessage("PhoneSend is not ready. Finish its setup, then try again.");
        }

        private static void RunOnlyInstance(AppEnvironment environment, string[] files, bool showWindow)
        {
            Settings settings = Settings.Load(environment.SettingsFile);
            string notice = null;
            while (true)
            {
                bool setUpNow = settings == null;
                bool? startWithWindows = null;
                if (setUpNow)
                {
                    using (SetupForm form = new SetupForm(environment, notice))
                    {
                        Application.Run(form);
                        settings = form.Result;
                        startWithWindows = form.StartWithWindows;
                    }
                    if (settings == null) return; // the user closed the window
                    try { settings.Save(); }
                    catch (LocalFileException e) { environment.ShowMessage(e.Message); }
                }
                string problem = WindowsEntries.Refresh(environment, startWithWindows);

                using (TrayApp app = new TrayApp(environment, settings))
                {
                    app.Start();
                    if (problem != null)
                        app.Notify(new Report("PhoneSend works, but not completely", problem, true));
                    else if (setUpNow)
                        app.Notify(new Report("PhoneSend is ready", app.HasShortcut ? "Copy something and press Ctrl+Alt+C to send it to your phone."
                            : "Copy something, right-click the PhoneSend icon and choose \"Send clipboard now\".", false));
                    app.SendFiles(files);
                    if (showWindow || setUpNow) app.ShowWindow();
                    Application.Run(app);
                    if (!app.NeedsSetup) return;
                }
                settings = null;
                files = new string[0];
                notice = "Telegram no longer accepts the token of this bot. Paste a new one from @BotFather.";
            }
        }

    }
}
