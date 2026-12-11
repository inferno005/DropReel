// DropReel - drop a YouTube link, get a Premiere Pro-ready file.
// Written in C# 5 so it compiles with the csc.exe that ships with Windows (.NET Framework 4.8).
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

[assembly: AssemblyTitle("DropReel")]
[assembly: AssemblyDescription("Drop a YouTube link, get a Premiere Pro-ready file")]
[assembly: AssemblyProduct("DropReel")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace DropReel
{
    public enum JobState { Queued, Running, Done, Failed, Cancelled }

    public class Fmt
    {
        public string Key, Chip, Label, Args;
        public bool Audio;
        public Fmt(string key, string chip, string label, bool audio, string args)
        { Key = key; Chip = chip; Label = label; Audio = audio; Args = args; }
    }

    static class Ui
    {
        public static Brush B(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
        public static readonly Brush Blue = B("#2F6FDB"), Green = B("#2E9E5B"), Red = B("#E0565B"),
            Muted = B("#8B8E97"), Track = B("#C9CDD5"), Amber = B("#E0A100");
    }

    public class Job : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        void N(string p) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(p)); }

        public string Url;
        public Fmt Format;
        public string OutputDir, FilePath, Error;
        public JobState State;
        public bool RetriedAfterUpdate;
        public StringBuilder Log = new StringBuilder();

        string _title, _sub, _status, _ptext, _speed, _size, _glyph, _aglyph, _atip;
        Brush _sbrush, _bbrush;
        double _pct;

        public string Title { get { return _title; } set { _title = value; N("Title"); } }
        public string Subtitle { get { return _sub; } set { _sub = value; N("Subtitle"); } }
        public string StatusText { get { return _status; } set { _status = value; N("StatusText"); } }
        public string ProgressText { get { return _ptext; } set { _ptext = value; N("ProgressText"); } }
        public string Speed { get { return _speed; } set { _speed = value; N("Speed"); } }
        public string Size { get { return _size; } set { _size = value; N("Size"); } }
        public string Glyph { get { return _glyph; } set { _glyph = value; N("Glyph"); } }
        public string ActionGlyph { get { return _aglyph; } set { _aglyph = value; N("ActionGlyph"); } }
        public string ActionTip { get { return _atip; } set { _atip = value; N("ActionTip"); } }
        public Brush StatusBrush { get { return _sbrush; } set { _sbrush = value; N("StatusBrush"); } }
        public Brush BarBrush { get { return _bbrush; } set { _bbrush = value; N("BarBrush"); } }
        public double Percent { get { return _pct; } set { _pct = Math.Max(0, Math.Min(100, value)); N("Percent"); } }
        public string UrlText { get { return Url; } }

        public Job(string url, Fmt fmt, string dir)
        {
            Url = url; Format = fmt; OutputDir = dir;
            Title = ShortUrl(url);
            Glyph = fmt.Audio ? "" : "";
            Size = "—";
            SetQueued();
        }

        static string ShortUrl(string u)
        {
            return Regex.Replace(u, @"^https?://(www\.|m\.)?", "");
        }

        public void SetQueued()
        {
            State = JobState.Queued;
            Subtitle = Format.Label + " · waiting";
            StatusText = "Queued"; StatusBrush = Ui.Muted; BarBrush = Ui.Track;
            Percent = 0; ProgressText = ""; Speed = "";
            ActionGlyph = ""; ActionTip = "Remove from queue";
        }
        public void SetRunning()
        {
            State = JobState.Running;
            StatusText = "Starting"; StatusBrush = Ui.Blue; BarBrush = Ui.Blue;
            Percent = 0; ProgressText = "0%"; Speed = "";
            ActionGlyph = ""; ActionTip = "Cancel";
        }
        public void SetDone()
        {
            State = JobState.Done;
            Percent = 100; ProgressText = "100%"; Speed = "";
            StatusText = "Ready"; StatusBrush = Ui.Green; BarBrush = Ui.Green;
            ActionGlyph = ""; ActionTip = "Show in folder";
        }
        public void SetFailed(string msg)
        {
            State = JobState.Failed;
            StatusText = "Failed"; StatusBrush = Ui.Red; BarBrush = Ui.Red; Speed = "";
            Subtitle = msg;
            ActionGlyph = ""; ActionTip = "Retry";
        }
        public void SetCancelled()
        {
            State = JobState.Cancelled;
            StatusText = "Cancelled"; StatusBrush = Ui.Muted; BarBrush = Ui.Track; Speed = "";
            ActionGlyph = ""; ActionTip = "Retry";
        }
    }

    // ------------------------------------------------------------------ tools
    static class Tools
    {
        // DROPREEL_HOME / DROPREEL_TOOLS_ONLY exist for testing a clean first run.
        public static readonly string Home = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DROPREEL_HOME"))
            ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DropReel")
            : Environment.GetEnvironmentVariable("DROPREEL_HOME");
        static readonly bool ToolsOnly = Environment.GetEnvironmentVariable("DROPREEL_TOOLS_ONLY") == "1";
        public static readonly string Dir = System.IO.Path.Combine(Home, "bin");
        public static string YtDlp, FFmpeg, Deno;

        public static string Find(string exe)
        {
            var cands = new List<string>();
            cands.Add(System.IO.Path.Combine(Dir, exe));
            if (ToolsOnly) return File.Exists(cands[0]) ? cands[0] : null;
            cands.Add(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, exe));
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                var t = d.Trim().Trim('"');
                if (t.Length > 0) { try { cands.Add(System.IO.Path.Combine(t, exe)); } catch { } }
            }
            var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            cands.Add(System.IO.Path.Combine(la, @"Microsoft\WinGet\Links", exe));
            cands.Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".deno\bin", exe));
            foreach (var c in cands) { try { if (File.Exists(c)) return c; } catch { } }
            var pk = System.IO.Path.Combine(la, @"Microsoft\WinGet\Packages");
            try
            {
                if (Directory.Exists(pk))
                    foreach (var f in Directory.EnumerateFiles(pk, exe, SearchOption.AllDirectories)) return f;
            }
            catch { }
            return null;
        }

        public static async Task EnsureAsync(Action<string, double> progress)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Directory.CreateDirectory(Dir);
            YtDlp = Find("yt-dlp.exe"); FFmpeg = Find("ffmpeg.exe"); Deno = Find("deno.exe");

            if (YtDlp == null)
            {
                await Download("https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe",
                               System.IO.Path.Combine(Dir, "yt-dlp.exe"), "yt-dlp", progress);
                YtDlp = System.IO.Path.Combine(Dir, "yt-dlp.exe");
            }
            if (FFmpeg == null)
            {
                var zip = System.IO.Path.Combine(Dir, "ffmpeg.zip");
                await Download("https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip",
                               zip, "ffmpeg", progress);
                progress("Unpacking ffmpeg", -1);
                await Task.Run(() => ExtractExes(zip, "ffmpeg.exe", "ffprobe.exe"));
                File.Delete(zip);
                FFmpeg = System.IO.Path.Combine(Dir, "ffmpeg.exe");
            }
            if (Deno == null)
            {
                var zip = System.IO.Path.Combine(Dir, "deno.zip");
                try
                {
                    await Download("https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip",
                                   zip, "deno", progress);
                    progress("Unpacking deno", -1);
                    await Task.Run(() => ExtractExes(zip, "deno.exe"));
                    File.Delete(zip);
                    Deno = System.IO.Path.Combine(Dir, "deno.exe");
                }
                catch { Deno = null; } // optional: yt-dlp still works for many videos without it
            }
        }

        // Resumable download with stall detection: a connection that goes quiet for 30 s is dropped
        // and resumed from where it stopped (up to 6 attempts).
        static async Task Download(string url, string dest, string name, Action<string, double> progress)
        {
            var tmp = dest + ".part";
            var ui = System.Threading.SynchronizationContext.Current;
            Action<double> report = pct =>
            {
                if (ui != null) ui.Post(_ => progress("Downloading " + name, pct), null);
                else progress("Downloading " + name, pct);
            };
            Exception last = null;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    await Task.Run(() => DownloadOnce(url, tmp, report));
                    if (File.Exists(dest)) File.Delete(dest);
                    File.Move(tmp, dest);
                    return;
                }
                catch (Exception ex) { last = ex; }
                await Task.Delay(1500 * (attempt + 1));
            }
            throw new IOException("Could not download " + name + ": " + (last == null ? "unknown error" : last.Message), last);
        }

        static void DownloadOnce(string url, string tmp, Action<double> report)
        {
            long have = File.Exists(tmp) ? new FileInfo(tmp).Length : 0;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "DropReel";
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.AllowAutoRedirect = true;
            if (have > 0) req.AddRange(have);
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                bool partial = resp.StatusCode == HttpStatusCode.PartialContent;
                if (!partial) have = 0; // server ignored the range: start over
                long total = resp.ContentLength > 0 ? resp.ContentLength + have : -1;
                using (var input = resp.GetResponseStream())
                using (var output = new FileStream(tmp, partial ? FileMode.Append : FileMode.Create, FileAccess.Write))
                {
                    var buf = new byte[81920];
                    var sw = Stopwatch.StartNew();
                    int n;
                    while ((n = input.Read(buf, 0, buf.Length)) > 0)
                    {
                        output.Write(buf, 0, n);
                        have += n;
                        if (sw.ElapsedMilliseconds > 250) { sw.Restart(); report(total > 0 ? have * 100.0 / total : -1); }
                    }
                    if (total > 0 && have < total) throw new IOException("Connection closed early");
                }
            }
        }

        static void ExtractExes(string zip, params string[] names)
        {
            using (var z = ZipFile.OpenRead(zip))
                foreach (var e in z.Entries)
                    foreach (var n in names)
                        if (string.Equals(e.Name, n, StringComparison.OrdinalIgnoreCase))
                            e.ExtractToFile(System.IO.Path.Combine(Dir, n), true);
        }

        public static Task<Tuple<int, string>> Capture(string exe, string args)
        {
            return Task.Run(() =>
            {
                try
                {
                    var psi = new ProcessStartInfo(exe, args)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true, RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                    };
                    using (var p = Process.Start(psi))
                    {
                        var err = p.StandardError.ReadToEndAsync();
                        var o = p.StandardOutput.ReadToEnd();
                        p.WaitForExit();
                        return Tuple.Create(p.ExitCode, o + err.Result);
                    }
                }
                catch (Exception ex) { return Tuple.Create(-1, ex.Message); }
            });
        }
    }

    // ------------------------------------------------------------------ process runner
    class Runner
    {
        Process p;
        public event Action<string> Line;
        public event Action<int> Exited;

        public void Start(string exe, string args, Dispatcher d)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Tools.Home
            };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["PYTHONUTF8"] = "1";
            p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            DataReceivedEventHandler h = (s, e) =>
            {
                if (e.Data != null) { var l = e.Data; d.BeginInvoke(new Action(() => { if (Line != null) Line(l); })); }
            };
            p.OutputDataReceived += h;
            p.ErrorDataReceived += h;
            p.Exited += (s, e) =>
            {
                p.WaitForExit(); // flush async output first
                int code = p.ExitCode;
                d.BeginInvoke(new Action(() => { if (Exited != null) Exited(code); }));
            };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }

        public void Kill()
        {
            try
            {
                var k = Process.Start(new ProcessStartInfo("taskkill", "/T /F /PID " + p.Id) { CreateNoWindow = true, UseShellExecute = false });
                k.WaitForExit(5000);
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ modern folder picker
    static class FolderPicker
    {
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogCo { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint c, IntPtr t);
            void SetFileTypeIndex(uint i);
            void GetFileTypeIndex(out uint i);
            void Advise(IntPtr e, out uint c);
            void Unadvise(uint c);
            void SetOptions(uint fos);
            void GetOptions(out uint fos);
            void SetDefaultFolder(IShellItem si);
            void SetFolder(IShellItem si);
            void GetFolder(out IShellItem si);
            void GetCurrentSelection(out IShellItem si);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string n);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string n);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string t);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string t);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string t);
            void GetResult(out IShellItem si);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem si);
            void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
            void GetAttributes(uint mask, out uint attrs);
            void Compare(IShellItem si, uint hint, out int order);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem item);

        public static string Pick(Window owner, string start)
        {
            var dlg = (IFileDialog)new FileOpenDialogCo();
            dlg.SetOptions(0x20 | 0x40 | 0x800); // PICKFOLDERS | FORCEFILESYSTEM | PATHMUSTEXIST
            dlg.SetTitle("Choose where DropReel saves files");
            try
            {
                if (Directory.Exists(start))
                {
                    IShellItem si;
                    SHCreateItemFromParsingName(start, IntPtr.Zero, typeof(IShellItem).GUID, out si);
                    dlg.SetFolder(si);
                }
            }
            catch { }
            var hwnd = new System.Windows.Interop.WindowInteropHelper(owner).Handle;
            if (dlg.Show(hwnd) != 0) return null;
            IShellItem res;
            dlg.GetResult(out res);
            string path;
            res.GetDisplayName(0x80058000, out path); // SIGDN_FILESYSPATH
            return path;
        }
    }

    // ------------------------------------------------------------------ main window logic
    class MainWin
    {
        public const string RepoUrl = "https://github.com/inferno005/DropReel";

        public Window Window;
        readonly ObservableCollection<Job> jobs = new ObservableCollection<Job>();
        readonly Fmt[] formats;
        RadioButton[] fmtButtons;
        int fmtIndex;
        string outDir;
        DateTime lastUpdate = DateTime.MinValue;
        string ytVersion = "";
        Job current;
        Runner runner;
        bool toolsReady, updating;
        string encoderArgs;
        readonly string settingsPath = System.IO.Path.Combine(Tools.Home, "settings.ini");
        readonly string logPath = System.IO.Path.Combine(Tools.Home, "last-download.log");
        string screenshotPath;
        string forceTheme;
        string startupLinks = "";

        TextBlock statusTitle, statusSub, statusGlyph, folderText, formatChip, placeholder, queueSummary;
        Ellipse statusDot;
        TextBox urlBox;
        Border dropCard, darkCard, root;
        Rectangle dropDash;
        FrameworkElement emptyState, header;
        ItemsControl list;
        Button winMax;

        // ---------------- theme
        // key -> { light, dark }. Light values mirror the defaults in MainWindow.xaml.
        static readonly Dictionary<string, string[]> Palette = new Dictionary<string, string[]>
        {
            { "Frame",           new[] { "#17181C", "#0B0C0F" } },
            { "Panel",           new[] { "#FFFFFF", "#18191E" } },
            { "Ink",             new[] { "#17181C", "#F1F2F4" } },
            { "Sub",             new[] { "#5F6168", "#A9ADB6" } },
            { "Muted",           new[] { "#8B8E97", "#8C909A" } },
            { "Faint",           new[] { "#9A9DA5", "#6E727C" } },
            { "Soft",            new[] { "#F3F5F8", "#24262D" } },
            { "SoftHover",       new[] { "#E6E9EE", "#2F3139" } },
            { "Line",            new[] { "#F0F1F4", "#25272E" } },
            { "Track",           new[] { "#EEF0F3", "#2B2D35" } },
            { "PillBg",          new[] { "#FFFFFF", "#1D1E24" } },
            { "PillBorder",      new[] { "#E3E6EB", "#33353D" } },
            { "PillHover",       new[] { "#F5F7FA", "#26282F" } },
            { "DropBg",          new[] { "#E4EEFB", "#1A2436" } },
            { "DropHot",         new[] { "#D2E3FA", "#22314D" } },
            { "DropSub",         new[] { "#5E6B7E", "#8FA3C0" } },
            { "DropDash",        new[] { "#5B8EDB", "#6E9CE6" } },
            { "InputBg",         new[] { "#FFFFFF", "#101116" } },
            { "Placeholder",     new[] { "#A9ADB6", "#5D616B" } },
            { "Accent",          new[] { "#17181C", "#F1F2F4" } },
            { "AccentFg",        new[] { "#FFFFFF", "#17181C" } },
            { "AccentHover",     new[] { "#2F3138", "#D8DADF" } },
            { "RowIcon",         new[] { "#17181C", "#2A2C34" } },
            { "CardPurple",      new[] { "#EAE3F7", "#2A2440" } },
            { "CardGreen",       new[] { "#DCEFE0", "#1B3125" } },
            { "CardCream",       new[] { "#F7EED3", "#352E1F" } },
            { "CardPink",        new[] { "#F8E1E7", "#3A2230" } },
            { "CardTile",        new[] { "#FFFFFF", "#18191E" } },
            { "CardHoverBorder", new[] { "#3317181C", "#44F1F2F4" } },
            { "AccPurple",       new[] { "#7F62C9", "#B49DF2" } },
            { "AccGreen",        new[] { "#2F8F52", "#6FCC91" } },
            { "AccGold",         new[] { "#B58A12", "#E2B94B" } },
            { "AccPink",         new[] { "#C24D6B", "#F08BA6" } },
            { "Promo",           new[] { "#17181C", "#0F1014" } },
            { "PromoBack",       new[] { "#ECEEF2", "#23252C" } },
            { "PromoBorder",     new[] { "#0017181C", "#2C2E36" } },
            { "Thumb",           new[] { "#D9DCE2", "#3A3C45" } },
            { "EmptyTitle",      new[] { "#4A4D55", "#C4C7CE" } },
            { "EmptyGlyph",      new[] { "#A3A6AE", "#5F636D" } },
            { "WinHover",        new[] { "#F1F2F5", "#272930" } },
        };
        bool dark;
        string themePref = ""; // "", "light" or "dark" ("" = follow Windows)

        static bool WindowsUsesDarkApps()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    var v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 0;
                }
            }
            catch { return false; }
        }

        void ApplyTheme(bool useDark)
        {
            dark = useDark;
            foreach (var kv in Palette)
                Window.Resources[kv.Key] = Ui.B(kv.Value[dark ? 1 : 0]);
            string glyph = dark ? "" : ""; // sun : moon
            string tip = dark ? "Light mode" : "Dark mode";
            foreach (var name in new[] { "BtnTheme", "NavTheme" })
            {
                var b = F<Button>(name);
                if (b != null) { b.Content = glyph; b.ToolTip = tip; }
            }
        }

        void ToggleTheme()
        {
            ApplyTheme(!dark);
            themePref = dark ? "dark" : "light";
            SaveSettings();
        }

        T F<T>(string name) where T : class { return Window.FindName(name) as T; }

        public MainWin(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--screenshot" && i + 1 < args.Length) screenshotPath = args[++i];
                else if (args[i] == "--dark") forceTheme = "dark";
                else if (args[i] == "--light") forceTheme = "light";
                else startupLinks += " " + args[i];
            }

            formats = new[]
            {
                new Fmt("1080p", "1080p · MP4", "1080p MP4", false,
                    "-f \"bv*[vcodec^=avc1][height<=1080]+ba[acodec^=mp4a]/b[vcodec^=avc1][height<=1080]/bv*[vcodec^=avc1]+ba\" --merge-output-format mp4"),
                new Fmt("4K", "Up to 4K · MP4", "Best quality MP4", false,
                    "-f \"bv*+ba/b\" --merge-output-format mkv --recode-video mp4 --postprocessor-args \"VideoConvertor:{ENC} -c:a aac -b:a 320k -movflags +faststart\""),
                new Fmt("WAV", "WAV audio", "WAV audio", true, "-f \"ba/b\" -x --audio-format wav"),
                new Fmt("MP3", "MP3 · 320k", "MP3 320k", true, "-f \"ba/b\" -x --audio-format mp3 --audio-quality 320K"),
            };

            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("DropReel.MainWindow.xaml"))
                Window = (Window)XamlReader.Load(s);

            statusTitle = F<TextBlock>("StatusTitle"); statusSub = F<TextBlock>("StatusSub"); statusGlyph = F<TextBlock>("StatusGlyph");
            statusDot = F<Ellipse>("StatusDot"); folderText = F<TextBlock>("FolderText"); formatChip = F<TextBlock>("FormatChip");
            placeholder = F<TextBlock>("Placeholder"); queueSummary = F<TextBlock>("QueueSummary");
            urlBox = F<TextBox>("UrlBox"); dropCard = F<Border>("DropCard"); darkCard = F<Border>("DarkCard"); root = F<Border>("Root");
            dropDash = F<Rectangle>("DropDash"); emptyState = F<FrameworkElement>("EmptyState"); header = F<FrameworkElement>("Header");
            list = F<ItemsControl>("QueueList"); winMax = F<Button>("WinMax");
            list.ItemsSource = jobs;

            LoadSettings();
            folderText.Text = outDir; folderText.ToolTip = outDir;
            string t = forceTheme ?? themePref;
            ApplyTheme(t == "dark" || (t != "light" && WindowsUsesDarkApps()));

            fmtButtons = new[] { F<RadioButton>("Fmt0"), F<RadioButton>("Fmt1"), F<RadioButton>("Fmt2"), F<RadioButton>("Fmt3") };
            for (int i = 0; i < fmtButtons.Length; i++)
            {
                int idx = i;
                fmtButtons[i].Checked += (s, e) => { fmtIndex = idx; formatChip.Text = formats[idx].Chip; SaveSettings(); };
            }
            fmtButtons[fmtIndex].IsChecked = true;
            formatChip.Text = formats[fmtIndex].Chip;

            Wire();
            UpdateSummary();
            Window.Loaded += OnLoaded;
        }

        // ---------------- settings
        void LoadSettings()
        {
            outDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads";
            try
            {
                if (File.Exists(settingsPath))
                    foreach (var line in File.ReadAllLines(settingsPath, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq < 0) continue;
                        string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                        if (k == "OutputDir" && v.Length > 0) outDir = v;
                        else if (k == "Format") { int f; if (int.TryParse(v, out f) && f >= 0 && f < formats.Length) fmtIndex = f; }
                        else if (k == "LastUpdate") DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out lastUpdate);
                        else if (k == "Theme" && (v == "dark" || v == "light")) themePref = v;
                    }
            }
            catch { }
        }
        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Tools.Home);
                File.WriteAllLines(settingsPath, new[]
                {
                    "OutputDir=" + outDir, "Format=" + fmtIndex, "Theme=" + themePref,
                    "LastUpdate=" + lastUpdate.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                }, Encoding.UTF8);
            }
            catch { }
        }

        // ---------------- wiring
        void Wire()
        {
            F<Button>("BtnDownload").Click += (s, e) => { if (AddFromText(urlBox.Text) > 0) urlBox.Clear(); };
            urlBox.TextChanged += (s, e) => placeholder.Visibility = urlBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            urlBox.KeyDown += (s, e) => { if (e.Key == Key.Enter && AddFromText(urlBox.Text) > 0) urlBox.Clear(); };
            F<Button>("BtnPaste").Click += (s, e) => PasteFromClipboard();
            F<Button>("BtnClear").Click += (s, e) =>
            {
                foreach (var j in jobs.Where(x => x.State == JobState.Done || x.State == JobState.Failed || x.State == JobState.Cancelled).ToList())
                    jobs.Remove(j);
                UpdateSummary();
            };
            RoutedEventHandler openFolder = (s, e) => OpenFolder();
            F<Button>("BtnFolder").Click += openFolder;
            F<Button>("NavFolder").Click += openFolder;
            F<Button>("BtnOpenFolder").Click += openFolder;
            F<Button>("BtnChangeFolder").Click += (s, e) => ChangeFolder();
            RoutedEventHandler upd = async (s, e) => { if (toolsReady && !updating) await RunUpdate(true); };
            F<Button>("BtnUpdate").Click += upd;
            F<Button>("NavUpdate").Click += upd;
            F<Button>("NavLog").Click += (s, e) => { if (File.Exists(logPath)) Process.Start("notepad.exe", "\"" + logPath + "\""); };
            F<Button>("NavAbout").Click += (s, e) => { try { Process.Start(RepoUrl); } catch { } };
            F<Button>("NavHome").Click += (s, e) => urlBox.Focus();
            F<Button>("BtnTheme").Click += (s, e) => ToggleTheme();
            F<Button>("NavTheme").Click += (s, e) => ToggleTheme();
            F<Button>("NavExit").Click += (s, e) => Window.Close();
            F<Button>("WinClose").Click += (s, e) => Window.Close();
            F<Button>("WinMin").Click += (s, e) => Window.WindowState = WindowState.Minimized;
            winMax.Click += (s, e) => ToggleMax();
            Window.StateChanged += (s, e) =>
            {
                bool max = Window.WindowState == WindowState.Maximized;
                root.Margin = new Thickness(max ? 0 : 16);
                winMax.Content = max ? "" : "";
            };
            Window.MaxHeight = SystemParameters.WorkArea.Height;
            Window.MaxWidth = SystemParameters.WorkArea.Width;

            Window.MouseLeftButtonDown += (s, e) =>
            {
                var src = e.OriginalSource as DependencyObject;
                if (e.ClickCount == 2 && src != null && header.IsAncestorOf(src)) { ToggleMax(); return; }
                try { Window.DragMove(); } catch { }
            };

            list.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = e.OriginalSource as Button;
                if (b == null) return;
                var j = b.Tag as Job;
                if (j != null) OnRowAction(j);
            }));

            darkCard.SizeChanged += (s, e) =>
                darkCard.Clip = new RectangleGeometry(new Rect(0, 0, darkCard.ActualWidth, darkCard.ActualHeight), 26, 26);

            // drag & drop anywhere on the window
            DragEventHandler over = (s, e) =>
            {
                e.Effects = HasUsefulData(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            Window.PreviewDragEnter += (s, e) => { over(s, e); if (HasUsefulData(e.Data)) SetDropHot(true); };
            Window.PreviewDragOver += over;
            Window.PreviewDragLeave += (s, e) => SetDropHot(false);
            Window.PreviewDrop += (s, e) =>
            {
                SetDropHot(false);
                e.Handled = true;
                AddFromText(ExtractText(e.Data));
            };

            Window.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) != 0 && !(Keyboard.FocusedElement is TextBox))
                {
                    PasteFromClipboard();
                    e.Handled = true;
                }
            };

            Window.Closing += (s, e) =>
            {
                if (current != null && runner != null)
                {
                    var r = MessageBox.Show(Window, "A download is still running. Stop it and quit?", "DropReel",
                                            MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (r != MessageBoxResult.Yes) { e.Cancel = true; return; }
                    current.State = JobState.Cancelled;
                    runner.Kill();
                }
                SaveSettings();
            };
        }

        void ToggleMax()
        {
            Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        void SetDropHot(bool hot)
        {
            dropCard.SetResourceReference(Border.BackgroundProperty, hot ? "DropHot" : "DropBg");
            dropDash.Opacity = hot ? 1 : 0;
        }

        static bool HasUsefulData(IDataObject d)
        {
            return d.GetDataPresent(DataFormats.UnicodeText) || d.GetDataPresent(DataFormats.Text) || d.GetDataPresent(DataFormats.FileDrop);
        }

        static string ExtractText(IDataObject d)
        {
            var sb = new StringBuilder();
            try
            {
                if (d.GetDataPresent(DataFormats.FileDrop))
                    foreach (var f in (string[])d.GetData(DataFormats.FileDrop))
                        if (f.EndsWith(".url", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                            sb.AppendLine(File.ReadAllText(f));
                if (d.GetDataPresent(DataFormats.UnicodeText)) sb.AppendLine((string)d.GetData(DataFormats.UnicodeText));
                else if (d.GetDataPresent(DataFormats.Text)) sb.AppendLine((string)d.GetData(DataFormats.Text));
            }
            catch { }
            return sb.ToString();
        }

        void PasteFromClipboard()
        {
            string t = "";
            try { t = Clipboard.GetText(); } catch { }
            AddFromText(t);
        }

        int AddFromText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) { Flash("No link found", "Copy a YouTube link first"); return 0; }
            var urls = Regex.Matches(text, @"https?://[^\s""'<>]+").Cast<Match>().Select(m => m.Value.TrimEnd('.', ',', ')', ']')).ToList();
            if (urls.Count == 0)
            {
                var bare = Regex.Match(text, @"(?:www\.|m\.)?(?:youtube\.com|youtu\.be|music\.youtube\.com)/[^\s""'<>]+");
                if (bare.Success) urls.Add("https://" + bare.Value);
            }
            int n = 0;
            var fmt = formats[fmtIndex];
            foreach (var u in urls.Distinct())
            {
                if (jobs.Any(j => j.Url == u && j.Format == fmt && (j.State == JobState.Queued || j.State == JobState.Running))) continue;
                jobs.Add(new Job(u, fmt, outDir));
                n++;
            }
            if (n == 0 && urls.Count == 0) Flash("No link found", "That didn't look like a URL");
            UpdateSummary();
            Pump();
            return n;
        }

        void Flash(string title, string sub)
        {
            SetStatus(title, sub, Ui.Red, "");
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            t.Tick += (s, e) => { t.Stop(); RefreshStatus(); };
            t.Start();
        }

        void OpenFolder()
        {
            try { Directory.CreateDirectory(outDir); Process.Start("explorer.exe", "\"" + outDir + "\""); } catch { }
        }

        void ChangeFolder()
        {
            string picked = null;
            try { picked = FolderPicker.Pick(Window, outDir); }
            catch (Exception ex) { MessageBox.Show(Window, ex.Message, "DropReel"); }
            if (!string.IsNullOrEmpty(picked))
            {
                outDir = picked;
                folderText.Text = outDir; folderText.ToolTip = outDir;
                foreach (var j in jobs.Where(x => x.State == JobState.Queued)) j.OutputDir = outDir;
                SaveSettings();
            }
        }

        // ---------------- status chip
        void SetStatus(string title, string sub, Brush dot, string glyph)
        {
            statusTitle.Text = title; statusSub.Text = sub; statusDot.Fill = dot; statusGlyph.Text = glyph;
        }

        void RefreshStatus()
        {
            if (!toolsReady || updating) return;
            if (current != null) SetStatus("Downloading", current.ProgressText + (string.IsNullOrEmpty(current.Speed) ? "" : " · " + current.Speed), Ui.Blue, "");
            else SetStatus("Ready", ytVersion.Length > 0 ? "yt-dlp " + ytVersion : "Drop a link", Ui.Green, "");
        }

        void UpdateSummary()
        {
            int run = jobs.Count(j => j.State == JobState.Running), q = jobs.Count(j => j.State == JobState.Queued),
                done = jobs.Count(j => j.State == JobState.Done), fail = jobs.Count(j => j.State == JobState.Failed);
            var parts = new List<string>();
            if (run > 0) parts.Add(run + " downloading");
            if (q > 0) parts.Add(q + " queued");
            if (done > 0) parts.Add(done + " ready");
            if (fail > 0) parts.Add(fail + " failed");
            queueSummary.Text = parts.Count == 0 ? "is empty" : "· " + string.Join(", ", parts);
            emptyState.Visibility = jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---------------- startup
        async void OnLoaded(object sender, RoutedEventArgs e)
        {
            urlBox.Focus();
            if (screenshotPath != null) { RunScreenshot(); return; }

            SetStatus("Setting up", "Checking tools…", Ui.Amber, "");
            try
            {
                await Tools.EnsureAsync((what, pct) =>
                    SetStatus("First-time setup", pct >= 0 ? what + " · " + (int)pct + "%" : what + "…", Ui.Amber, ""));
            }
            catch (Exception ex)
            {
                SetStatus("Setup failed", "Check your internet", Ui.Red, "");
                MessageBox.Show(Window, "DropReel couldn't download its tools (yt-dlp / ffmpeg).\n\n" + ex.Message +
                    "\n\nCheck your internet connection and restart the app.", "DropReel", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            toolsReady = true;
            if ((DateTime.Now - lastUpdate).TotalDays >= 3) await RunUpdate(false);
            else await RefreshVersion();
            RefreshStatus();
            if (startupLinks.Trim().Length > 0) AddFromText(startupLinks);
            Pump();
        }

        async Task RefreshVersion()
        {
            var r = await Tools.Capture(Tools.YtDlp, "--version");
            ytVersion = r.Item1 == 0 ? r.Item2.Trim().Split('\n')[0].Trim() : "";
        }

        async Task RunUpdate(bool userAsked)
        {
            if (current != null) { if (userAsked) Flash("Busy", "Update after the download finishes"); return; }
            updating = true;
            SetStatus("Updating", "Getting the newest yt-dlp…", Ui.Amber, "");
            var r = await Tools.Capture(Tools.YtDlp, "-U");
            lastUpdate = DateTime.Now;
            SaveSettings();
            await RefreshVersion();
            updating = false;
            if (r.Item1 != 0 && userAsked)
            {
                Flash("Update failed", "See log");
                File.WriteAllText(logPath, r.Item2);
            }
            else RefreshStatus();
            Pump();
        }

        // ---------------- queue
        void Pump()
        {
            if (!toolsReady || updating || current != null) return;
            var next = jobs.FirstOrDefault(j => j.State == JobState.Queued);
            if (next == null) { RefreshStatus(); return; }
            StartJob(next);
        }

        async void StartJob(Job job)
        {
            current = job;
            job.SetRunning();
            job.Error = null; job.FilePath = null; job.Log.Clear();
            UpdateSummary();
            RefreshStatus();

            string fmtArgs = job.Format.Args;
            if (fmtArgs.Contains("{ENC}"))
            {
                if (encoderArgs == null)
                {
                    job.StatusText = "Checking GPU";
                    encoderArgs = await DetectEncoder();
                }
                fmtArgs = fmtArgs.Replace("{ENC}", encoderArgs);
            }

            string dir = (job.OutputDir ?? outDir).TrimEnd('\\');
            if (dir.EndsWith(":")) dir += "\\.";
            try { Directory.CreateDirectory(dir); } catch { }

            var sb = new StringBuilder(fmtArgs);
            sb.Append(" --no-playlist --no-mtime --newline --no-colors --no-quiet --no-simulate --retries 20 --fragment-retries 20");
            sb.Append(" --progress-template \"download:[PROG] %(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s|%(progress._total_bytes_str,progress._total_bytes_estimate_str)s|%(info.vcodec)s\"");
            sb.Append(" --print \"before_dl:[TITLE] %(title)s\"");
            sb.Append(" --print \"before_dl:[META] %(uploader)s|%(duration_string)s|%(height)s\"");
            sb.Append(" --print \"after_move:[FILE] %(filepath)s\"");
            sb.Append(" -P \"" + dir + "\" -o \"%(title).150B [%(id)s].%(ext)s\"");
            if (Tools.FFmpeg != null) sb.Append(" --ffmpeg-location \"" + System.IO.Path.GetDirectoryName(Tools.FFmpeg) + "\"");
            if (Tools.Deno != null) sb.Append(" --js-runtimes \"deno:" + Tools.Deno + "\"");
            sb.Append(" \"" + job.Url.Replace("\"", "") + "\"");

            job.Log.AppendLine("> yt-dlp " + sb);
            var r = new Runner();
            runner = r;
            r.Line += l => OnLine(job, l);
            r.Exited += code => OnExit(job, code);
            try { r.Start(Tools.YtDlp, sb.ToString(), Window.Dispatcher); }
            catch (Exception ex) { job.Error = ex.Message; OnExit(job, -1); }
        }

        async Task<string> DetectEncoder()
        {
            const string sw = "-c:v libx264 -preset medium -crf 18 -pix_fmt yuv420p";
            if (Tools.FFmpeg == null) return sw;
            var hw = new[]
            {
                Tuple.Create("h264_nvenc", "-c:v h264_nvenc -preset p5 -rc vbr -cq 19 -b:v 0 -pix_fmt yuv420p"),
                Tuple.Create("h264_qsv",   "-c:v h264_qsv -preset slow -global_quality 20 -pix_fmt nv12"),
                Tuple.Create("h264_amf",   "-c:v h264_amf -quality quality -rc cqp -qp_i 18 -qp_p 20 -pix_fmt yuv420p"),
            };
            foreach (var h in hw)
            {
                var r = await Tools.Capture(Tools.FFmpeg,
                    "-hide_banner -loglevel error -f lavfi -i color=c=black:s=1280x720:d=0.2 -c:v " + h.Item1 + " -f null -");
                if (r.Item1 == 0) return h.Item2;
            }
            return sw;
        }

        static string Clean(string s)
        {
            s = (s ?? "").Trim();
            if (s == "NA" || s == "N/A" || s.StartsWith("Unknown")) return "";
            return s;
        }

        void OnLine(Job job, string line)
        {
            if (line.StartsWith("[PROG] "))
            {
                var p = line.Substring(7).Split('|');
                double pct;
                if (double.TryParse(p[0].Replace("%", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out pct))
                {
                    job.Percent = pct;
                    job.ProgressText = Math.Floor(pct).ToString(CultureInfo.InvariantCulture) + "%";
                }
                if (p.Length > 1) job.Speed = Clean(p[1]);
                if (p.Length > 3 && Clean(p[3]).Length > 0) job.Size = Clean(p[3]).Replace("~", "").Trim();
                bool audioPart = p.Length > 4 && p[4].Trim() == "none";
                job.StatusText = job.Format.Audio ? "Downloading" : (audioPart ? "Getting audio" : "Getting video");
                if (!updating) RefreshStatus();
                return;
            }
            job.Log.AppendLine(line);
            if (line.StartsWith("[TITLE] ")) job.Title = line.Substring(8);
            else if (line.StartsWith("[META] "))
            {
                var p = line.Substring(7).Split('|').Select(Clean).ToArray();
                var m = new List<string>();
                if (p.Length > 0 && p[0].Length > 0) m.Add(p[0]);
                if (p.Length > 1 && p[1].Length > 0) m.Add(p[1].Contains(":") ? p[1] : "0:" + p[1].PadLeft(2, '0'));
                int height;
                if (!job.Format.Audio && p.Length > 2 && int.TryParse(p[2], out height) && height > 0)
                    m.Add(height + "p MP4");
                else m.Add(job.Format.Label);
                job.Subtitle = string.Join(" · ", m);
            }
            else if (line.StartsWith("[FILE] ")) job.FilePath = line.Substring(7).Trim();
            else if (line.StartsWith("[Merger]")) { job.StatusText = "Merging"; job.Speed = ""; }
            else if (line.StartsWith("[VideoConvertor]"))
            {
                job.StatusText = "Encoding"; job.Speed = ""; job.ProgressText = "…";
                SetStatus("Encoding", "Converting to H.264 — this takes a while", Ui.Blue, "");
            }
            else if (line.StartsWith("[ExtractAudio]")) { job.StatusText = "Converting"; job.Speed = ""; }
            else if (line.StartsWith("ERROR:")) job.Error = line.Substring(6).Trim();
        }

        async void OnExit(Job job, int code)
        {
            if (runner != null && current == job) runner = null;
            current = null;
            try { File.WriteAllText(logPath, job.Log.ToString() + "\r\nexit code " + code, Encoding.UTF8); } catch { }

            if (job.State == JobState.Cancelled) job.SetCancelled();
            else if (code == 0 && (job.FilePath == null || File.Exists(job.FilePath)))
            {
                job.SetDone();
                if (job.FilePath != null)
                {
                    try { job.Size = FormatBytes(new FileInfo(job.FilePath).Length); } catch { }

                }
            }
            else
            {
                string msg = job.Error ?? ("yt-dlp stopped (exit code " + code + ")");
                bool looksOutdated = Regex.IsMatch(msg, "403|Forbidden|reload|Sign in to confirm|nsig|signature|Unable to extract|HTTP Error 4", RegexOptions.IgnoreCase);
                if (looksOutdated && !job.RetriedAfterUpdate && toolsReady)
                {
                    job.RetriedAfterUpdate = true;
                    job.SetQueued();
                    job.StatusText = "Retrying";
                    UpdateSummary();
                    await RunUpdate(false); // YouTube changed something: grab the newest yt-dlp and retry once
                    return;
                }
                job.SetFailed(msg);
            }
            UpdateSummary();
            RefreshStatus();
            Pump();
        }

        static string FormatBytes(long b)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            double v = b; int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return v.ToString(i >= 3 ? "0.00" : "0.0", CultureInfo.InvariantCulture) + " " + u[i];
        }

        void OnRowAction(Job j)
        {
            switch (j.State)
            {
                case JobState.Done:
                    if (j.FilePath != null && File.Exists(j.FilePath)) Process.Start("explorer.exe", "/select,\"" + j.FilePath + "\"");
                    else OpenFolder();
                    break;
                case JobState.Failed:
                case JobState.Cancelled:
                    j.RetriedAfterUpdate = false;
                    j.SetQueued();
                    UpdateSummary();
                    Pump();
                    break;
                case JobState.Running:
                    if (runner != null && current == j) { j.State = JobState.Cancelled; j.StatusText = "Cancelling"; runner.Kill(); }
                    break;
                case JobState.Queued:
                    jobs.Remove(j);
                    UpdateSummary();
                    break;
            }
        }

        // ---------------- README screenshot mode (--screenshot out.png)
        void RunScreenshot()
        {
            var f0 = formats[0];
            var a = new Job("https://youtu.be/kMJVNerOtRI", f0, outDir) { Title = "Techno Mix (2022) with 4K Visuals ft. Emily Compton" };
            a.SetDone(); a.Subtitle = "Altum · 1:30:47 · 1080p MP4"; a.Size = "2.22 GB";
            var b = new Job("https://youtu.be/x", f0, outDir) { Title = "Cinematic B-roll Pack — Tokyo at Night" };
            b.SetRunning(); b.Subtitle = "Urban Frames · 12:04 · 1080p MP4"; b.Percent = 64; b.ProgressText = "64%"; b.Speed = "8.4 MiB/s"; b.Size = "412.6 MiB"; b.StatusText = "Getting video";
            var c = new Job("https://youtu.be/y", formats[2], outDir) { Title = "Lo-fi Beats to Edit To (1 hour)" };
            c.Subtitle = "Chill Desk · WAV audio · waiting";
            var d = new Job("https://youtu.be/z", formats[3], outDir) { Title = "Podcast Ep. 42 — Color Grading Secrets" };
            d.SetDone(); d.Subtitle = "Studio Talk · 58:12 · MP3 320k"; d.Size = "133.4 MB";
            jobs.Add(a); jobs.Add(b); jobs.Add(c); jobs.Add(d);
            UpdateSummary();
            SetStatus("Downloading", "64% · 8.4 MiB/s", Ui.Blue, "");

            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                var el = (FrameworkElement)Window.Content;
                double scale = 1.5;
                var rtb = new RenderTargetBitmap((int)(el.ActualWidth * scale), (int)(el.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                rtb.Render(el);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = File.Create(screenshotPath)) enc.Save(fs);
                Application.Current.Shutdown();
            };
            t.Start();
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (s, e) =>
            {
                MessageBox.Show(e.Exception.Message, "DropReel error", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            MainWin w;
            try { w = new MainWin(args); }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString(), "DropReel failed to start");
                return 1;
            }
            return app.Run(w.Window);
        }
    }
}
