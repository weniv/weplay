// weplay — 배속이 편한 가벼운 동영상 플레이어 (Windows)
//
// 화면과 조작은 이 exe(WinForms)가 맡고, 영상 재생은 mpv(mpv.exe)를 따로 띄워 맡긴다.
//  - mpv는 --wid로 우리 창 안의 영상 칸에 그리고, 명령은 이름 있는 파이프(JSON IPC)로 주고받는다.
//  - mpv(GPL)를 별도 프로그램으로 실행할 뿐 함께 빌드(링크)하지 않는다. wenote 가족이 ffmpeg를 쓰는 방식과 같다.
//
// 빠르게 뜨게 하는 방법
//  - 창 손잡이(HWND)가 생기자마자 mpv를 띄워, 우리 창이 나타나는 동안 mpv가 함께 준비된다.
//  - mpv는 대기(--idle) 상태로 영상 출력까지 미리 만들어 둔다(--force-window). 파일을 열면 바로 첫 장면이 나온다.
//  - mpv의 내장 스크립트(OSC·통계·콘솔·ytdl 등)는 모두 끈다.
//  - 두 번째 실행은 떠 있는 weplay에 파일만 넘기고 바로 끝난다.
//
// 배속
//  - 소리 높낮이를 지키는 scaletempo2를 처음부터 넣어 둔다. 1.0배로 돌아와도 소리 사슬을 다시 만들지 않아 끊김이 없다.
//  - 0.25~4배, 0.1 단위. C/X/Z, ]/[, Backspace. Z·Backspace는 1.0배와 직전 배속을 오간다.
//  - 고른 배속은 파일이 바뀌어도, 껐다 켜도 그대로다(settings.ini).
//
// 빌드: 빌드.bat (윈도우 내장 csc.exe, .NET Framework 4.x, C# 5 문법)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("weplay")]
[assembly: AssemblyDescription("weplay - 배속이 편한 동영상 플레이어")]
[assembly: AssemblyCompany("WENIV Corp.")]
[assembly: AssemblyProduct("weplay")]
[assembly: AssemblyCopyright("Copyright (c) 2026 WENIV Corp.")]
[assembly: AssemblyVersion("0.3.2.0")]
[assembly: AssemblyFileVersion("0.3.2.0")]
[assembly: AssemblyInformationalVersion("0.3.2")]

namespace WePlay
{
    // ---------------- 공통 ----------------

    public static class App
    {
        public const string Name = "weplay";
        public const string Version = "0.3.2";

        public const double MinSpeed = 0.25, MaxSpeed = 4.0;
        public static readonly double[] SpeedPresets = { 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0 };

        public static readonly string[] VideoExts = {
            ".mp4", ".m4v", ".mkv", ".webm", ".avi", ".mov", ".wmv", ".flv", ".ts", ".m2ts", ".mts",
            ".mpg", ".mpeg", ".3gp", ".ogv", ".vob", ".asf", ".divx", ".f4v", ".rm", ".rmvb" };
        public static readonly string[] AudioExts = { ".mp3", ".m4a", ".aac", ".flac", ".wav", ".ogg", ".opus", ".wma" };
        public static readonly string[] SubExts = { ".srt", ".smi", ".ass", ".ssa", ".vtt", ".sub", ".sup" };

        public static string DataDir, SettingsPath, LogPath, PositionsDir;
        public static float Scale = 1f;
        public static Font UiFont, SmallFont, BoldFont, SpeedFont, TitleFont;
        public static Icon AppIcon;

        public static readonly Color Back = Color.FromArgb(16, 17, 19);
        public static readonly Color Bar = Color.FromArgb(28, 29, 33);
        public static readonly Color Track = Color.FromArgb(66, 69, 76);
        public static readonly Color Ink = Color.FromArgb(232, 234, 238);
        public static readonly Color InkSub = Color.FromArgb(150, 155, 165);
        public static readonly Color Accent = Color.FromArgb(46, 111, 242);
        public static readonly Color AccentText = Color.FromArgb(120, 168, 255);
        public static readonly Color HoverBack = Color.FromArgb(44, 46, 52);
        public static readonly Color AccentHot = Color.FromArgb(70, 132, 255);
        public static readonly Color InkDisabled = Color.FromArgb(98, 102, 110);
        public static readonly Color TrackHover = Color.FromArgb(100, 104, 114);
        public static readonly Color MenuBack = Color.FromArgb(22, 23, 26);
        public static readonly Color MenuLine = Color.FromArgb(40, 42, 47);
        public static readonly Color DropBack = Color.FromArgb(34, 35, 40);
        public static readonly Color MenuHot = Color.FromArgb(55, 58, 66);
        public static readonly Color Line = Color.FromArgb(60, 63, 71);
        public static readonly Color TipBack = Color.FromArgb(44, 46, 53);
        public static readonly Color KeyBack = Color.FromArgb(46, 48, 55);
        public static readonly Color Warn = Color.FromArgb(255, 132, 120);
        public static readonly Color WarnBack = Color.FromArgb(74, 40, 40);
        public static readonly Color SpeedOff = Color.FromArgb(38, 40, 46);
        public static readonly Color SpeedOn = Color.FromArgb(30, 58, 120);
        public static readonly Color SpeedOnHot = Color.FromArgb(40, 74, 150);
        public static readonly Color EditBack = Color.FromArgb(33, 63, 130);      // 배속 입력 중인 알약 칸
        public static readonly Color EditInk = Color.FromArgb(220, 230, 255);
        public static readonly Color RowBack = Color.FromArgb(24, 25, 29);

        // 시간 재기(WEPLAY_TRACE=파일)용: 프로세스 시작부터 ms
        public static readonly Stopwatch Clock = Stopwatch.StartNew();
        public static double StartOffsetMs;
        static string tracePath;

        public static int S(float v) { return (int)Math.Round(v * Scale); }

        public static void Init()
        {
            DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);
            string testDir = Environment.GetEnvironmentVariable("WEPLAY_DATA");   // 시험용(tools\smoke.ps1)
            if (!string.IsNullOrEmpty(testDir)) DataDir = testDir;
            SettingsPath = Path.Combine(DataDir, "settings.ini");
            LogPath = Path.Combine(DataDir, "log.txt");
            PositionsDir = Path.Combine(DataDir, "positions");
            Directory.CreateDirectory(DataDir);
            tracePath = Environment.GetEnvironmentVariable("WEPLAY_TRACE");

            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Scale = Math.Max(1f, g.DpiX / 96f);

            // 설치된 글꼴 목록을 다 읽지 않고(느림) 만들어 본 뒤 이름으로 확인한다
            string family = "Malgun Gothic";
            using (Font probe = new Font("Pretendard", 9f))
                if (probe.Name == "Pretendard") family = "Pretendard";
            UiFont = new Font(family, 9.5f);
            SmallFont = new Font(family, 8.5f);
            BoldFont = new Font(family, 9.5f, FontStyle.Bold);
            SpeedFont = new Font(family, 13f, FontStyle.Bold);
            TitleFont = new Font(family, 14f, FontStyle.Bold);
            AppIcon = LoadIcon(Size.Empty) ?? SystemIcons.Application;
        }

        public static Icon LoadIcon(Size size)
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("weplay.ico"))
                {
                    if (s == null) return null;
                    return size.IsEmpty ? new Icon(s) : new Icon(s, size);
                }
            }
            catch { return null; }
        }

        public static void Trace(string what)
        {
            if (string.IsNullOrEmpty(tracePath)) return;
            try
            {
                double ms = StartOffsetMs + Clock.Elapsed.TotalMilliseconds;
                File.AppendAllText(tracePath, ms.ToString("0", CultureInfo.InvariantCulture) + " " + what + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        public static string SpeedText(double v)
        {
            return SpeedNumber(v) + "×";
        }

        public static string SpeedNumber(double v)
        {
            return v.ToString("0.0#", CultureInfo.InvariantCulture);
        }

        // 입력한 배속 글자 → 배속 ("1.85", "1.85x", "1.85배", "185%"). 0.25~4를 벗어나거나 읽지 못하면 NaN
        public static double ParseSpeed(string text)
        {
            if (text == null) return double.NaN;
            string t = text.Trim().Replace(" ", "").Replace(',', '.');
            bool pct = false;
            if (t.EndsWith("%")) { pct = true; t = t.Substring(0, t.Length - 1); }
            foreach (string suf in new[] { "배속", "배", "x", "X", "×" })
                if (t.EndsWith(suf)) { t = t.Substring(0, t.Length - suf.Length); break; }
            double v;
            if (t.Length == 0 || !double.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v)) return double.NaN;
            if (pct) v /= 100;
            if (double.IsNaN(v) || v < MinSpeed - 1e-9 || v > MaxSpeed + 1e-9) return double.NaN;
            return v;
        }

        public static string TimeText(double sec)
        {
            if (double.IsNaN(sec) || sec < 0) sec = 0;
            int t = (int)Math.Floor(sec);
            int h = t / 3600, m = (t / 60) % 60, s = t % 60;
            return h > 0 ? string.Format("{0}:{1:00}:{2:00}", h, m, s) : string.Format("{0:00}:{1:00}", m, s);
        }

        public static bool HasExt(string path, string[] exts)
        {
            string e = Path.GetExtension(path ?? "").ToLowerInvariant();
            return Array.IndexOf(exts, e) >= 0;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Max(1f, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    public static class Log
    {
        static readonly object gate = new object();

        public static void Write(string msg)
        {
            try
            {
                lock (gate)
                {
                    FileInfo fi = new FileInfo(App.LogPath);
                    if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                    File.AppendAllText(App.LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    public static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
        [DllImport("user32.dll")] public static extern bool EnableWindow(IntPtr hWnd, bool enable);
        [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] public static extern int StrCmpLogicalW(string a, string b);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint pid);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attr, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        public const uint GW_CHILD = 5;

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        static IntPtr job;

        // weplay가 어떻게 끝나든(강제 종료 포함) mpv도 함께 끝나게 한다
        public static void KillWithUs(Process p)
        {
            try
            {
                if (job == IntPtr.Zero)
                {
                    job = CreateJobObject(IntPtr.Zero, null);
                    JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                    info.BasicLimitInformation.LimitFlags = 0x2000;   // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    SetInformationJobObject(job, 9, ref info, Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION)));
                }
                AssignProcessToJobObject(job, p.Handle);
            }
            catch (Exception ex) { Log.Write("작업 개체 실패: " + ex.Message); }
        }

        public static void DarkTitle(IntPtr hwnd)
        {
            try { int on = 1; DwmSetWindowAttribute(hwnd, 20, ref on, 4); } catch { }
        }

        // Windows 11: 작은 창도 둥근 모서리 (그 전 Windows에서는 그냥 넘어간다)
        public static void RoundCorners(IntPtr hwnd, bool small)
        {
            try { int v = small ? 3 : 2; DwmSetWindowAttribute(hwnd, 33, ref v, 4); } catch { }
        }
    }

    public class Settings
    {
        public double Speed = 1.0;
        public double LastSpeed = 1.5;     // Z·Backspace로 돌아갈 배속
        public int Volume = 100;
        public bool Mute;
        public bool Maximized;
        public bool OnTop;
        public Rectangle Bounds = Rectangle.Empty;
        public string LastDir = "";
        public bool ShowRemaining;                 // 시간 칸: 남은 시간
        public bool AutoHideBar;                   // 전체 화면에서 조작 줄 자동 숨기기 (처음에는 끔)
        public List<string> Recent = new List<string>();
        public const int MaxRecent = 10;

        public void AddRecent(string path)
        {
            Recent.RemoveAll(delegate(string p) { return string.Equals(p, path, StringComparison.OrdinalIgnoreCase); });
            Recent.Insert(0, path);
            if (Recent.Count > MaxRecent) Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
        }

        static double D(string v, double def)
        {
            double d;
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d) ? d : def;
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(App.SettingsPath)) return s;
                foreach (string line in File.ReadAllLines(App.SettingsPath, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    switch (k)
                    {
                        case "Speed": s.Speed = D(v, 1.0); break;
                        case "LastSpeed": s.LastSpeed = D(v, 1.5); break;
                        case "Volume": int.TryParse(v, out s.Volume); break;
                        case "Mute": s.Mute = v == "1"; break;
                        case "Maximized": s.Maximized = v == "1"; break;
                        case "OnTop": s.OnTop = v == "1"; break;
                        case "LastDir": s.LastDir = v; break;
                        case "ShowRemaining": s.ShowRemaining = v == "1"; break;
                        case "AutoHideBar": s.AutoHideBar = v == "1"; break;
                        case "Recent": if (v.Length > 0 && s.Recent.Count < MaxRecent) s.Recent.Add(v); break;
                        case "Bounds":
                            string[] p = v.Split(',');
                            int x, y, w, h;
                            if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) &&
                                int.TryParse(p[2], out w) && int.TryParse(p[3], out h))
                                s.Bounds = new Rectangle(x, y, w, h);
                            break;
                    }
                }
            }
            catch (Exception ex) { Log.Write("설정 읽기 실패: " + ex.Message); }
            s.Speed = Math.Max(App.MinSpeed, Math.Min(App.MaxSpeed, s.Speed));
            s.LastSpeed = Math.Max(App.MinSpeed, Math.Min(App.MaxSpeed, s.LastSpeed));
            s.Volume = Math.Max(0, Math.Min(100, s.Volume));
            return s;
        }

        public void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("Speed=" + Speed.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("LastSpeed=" + LastSpeed.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("Volume=" + Volume);
                sb.AppendLine("Mute=" + (Mute ? "1" : "0"));
                sb.AppendLine("Maximized=" + (Maximized ? "1" : "0"));
                sb.AppendLine("OnTop=" + (OnTop ? "1" : "0"));
                sb.AppendLine("Bounds=" + Bounds.X + "," + Bounds.Y + "," + Bounds.Width + "," + Bounds.Height);
                sb.AppendLine("LastDir=" + LastDir);
                sb.AppendLine("ShowRemaining=" + (ShowRemaining ? "1" : "0"));
                sb.AppendLine("AutoHideBar=" + (AutoHideBar ? "1" : "0"));
                foreach (string r in Recent) sb.AppendLine("Recent=" + r);
                string tmp = App.SettingsPath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
                if (File.Exists(App.SettingsPath)) File.Delete(App.SettingsPath);
                File.Move(tmp, App.SettingsPath);
            }
            catch (Exception ex) { Log.Write("설정 저장 실패: " + ex.Message); }
        }
    }

    // ---------------- JSON (mpv IPC 메시지만 다룰 만큼 작게) ----------------

    public static class Json
    {
        public static object Parse(string s)
        {
            try { int i = 0; return Value(s, ref i); }
            catch { return null; }
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i)
        {
            Ws(s, ref i);
            char c = s[i];
            if (c == '{')
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                i++; Ws(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Ws(s, ref i);
                    string k = Str(s, ref i);
                    Ws(s, ref i); i++;   // :
                    d[k] = Value(s, ref i);
                    Ws(s, ref i);
                    if (s[i++] == ',') continue;
                    return d;
                }
            }
            if (c == '[')
            {
                List<object> a = new List<object>();
                i++; Ws(s, ref i);
                if (s[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Add(Value(s, ref i));
                    Ws(s, ref i);
                    if (s[i++] == ',') continue;
                    return a;
                }
            }
            if (c == '"') return Str(s, ref i);
            if (c == 't') { i += 4; return true; }
            if (c == 'f') { i += 5; return false; }
            if (c == 'n') { i += 4; return null; }
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            double v;
            double.TryParse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            return v;
        }

        static string Str(string s, ref int i)
        {
            StringBuilder sb = new StringBuilder();
            i++;   // "
            while (true)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
        }

        public static string Q(string s)
        {
            StringBuilder sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        public static string Encode(object v)
        {
            if (v == null) return "null";
            if (v is string) return Q((string)v);
            if (v is bool) return (bool)v ? "true" : "false";
            if (v is double) return ((double)v).ToString("R", CultureInfo.InvariantCulture);
            if (v is int) return ((int)v).ToString(CultureInfo.InvariantCulture);
            return Q(v.ToString());
        }
    }

    // ---------------- mpv (별도 프로세스 + 이름 있는 파이프) ----------------

    public class Mpv
    {
        volatile Process proc;
        NamedPipeClientStream pipe;
        readonly object gate = new object();
        readonly List<string> pending = new List<string>();
        bool connected;
        string pipeName;
        int nextReq;
        readonly Dictionary<int, ReqWait> waits = new Dictionary<int, ReqWait>();
        class ReqWait { public ManualResetEvent Done = new ManualResetEvent(false); public Dictionary<string, object> Reply; }
        public int LoadCount, RestartCount;   // file-loaded·playback-restart이 온 횟수 (AI 도구가 끝나길 기다릴 때 쓴다)

        public event Action<Dictionary<string, object>> Message;   // 읽기 스레드에서 불린다
        public event Action Exited;                               // 읽기 스레드에서 불린다

        public bool Running { get { try { return proc != null && !proc.HasExited; } catch { return false; } } }

        public static string FindExe()
        {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            string[] tries = {
                Path.Combine(Path.Combine(dir, "mpv"), "mpv.exe"),
                Path.Combine(Path.Combine(Path.Combine(dir, "engines"), "mpv"), "mpv.exe"),
            };
            foreach (string t in tries) if (File.Exists(t)) return t;
            return null;
        }

        public void Start(string exe, IntPtr wid, IEnumerable<string> options)
        {
            pipeName = "weplay-" + Process.GetCurrentProcess().Id + "-" + Environment.TickCount;
            StringBuilder args = new StringBuilder();
            args.Append("--wid=").Append(wid.ToInt64().ToString(CultureInfo.InvariantCulture));
            args.Append(" --input-ipc-server=\\\\.\\pipe\\").Append(pipeName);
            foreach (string o in options) args.Append(' ').Append(Quote(o));

            ProcessStartInfo psi = new ProcessStartInfo(exe, args.ToString());
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = Path.GetDirectoryName(exe);
            // 띄우기도 뒤 스레드에서: 백신이 처음 보는 mpv.exe(약 120MB)를 검사하는 동안에도 창은 바로 뜬다
            Thread t = new Thread(delegate()
            {
                try
                {
                    Process p = Process.Start(psi);
                    Native.KillWithUs(p);
                    proc = p;
                    App.Trace("mpv started " + pipeName);
                }
                catch (Exception ex)
                {
                    Log.Write("mpv를 띄우지 못함: " + ex.Message);
                    if (Exited != null) Exited();
                    return;
                }
                ReadLoop();
            });
            t.IsBackground = true;
            t.Name = "mpv ipc";
            t.Start();
        }

        public static string Quote(string a)
        {
            if (a.IndexOfAny(new[] { ' ', '"', '\t' }) < 0) return a;
            return "\"" + a.Replace("\"", "\\\"") + "\"";
        }

        void ReadLoop()
        {
            try
            {
                NamedPipeClientStream p = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                Stopwatch sw = Stopwatch.StartNew();
                while (true)
                {
                    try { p.Connect(15); break; }
                    catch (TimeoutException) { }
                    catch (IOException) { Thread.Sleep(10); }
                    if (!Running || sw.ElapsedMilliseconds > 15000) throw new IOException("mpv에 연결하지 못했어요.");
                }
                App.Trace("mpv ipc connected");
                lock (gate)
                {
                    pipe = p;
                    connected = true;
                    foreach (string line in pending) WriteLine(line);
                    pending.Clear();
                }

                using (StreamReader r = new StreamReader(p, new UTF8Encoding(false)))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        Dictionary<string, object> m = Json.Parse(line) as Dictionary<string, object>;
                        if (m == null) continue;
                        object rid;
                        if (m.TryGetValue("request_id", out rid) && rid is double && (double)rid > 0)
                        {
                            ReqWait w;
                            lock (gate) waits.TryGetValue((int)(double)rid, out w);
                            if (w != null) { w.Reply = m; w.Done.Set(); }
                            continue;
                        }
                        object evn;
                        if (m.TryGetValue("event", out evn))
                        {
                            if ((evn as string) == "file-loaded") Interlocked.Increment(ref LoadCount);
                            else if ((evn as string) == "playback-restart") Interlocked.Increment(ref RestartCount);
                        }
                        if (Message != null) Message(m);
                    }
                }
            }
            catch (Exception ex) { Log.Write("mpv 연결 끊김: " + ex.Message); }
            lock (gate) { connected = false; pipe = null; }
            if (Exited != null) Exited();
        }

        void WriteLine(string json)
        {
            byte[] b = Encoding.UTF8.GetBytes(json + "\n");
            try { pipe.Write(b, 0, b.Length); pipe.Flush(); }
            catch (Exception ex) { Log.Write("mpv에 보내지 못함: " + ex.Message); }
        }

        public void SendRaw(string json)
        {
            lock (gate)
            {
                if (connected) WriteLine(json);
                else pending.Add(json);
            }
        }

        public void Command(params object[] args)
        {
            StringBuilder sb = new StringBuilder("{\"command\":[");
            for (int i = 0; i < args.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Json.Encode(args[i]));
            }
            SendRaw(sb.Append("]}").ToString());
        }

        public void Set(string prop, object value) { Command("set_property", prop, value); }

        // 명령을 보내고 mpv의 답을 기다린다 (UI 스레드가 아닌 곳에서 쓴다). 시간 안에 답이 없으면 null
        public Dictionary<string, object> Request(int timeoutMs, params object[] args)
        {
            ReqWait w = new ReqWait();
            int id;
            lock (gate) { id = ++nextReq; waits[id] = w; }
            StringBuilder sb = new StringBuilder("{\"command\":[");
            for (int i = 0; i < args.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Json.Encode(args[i]));
            }
            SendRaw(sb.Append("],\"request_id\":").Append(id.ToString(CultureInfo.InvariantCulture)).Append('}').ToString());
            bool ok = w.Done.WaitOne(timeoutMs);
            lock (gate) waits.Remove(id);
            return ok ? w.Reply : null;
        }

        public void Observe(int id, string prop) { Command("observe_property", id, prop); }

        // 글자 그대로 보인다 ($는 $$로 막는다)
        public void ShowText(string text, int ms) { Command("expand-properties", "show-text", text.Replace("$", "$$"), ms); }

        // ${속성}·${osd-ass-cc/0}을 풀어서 보인다 (클라이언트 명령은 기본으로 풀지 않으므로 앞에 expand-properties)
        public void ShowExpanded(string text, int ms) { Command("expand-properties", "show-text", text, ms); }

        // 끝낼 때: 먼저 스스로 끝내게 하고, 늦으면 강제로
        public void Quit(bool keepPosition)
        {
            try
            {
                if (!Running) return;
                Command(keepPosition ? "quit-watch-later" : "quit");
                if (!proc.WaitForExit(1500)) proc.Kill();
            }
            catch { }
        }
    }

    // ---------------- 화면: 어두운 메뉴 ----------------

    public class DarkColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected { get { return App.MenuHot; } }
        public override Color MenuItemBorder { get { return App.MenuHot; } }
        public override Color MenuBorder { get { return App.Line; } }
        public override Color MenuItemSelectedGradientBegin { get { return App.MenuHot; } }
        public override Color MenuItemSelectedGradientEnd { get { return App.MenuHot; } }
        public override Color MenuItemPressedGradientBegin { get { return App.DropBack; } }
        public override Color MenuItemPressedGradientMiddle { get { return App.DropBack; } }
        public override Color MenuItemPressedGradientEnd { get { return App.DropBack; } }
        public override Color MenuStripGradientBegin { get { return App.MenuBack; } }
        public override Color MenuStripGradientEnd { get { return App.MenuBack; } }
        public override Color ToolStripDropDownBackground { get { return App.DropBack; } }
        public override Color ImageMarginGradientBegin { get { return App.DropBack; } }
        public override Color ImageMarginGradientMiddle { get { return App.DropBack; } }
        public override Color ImageMarginGradientEnd { get { return App.DropBack; } }
        public override Color SeparatorDark { get { return App.Line; } }
        public override Color SeparatorLight { get { return App.DropBack; } }
        public override Color CheckBackground { get { return App.DropBack; } }
        public override Color CheckSelectedBackground { get { return App.MenuHot; } }
        public override Color CheckPressedBackground { get { return App.MenuHot; } }
        public override Color ToolStripBorder { get { return App.MenuBack; } }
    }

    public class DarkRenderer : ToolStripProfessionalRenderer
    {
        public static readonly DarkRenderer Instance = new DarkRenderer();

        public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            ToolStripMenuItem mi = e.Item as ToolStripMenuItem;
            bool keys = mi != null && e.Item.IsOnDropDown && !string.IsNullOrEmpty(mi.ShortcutKeyDisplayString) && e.Text == mi.ShortcutKeyDisplayString;
            e.TextColor = !e.Item.Enabled ? App.InkDisabled : keys ? App.InkSub : App.Ink;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item != null && !e.Item.Enabled ? App.InkDisabled : App.InkSub;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            ToolStripItem it = e.Item;
            bool on = it.Selected || (it.Pressed && !it.IsOnDropDown);
            if (!on || (!it.Enabled && it.IsOnDropDown)) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(Point.Empty, it.Size);
            if (it.IsOnDropDown) r = new Rectangle(App.S(4), 0, r.Width - App.S(6), r.Height - 1);
            else r.Inflate(0, -App.S(1));
            using (SolidBrush b = new SolidBrush(App.MenuHot))
            using (GraphicsPath p = App.Round(r, App.S(5))) g.FillPath(b, p);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = e.ImageRectangle;
            float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f, u = Math.Min(r.Width, r.Height) * 0.3f;
            using (Pen p = new Pen(App.AccentText, Math.Max(1.5f, App.S(1.8f))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                g.DrawLines(p, new[] { new PointF(cx - u, cy), new PointF(cx - u * 0.3f, cy + u * 0.7f), new PointF(cx + u, cy - u * 0.7f) });
            }
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen p = new Pen(App.Line)) e.Graphics.DrawLine(p, App.S(10), y, e.Item.Width - App.S(8), y);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown)
            {
                using (Pen p = new Pen(App.Line))
                    e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }
            else
            {
                using (Pen p = new Pen(App.MenuLine))
                    e.Graphics.DrawLine(p, 0, e.ToolStrip.Height - 1, e.ToolStrip.Width, e.ToolStrip.Height - 1);
            }
        }
    }

    // ---------------- 화면: 작은 풍선 (단추 설명·위치 막대 시간) ----------------

    public class TipWindow : Form
    {
        string text = "";
        bool warn;
        public static bool NoClamp;

        public TipWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = App.TipBack;
            Font = App.UiFont;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x80;   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; }   // WM_NCHITTEST → HTTRANSPARENT: 마우스는 아래 창으로
            base.WndProc(ref m);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.RoundCorners(Handle, true);
        }

        public bool Showing { get { return IsHandleCreated && Native.IsWindowVisible(Handle); } }

        // 가운데 x, 아래 끝 y(화면 좌표)에 맞춰 띄운다
        public void ShowAt(string t, int centerX, int bottomY, bool isWarn)
        {
            bool same = t == text && warn == isWarn;
            text = t;
            warn = isWarn;
            Size sz = TextRenderer.MeasureText(t, Font);
            sz = new Size(sz.Width + App.S(18), sz.Height + App.S(10));
            int x = centerX - sz.Width / 2, y = bottomY - sz.Height;
            if (!NoClamp)   // 화면 끝에서 잘리지 않게 (화면 확인용으로 창을 화면 밖에 띄웠을 때는 그 자리 그대로)
            {
                Rectangle sb = Screen.FromPoint(new Point(centerX, bottomY)).Bounds;
                x = Math.Max(sb.Left + 2, Math.Min(x, sb.Right - sz.Width - 2));
                y = Math.Max(sb.Top + 2, y);
            }
            Native.SetWindowPos(Handle, (IntPtr)(-1), x, y, sz.Width, sz.Height, 0x0010 | 0x0040);   // TOPMOST, NOACTIVATE | SHOWWINDOW
            if (!same) Invalidate();
        }

        public void HideTip()
        {
            if (Showing) Native.ShowWindow(Handle, 0);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(warn ? App.WarnBack : App.TipBack);
            using (Pen p = new Pen(warn ? App.Warn : App.Line)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            TextRenderer.DrawText(g, text, Font, ClientRectangle, App.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }

    // ---------------- 화면: 영상 칸 (파일이 없을 때는 시작 화면) ----------------

    public class VideoPanel : Control
    {
        public bool Idle = true;
        public bool DropHover;
        public string Message;                       // 열지 못했어요 같은 안내
        public List<string> Recent = new List<string>();
        public event Action OpenClicked;
        public event Action<string> RecentClicked;

        Rectangle openRect;
        readonly List<Rectangle> recentRects = new List<Rectangle>();
        int hot = -2;   // -1 열기 단추, 0.. 최근 파일, -2 없음
        Bitmap icon;

        public VideoPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
        }

        public const int MaxRecentShown = 5;

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Idle ? App.Back : Color.Black);
            if (!Idle) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;

            int colW = Math.Min(ClientSize.Width - App.S(48), App.S(480));
            if (colW < App.S(220)) { openRect = Rectangle.Empty; recentRects.Clear(); return; }
            int iconSz = App.S(60);
            int titleH = TextRenderer.MeasureText("가", App.TitleFont).Height;
            int subH = TextRenderer.MeasureText("가", App.SmallFont).Height;
            int btnH = App.S(44), rowH = App.S(42);
            int rows = Math.Min(MaxRecentShown, Recent.Count);
            bool msg = !string.IsNullOrEmpty(Message);
            int total = iconSz + App.S(18) + titleH + App.S(8) + subH + App.S(26) + btnH;
            if (msg) total += App.S(14) + subH;
            if (rows > 0) total += App.S(34) + subH + App.S(8) + rows * rowH;
            // 다 들어가지 않으면 최근 파일을 줄인다
            while (rows > 0 && total > ClientSize.Height - App.S(24)) { rows--; total -= rowH; if (rows == 0) total -= App.S(34) + subH + App.S(8); }

            int x = (ClientSize.Width - colW) / 2;
            int y = Math.Max(App.S(12), (ClientSize.Height - total) / 2);

            if (icon == null)
            {
                Icon ic = App.LoadIcon(new Size(256, 256));
                if (ic != null) { icon = ic.ToBitmap(); ic.Dispose(); }
            }
            if (icon != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(icon, new Rectangle(x + (colW - iconSz) / 2, y, iconSz, iconSz));
            }
            y += iconSz + App.S(18);
            TextRenderer.DrawText(g, DropHover ? "놓으면 바로 재생해요" : "동영상을 끌어다 놓거나 열어 주세요", App.TitleFont,
                new Rectangle(x - App.S(40), y, colW + App.S(80), titleH), App.Ink, center);
            y += titleH + App.S(8);
            TextRenderer.DrawText(g, "배속  C 빠르게 · X 느리게 · Z 1배와 오가기 · 숫자 키로 바로 입력", App.SmallFont,
                new Rectangle(x - App.S(60), y, colW + App.S(120), subH), App.InkSub, center);
            y += subH + App.S(26);

            int bw = App.S(210);
            openRect = new Rectangle(x + (colW - bw) / 2, y, bw, btnH);
            using (GraphicsPath p = App.Round(openRect, App.S(10)))
            using (SolidBrush b = new SolidBrush(hot == -1 ? App.AccentHot : App.Accent)) g.FillPath(b, p);
            Size t1 = TextRenderer.MeasureText("파일 열기", App.BoldFont, Size.Empty, TextFormatFlags.NoPadding);
            Size t2 = TextRenderer.MeasureText("Ctrl+O", App.SmallFont, Size.Empty, TextFormatFlags.NoPadding);
            int gap = App.S(10), tx = openRect.Left + (openRect.Width - t1.Width - gap - t2.Width) / 2;
            TextRenderer.DrawText(g, "파일 열기", App.BoldFont, new Rectangle(tx, openRect.Top, t1.Width + 2, openRect.Height), Color.White, left);
            TextRenderer.DrawText(g, "Ctrl+O", App.SmallFont, new Rectangle(tx + t1.Width + gap, openRect.Top, t2.Width + 2, openRect.Height), Color.FromArgb(205, 220, 255), left);
            y += btnH;

            if (msg)
            {
                y += App.S(14);
                TextRenderer.DrawText(g, Message, App.SmallFont, new Rectangle(x - App.S(40), y, colW + App.S(80), subH), App.Warn, center);
                y += subH;
            }

            recentRects.Clear();
            if (rows > 0)
            {
                y += App.S(34);
                TextRenderer.DrawText(g, "최근에 본 파일", App.SmallFont, new Rectangle(x + App.S(12), y, colW, subH), App.InkSub, left);
                y += subH + App.S(8);
                for (int i = 0; i < rows; i++)
                {
                    Rectangle r = new Rectangle(x, y + i * rowH, colW, rowH - App.S(4));
                    recentRects.Add(r);
                    using (SolidBrush b = new SolidBrush(hot == i ? App.HoverBack : App.RowBack))
                    using (GraphicsPath p = App.Round(r, App.S(8))) g.FillPath(b, p);
                    string path = Recent[i];
                    string name = Path.GetFileName(path), folder = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
                    int folderW = Math.Min(App.S(150), TextRenderer.MeasureText(folder, App.SmallFont).Width + App.S(4));
                    Rectangle nr = new Rectangle(r.Left + App.S(12), r.Top, r.Width - App.S(36) - folderW, r.Height);
                    Rectangle fr = new Rectangle(r.Right - App.S(12) - folderW, r.Top, folderW, r.Height);
                    TextRenderer.DrawText(g, name, App.UiFont, nr, App.Ink, left);
                    TextRenderer.DrawText(g, folder, App.SmallFont, fr, App.InkSub, left | TextFormatFlags.Right);
                }
            }

            if (DropHover)
            {
                Rectangle d = ClientRectangle;
                d.Inflate(-App.S(14), -App.S(14));
                using (Pen pen = new Pen(App.Accent, App.S(2)))
                using (GraphicsPath p = App.Round(d, App.S(14)))
                {
                    pen.DashStyle = DashStyle.Dash;
                    g.DrawPath(pen, p);
                }
            }
        }

        int HitIdle(Point p)
        {
            if (!Idle) return -2;
            if (openRect.Contains(p)) return -1;
            for (int i = 0; i < recentRects.Count; i++) if (recentRects[i].Contains(p)) return i;
            return -2;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitIdle(e.Location);
            if (h != hot) { hot = h; Invalidate(); }
            Cursor = h != -2 ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hot != -2) { hot = -2; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Idle && e.Button == MouseButtons.Left)
            {
                int h = HitIdle(e.Location);
                // 열기·최근 파일을 누르면 여기서 끝낸다 (창의 클릭 처리로 넘기면 막 연 영상을 일시정지한다)
                if (h == -1) { if (OpenClicked != null) OpenClicked(); return; }
                if (h >= 0 && h < Recent.Count) { if (RecentClicked != null) RecentClicked(Recent[h]); return; }
            }
            base.OnMouseDown(e);
        }
    }

    // ---------------- 화면: 아래 조작 줄 ----------------

    public enum BarPart { None, Seek, Play, Time, Speed, SpeedMenu, SpeedDown, SpeedUp, Mute, Volume, Fullscreen }

    public class ControlBar : Control
    {
        public double Position, Duration, Speed = 1.0;
        public int Volume = 100;
        public bool Paused = true, Muted, HasFile, Fullscreen, ShowRemaining;

        public event Action<BarPart, MouseEventArgs> PartDown;
        public event Action<double> SeekTo;           // 끌고 있는 동안(빠르게)
        public event Action<double> SeekDone;         // 놓았을 때(정확히)
        public event Action<int> VolumeTo;
        public event Action<BarPart, int> Wheel;
        public event Action<BarPart, Rectangle> HoverPart;   // 마우스가 올라간 부분과 그 자리(화면 좌표)
        public event Action<bool, Point, double> SeekHover;  // 위치 막대 위 시간(화면 좌표). 벗어나면 false
        public event Func<string, bool> SpeedTyped;          // 입력한 배속. 받아들였으면 true
        public event Action<bool> SpeedEditEnded;           // true: Enter·Esc로 끝냈다 (창 포커스를 돌려준다)
        public event Action SpeedEditChanged;               // 입력 칸 글자가 바뀌었다 (틀렸다는 풍선을 안내로 되돌린다)

        Rectangle seekRect, playRect, timeRect, numRect, chevRect, speedDownRect, speedUpRect, muteRect, volRect, fsRect;
        BarPart hover = BarPart.None;
        bool draggingSeek, draggingVol;
        double dragPos = -1;
        int hoverX = -1;

        TextBox editor;
        bool editBad, ending;
        public static bool TestNoFocus;   // 화면 확인용: 입력 칸에 포커스를 주지 않는다 (창을 앞으로 가져오지 않게)
        string editStart;

        public ControlBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            // 눌러도 포커스를 가져가지 않는다: 배속 입력 중에 ✓·다른 단추를 눌러도 입력 칸이 먼저 닫히지 않게
            SetStyle(ControlStyles.Selectable, false);
            BackColor = App.Bar;
            Height = App.S(68);
        }

        void Layout2()
        {
            int w = ClientSize.Width, S10 = App.S(10);
            seekRect = new Rectangle(App.S(14), App.S(2), Math.Max(10, w - App.S(28)), App.S(20));
            int y = App.S(24), h = App.S(40);
            // 좁으면 시간 칸을 빼고 소리 막대를 줄여 단추끼리 겹치지 않게 한다
            bool narrow = w < App.S(600);
            playRect = new Rectangle(App.S(10), y, App.S(40), h);
            timeRect = new Rectangle(playRect.Right + App.S(4), y + App.S(6), narrow ? 0 : App.S(156), h - App.S(12));

            fsRect = new Rectangle(w - App.S(10) - App.S(40), y, App.S(40), h);
            int vw = narrow ? App.S(56) : App.S(84);
            volRect = new Rectangle(fsRect.Left - S10 - vw, y, vw, h);
            muteRect = new Rectangle(volRect.Left - App.S(36), y, App.S(34), h);

            int nw = App.S(86), cw = App.S(26), bw = App.S(36);
            int total = bw + nw + cw + bw;
            int cx = Math.Max(timeRect.Right + App.S(8), Math.Min((w - total) / 2, muteRect.Left - App.S(8) - total));
            speedDownRect = new Rectangle(cx, y, bw, h);
            numRect = new Rectangle(speedDownRect.Right, y, nw, h);
            chevRect = new Rectangle(numRect.Right, y, cw, h);
            speedUpRect = new Rectangle(chevRect.Right, y, bw, h);
            if (editor != null && editor.Visible) PlaceEditor();
        }

        public Rectangle SpeedBoxScreenRect { get { Layout2(); return RectangleToScreen(Rectangle.Union(numRect, chevRect)); } }
        public Rectangle PartScreenRect(BarPart p) { Layout2(); return RectangleToScreen(RectOf(p)); }

        Rectangle RectOf(BarPart p)
        {
            switch (p)
            {
                case BarPart.Play: return playRect;
                case BarPart.Time: return timeRect;
                case BarPart.Speed: return numRect;
                case BarPart.SpeedMenu: return chevRect;
                case BarPart.SpeedDown: return speedDownRect;
                case BarPart.SpeedUp: return speedUpRect;
                case BarPart.Mute: return muteRect;
                case BarPart.Volume: return volRect;
                case BarPart.Fullscreen: return fsRect;
            }
            return Rectangle.Empty;
        }

        BarPart HitTest(Point p)
        {
            Rectangle seekHit = seekRect;
            seekHit.Inflate(0, App.S(2));
            if (seekHit.Contains(p)) return BarPart.Seek;
            if (playRect.Contains(p)) return BarPart.Play;
            if (HasFile && timeRect.Width > 0 && timeRect.Contains(p)) return BarPart.Time;
            if (numRect.Contains(p)) return BarPart.Speed;
            if (chevRect.Contains(p)) return BarPart.SpeedMenu;
            if (speedDownRect.Contains(p)) return BarPart.SpeedDown;
            if (speedUpRect.Contains(p)) return BarPart.SpeedUp;
            if (muteRect.Contains(p)) return BarPart.Mute;
            if (volRect.Contains(p)) return BarPart.Volume;
            if (fsRect.Contains(p)) return BarPart.Fullscreen;
            return BarPart.None;
        }

        public static bool IsSpeedPart(BarPart p) { return p == BarPart.Speed || p == BarPart.SpeedMenu || p == BarPart.SpeedDown || p == BarPart.SpeedUp; }

        double SeekValueAt(int x)
        {
            if (Duration <= 0) return 0;
            double f = (x - seekRect.Left) / (double)Math.Max(1, seekRect.Width);
            return Math.Max(0, Math.Min(1, f)) * Duration;
        }

        int VolumeAt(int x)
        {
            Rectangle r = VolTrack();
            double f = (x - r.Left) / (double)Math.Max(1, r.Width);
            return (int)Math.Round(Math.Max(0, Math.Min(1, f)) * 100);
        }

        Rectangle VolTrack()
        {
            return new Rectangle(volRect.Left + App.S(6), volRect.Top + volRect.Height / 2 - App.S(2), volRect.Width - App.S(12), App.S(4));
        }

        Rectangle TrackRect(int th)
        {
            return new Rectangle(seekRect.Left, seekRect.Top + seekRect.Height / 2 - th / 2, seekRect.Width, th);
        }

        void RaiseSeekHover(int x, double sec)
        {
            if (SeekHover == null) return;
            if (x < 0) { SeekHover(false, Point.Empty, 0); return; }
            Rectangle t = TrackRect(App.S(6));
            Point p = PointToScreen(new Point(Math.Max(seekRect.Left, Math.Min(seekRect.Right, x)), t.Top - App.S(8)));
            SeekHover(true, p, sec);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Layout2();
            BarPart part = HitTest(e.Location);
            if (Editing)
            {
                if (part == BarPart.Speed) return;                                                       // 입력 칸 둘레: 그대로
                if (part == BarPart.SpeedMenu && e.Button == MouseButtons.Left) { Commit(false); return; }  // ✓ 적용
                Commit(true);                                                                            // 다른 곳: 맞으면 받고 닫는다
            }
            if (e.Button == MouseButtons.Left && part == BarPart.Seek && HasFile && Duration > 0)
            {
                draggingSeek = true;
                Capture = true;
                dragPos = SeekValueAt(e.X);
                if (SeekTo != null) SeekTo(dragPos);
                RaiseSeekHover(e.X, dragPos);
                Invalidate();
                return;
            }
            if (e.Button == MouseButtons.Left && part == BarPart.Volume)
            {
                draggingVol = true;
                Capture = true;
                Volume = VolumeAt(e.X);
                if (VolumeTo != null) VolumeTo(Volume);
                Invalidate();
                return;
            }
            if (PartDown != null) PartDown(part, e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Layout2();
            if (draggingSeek)
            {
                dragPos = SeekValueAt(e.X);
                hoverX = e.X;
                if (SeekTo != null) SeekTo(dragPos);
                RaiseSeekHover(e.X, dragPos);
                Invalidate();
                return;
            }
            if (draggingVol)
            {
                Volume = VolumeAt(e.X);
                if (VolumeTo != null) VolumeTo(Volume);
                Invalidate();
                return;
            }
            BarPart h = HitTest(e.Location);
            int hx = h == BarPart.Seek && HasFile && Duration > 0 ? e.X : -1;
            if (h != hover)
            {
                hover = h;
                if (HoverPart != null) HoverPart(h, h == BarPart.None || h == BarPart.Seek ? Rectangle.Empty : RectangleToScreen(RectOf(h)));
                Invalidate();
            }
            if (hx != hoverX) { hoverX = hx; RaiseSeekHover(hx, hx >= 0 ? SeekValueAt(hx) : 0); Invalidate(); }
            Cursor = h == BarPart.None ? Cursors.Default : h == BarPart.Speed ? Cursors.IBeam : Cursors.Hand;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (draggingSeek)
            {
                draggingSeek = false;
                Capture = false;
                double v = SeekValueAt(e.X);
                Position = v;
                if (SeekDone != null) SeekDone(v);
                dragPos = -1;
                if (!ClientRectangle.Contains(e.Location) || HitTest(e.Location) != BarPart.Seek) { hoverX = -1; RaiseSeekHover(-1, 0); }
                Invalidate();
            }
            if (draggingVol) { draggingVol = false; Capture = false; }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (draggingSeek) return;
            if (hover != BarPart.None || hoverX >= 0)
            {
                hover = BarPart.None;
                hoverX = -1;
                if (HoverPart != null) HoverPart(BarPart.None, Rectangle.Empty);
                RaiseSeekHover(-1, 0);
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Layout2();
            BarPart part = HitTest(PointToClient(Cursor.Position));
            if (Editing && IsSpeedPart(part)) { Nudge(e.Delta > 0 ? 1 : -1); return; }
            if (Wheel != null) Wheel(part, e.Delta);
        }

        public bool Dragging { get { return draggingSeek || draggingVol; } }

        // ----- 배속 직접 입력 (숫자 칸이 글 상자로 바뀐다) -----

        public bool Editing { get { return editor != null && editor.Visible; } }
        public IntPtr EditorHandle { get { return editor == null ? IntPtr.Zero : editor.Handle; } }

        // 입력한 숫자와 "×"를 묶어 보통 때 "1.85×"와 같은 자리·같은 줄에 놓는다 (×는 글자가 아니라 그린다)
        Rectangle NumberRect(string text)
        {
            // 그리는 것과 같은 장치(이 컨트롤의 Graphics)로 잰다. 장치 없이 재면 이 화면 배율에서 폭이 크게 나온다
            TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            int tw, xw, h;
            using (Graphics g = CreateGraphics())
            {
                tw = text.Length == 0 ? 0 : TextRenderer.MeasureText(g, text, App.SpeedFont, Size.Empty, f).Width;
                xw = TextRenderer.MeasureText(g, "×", App.SpeedFont, Size.Empty, f).Width;
                h = TextRenderer.MeasureText(g, "0", App.SpeedFont, Size.Empty, f).Height;
            }
            int caret = App.S(2);
            int left = numRect.Left + (numRect.Width - (tw + caret + xw)) / 2;
            return new Rectangle(left, numRect.Top + (numRect.Height - h) / 2, tw + caret, h);
        }

        void PlaceEditor()
        {
            editor.Bounds = NumberRect(editor.Text);
        }

        // initial이 있으면 그 글자로 시작(숫자 키를 눌렀을 때), 없으면 지금 배속을 모두 고른 채로 (치면 바뀐다)
        public void BeginEdit(string initial)
        {
            Layout2();
            if (editor == null)
            {
                editor = new TextBox();
                editor.BorderStyle = BorderStyle.None;
                editor.AutoSize = false;
                editor.Font = App.SpeedFont;
                editor.TextAlign = HorizontalAlignment.Left;
                editor.BackColor = App.EditBack;
                editor.ForeColor = Color.White;
                editor.MaxLength = 8;
                editor.ShortcutsEnabled = true;
                editor.HideSelection = false;
                editor.Visible = false;
                editor.KeyDown += EditorKeyDown;
                editor.KeyPress += EditorKeyPress;
                editor.TextChanged += delegate
                {
                    if (!Editing) return;
                    PlaceEditor();
                    if (editBad) editBad = false;
                    Invalidate();
                    if (SpeedEditChanged != null) SpeedEditChanged();
                };
                editor.MouseWheel += delegate(object o, MouseEventArgs me) { Nudge(me.Delta > 0 ? 1 : -1); };
                editor.LostFocus += delegate { if (Editing && !ending && !TestNoFocus) Commit(true); };
                Controls.Add(editor);
                Native.SendMessage(editor.Handle, 0xD3, (IntPtr)3, IntPtr.Zero);   // EM_SETMARGINS: 안쪽 여백 0
            }
            editBad = false;
            editStart = App.SpeedNumber(Speed);
            editor.Text = initial ?? editStart;
            PlaceEditor();
            editor.Visible = true;
            if (!TestNoFocus) editor.Focus();
            if (initial == null) editor.SelectAll();
            else editor.SelectionStart = editor.Text.Length;
            Invalidate();
        }

        // 화면 확인용 (MainForm.RunTest): 입력 칸에 글자를 넣고 Enter·↑↓
        public void TestEdit(string what, string arg)
        {
            if (!Editing) return;
            if (what == "text") { editor.Text = arg; editor.SelectionStart = editor.Text.Length; }
            else if (what == "enter") Commit(false);
            else if (what == "up") Nudge(1);
            else if (what == "down") Nudge(-1);
        }

        // ↑↓·휠: 입력 칸의 값을 0.05씩 (적용은 Enter)
        void Nudge(int dir)
        {
            if (!Editing) return;
            double v = App.ParseSpeed(editor.Text);
            if (double.IsNaN(v)) v = Speed;
            double k = dir > 0 ? Math.Floor(v * 20 + 1e-6) + 1 : Math.Ceiling(v * 20 - 1e-6) - 1;
            v = Math.Max(App.MinSpeed, Math.Min(App.MaxSpeed, k / 20));
            editor.Text = App.SpeedNumber(v);
            editor.SelectAll();
        }

        void EditorKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; e.Handled = true; Commit(false); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; e.Handled = true; EndEdit(true); }
            else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; e.Handled = true; Nudge(e.KeyCode == Keys.Up ? 1 : -1); }
        }

        void EditorKeyPress(object sender, KeyPressEventArgs e)
        {
            char c = e.KeyChar;
            if (char.IsControl(c)) return;
            if (char.IsDigit(c) || c == '.' || c == ',' || c == 'x' || c == 'X' || c == '%' || c == '×' || c == '배' || c == '속') return;
            e.Handled = true;
        }

        void Commit(bool fromBlur)
        {
            string t = editor.Text;
            // 다른 곳을 눌러 빠져나갈 때: 맞는 값이면 받고, 아니면 말없이 닫는다 (안내 풍선을 띄우지 않는다)
            if (fromBlur)
            {
                if (t.Trim() != editStart && !double.IsNaN(App.ParseSpeed(t)) && SpeedTyped != null) SpeedTyped(t);
                EndEdit(false);
                return;
            }
            if (SpeedTyped != null && SpeedTyped(t)) { EndEdit(true); return; }
            editBad = true;
            Invalidate();
            editor.SelectAll();
        }

        public void EndEdit() { EndEdit(false); }

        public void EndEdit(bool explicitEnd)
        {
            if (editor == null || !editor.Visible || ending) return;
            ending = true;
            try { editor.Visible = false; }
            finally { ending = false; }
            editBad = false;
            Invalidate();
            if (SpeedEditEnded != null) SpeedEditEnded(explicitEnd);
        }

        // ----- 그리기 -----

        protected override void OnPaint(PaintEventArgs e)
        {
            Layout2();
            Graphics g = e.Graphics;
            g.Clear(App.Bar);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            // 위치 막대
            double pos = dragPos >= 0 ? dragPos : Position;
            bool seekHot = (hover == BarPart.Seek && HasFile) || draggingSeek;
            int th = App.S(seekHot ? 6 : 4);
            Rectangle track = TrackRect(th);
            using (SolidBrush b = new SolidBrush(App.Track))
            using (GraphicsPath p = App.Round(track, th / 2f)) g.FillPath(b, p);
            if (HasFile && Duration > 0)
            {
                if (hoverX >= 0 && !draggingSeek)
                {
                    float hf = (float)((hoverX - seekRect.Left) / (double)Math.Max(1, seekRect.Width));
                    hf = Math.Max(0, Math.Min(1, hf));
                    using (SolidBrush b = new SolidBrush(App.TrackHover))
                    using (GraphicsPath p = App.Round(new RectangleF(track.Left, track.Top, track.Width * hf, track.Height), th / 2f)) g.FillPath(b, p);
                }
                float f = (float)Math.Max(0, Math.Min(1, pos / Duration));
                RectangleF done = new RectangleF(track.Left, track.Top, track.Width * f, track.Height);
                if (done.Width > 0.5f)
                    using (SolidBrush b = new SolidBrush(App.Accent))
                    using (GraphicsPath p = App.Round(done, th / 2f)) g.FillPath(b, p);
                if (seekHot)
                {
                    float kx = track.Left + track.Width * f, r = App.S(7);
                    using (SolidBrush b = new SolidBrush(Color.White))
                        g.FillEllipse(b, kx - r, track.Top + th / 2f - r, r * 2, r * 2);
                }
            }

            // 재생/일시정지
            DrawHover(g, playRect, BarPart.Play);
            using (SolidBrush ink = new SolidBrush(HasFile ? App.Ink : App.InkSub))
            {
                PointF c = Center(playRect);
                float u = App.S(8);
                if (Paused || !HasFile)
                    using (GraphicsPath p = new GraphicsPath())
                    {
                        p.AddPolygon(new[] { new PointF(c.X - u * 0.6f, c.Y - u), new PointF(c.X + u, c.Y), new PointF(c.X - u * 0.6f, c.Y + u) });
                        g.FillPath(ink, p);
                    }
                else
                {
                    using (GraphicsPath p = App.Round(new RectangleF(c.X - u * 0.8f, c.Y - u, u * 0.6f, u * 2), App.S(1.5f))) g.FillPath(ink, p);
                    using (GraphicsPath p = App.Round(new RectangleF(c.X + u * 0.2f, c.Y - u, u * 0.6f, u * 2), App.S(1.5f))) g.FillPath(ink, p);
                }
            }

            // 시간 (누르면 남은 시간)
            if (HasFile && timeRect.Width > 0)
            {
                if (hover == BarPart.Time) DrawHover(g, timeRect, BarPart.Time);
                Rectangle tr = timeRect;
                tr.Inflate(-App.S(8), 0);
                string cur = ShowRemaining && Duration > 0 ? "-" + App.TimeText(Math.Max(0, Duration - pos)) : App.TimeText(pos);
                TextFormatFlags ff = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
                Size cs = TextRenderer.MeasureText(g, cur, App.UiFont, Size.Empty, TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, cur, App.UiFont, tr, App.Ink, ff);
                Rectangle rest = new Rectangle(tr.Left + cs.Width, tr.Top, Math.Max(0, tr.Width - cs.Width), tr.Height);
                TextRenderer.DrawText(g, " / " + App.TimeText(Duration), App.UiFont, rest, App.InkSub, ff);
            }

            // 배속 (가장 크게): [−][ 1.5× ▾ ][+]
            bool notOne = Math.Abs(Speed - 1.0) > 0.001;
            Rectangle box = Rectangle.Union(numRect, chevRect);
            box.Inflate(0, -App.S(3));
            bool boxHot = hover == BarPart.Speed || hover == BarPart.SpeedMenu;
            Color back = notOne ? (boxHot ? App.SpeedOnHot : App.SpeedOn) : (boxHot ? App.HoverBack : App.SpeedOff);
            if (Editing) back = App.EditBack;
            using (GraphicsPath p = App.Round(box, App.S(9)))
            using (SolidBrush b = new SolidBrush(back)) g.FillPath(b, p);
            if (Editing)
            {
                // 같은 알약 둘레에 2px 테두리 (안쪽으로 그려 잘리지 않게)
                float pw = App.S(2);
                RectangleF ring = new RectangleF(box.X + pw / 2, box.Y + pw / 2, box.Width - pw, box.Height - pw);
                using (Pen pen = new Pen(editBad ? App.Warn : App.AccentText, pw))
                using (GraphicsPath p = App.Round(ring, App.S(9) - pw / 2)) g.DrawPath(pen, p);
                Rectangle nr = NumberRect(editor.Text);
                TextRenderer.DrawText(g, "×", App.SpeedFont, new Point(nr.Right, nr.Top), App.EditInk, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            }
            else
                TextRenderer.DrawText(g, App.SpeedText(Speed), App.SpeedFont, numRect, notOne ? Color.White : App.Ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            if (hover == BarPart.SpeedMenu)
            {
                Rectangle ch = chevRect;
                ch.Inflate(-App.S(2), -App.S(6));
                ch.Width -= App.S(1);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(40, 255, 255, 255)))
                using (GraphicsPath p = App.Round(ch, App.S(6))) g.FillPath(b, p);
            }
            using (Pen sep = new Pen(Color.FromArgb(notOne || Editing ? 70 : 45, 255, 255, 255)))
                g.DrawLine(sep, chevRect.Left, box.Top + App.S(9), chevRect.Left, box.Bottom - App.S(9));
            using (Pen pen = new Pen(notOne || Editing ? App.EditInk : App.InkSub, App.S(1.6f)))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                PointF c = Center(chevRect);
                c.X -= App.S(1);
                float u = App.S(4);
                if (Editing)   // ▾ 자리에 ✓ (누르면 적용). 알약 폭은 그대로
                    g.DrawLines(pen, new[] { new PointF(c.X - u, c.Y), new PointF(c.X - u * 0.3f, c.Y + u * 0.7f), new PointF(c.X + u, c.Y - u * 0.7f) });
                else
                    g.DrawLines(pen, new[] { new PointF(c.X - u, c.Y - u * 0.45f), new PointF(c.X, c.Y + u * 0.55f), new PointF(c.X + u, c.Y - u * 0.45f) });
            }
            DrawHover(g, speedDownRect, BarPart.SpeedDown);
            DrawHover(g, speedUpRect, BarPart.SpeedUp);
            using (Pen pen = new Pen(App.Ink, App.S(2)))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                PointF a = Center(speedDownRect), b2 = Center(speedUpRect);
                float u = App.S(6);
                g.DrawLine(pen, a.X - u, a.Y, a.X + u, a.Y);
                g.DrawLine(pen, b2.X - u, b2.Y, b2.X + u, b2.Y);
                g.DrawLine(pen, b2.X, b2.Y - u, b2.X, b2.Y + u);
            }

            // 소리
            DrawHover(g, muteRect, BarPart.Mute);
            DrawSpeaker(g, muteRect, Muted || Volume == 0);
            Rectangle vt = VolTrack();
            using (SolidBrush b = new SolidBrush(App.Track))
            using (GraphicsPath p = App.Round(vt, vt.Height / 2f)) g.FillPath(b, p);
            float vf = Muted ? 0 : Volume / 100f;
            if (vf > 0)
                using (SolidBrush b = new SolidBrush(App.Ink))
                using (GraphicsPath p = App.Round(new RectangleF(vt.Left, vt.Top, vt.Width * vf, vt.Height), vt.Height / 2f)) g.FillPath(b, p);
            if (hover == BarPart.Volume || draggingVol)
            {
                float r = App.S(6), kx = vt.Left + vt.Width * vf;
                using (SolidBrush b = new SolidBrush(Color.White)) g.FillEllipse(b, kx - r, vt.Top + vt.Height / 2f - r, r * 2, r * 2);
            }

            // 전체 화면
            DrawHover(g, fsRect, BarPart.Fullscreen);
            using (Pen pen = new Pen(App.Ink, App.S(2)))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                PointF c = Center(fsRect);
                float u = App.S(8), k = App.S(4);
                if (!Fullscreen)
                {
                    g.DrawLines(pen, new[] { new PointF(c.X - u, c.Y - u + k), new PointF(c.X - u, c.Y - u), new PointF(c.X - u + k, c.Y - u) });
                    g.DrawLines(pen, new[] { new PointF(c.X + u - k, c.Y - u), new PointF(c.X + u, c.Y - u), new PointF(c.X + u, c.Y - u + k) });
                    g.DrawLines(pen, new[] { new PointF(c.X - u, c.Y + u - k), new PointF(c.X - u, c.Y + u), new PointF(c.X - u + k, c.Y + u) });
                    g.DrawLines(pen, new[] { new PointF(c.X + u - k, c.Y + u), new PointF(c.X + u, c.Y + u), new PointF(c.X + u, c.Y + u - k) });
                }
                else
                {
                    g.DrawLines(pen, new[] { new PointF(c.X - u, c.Y - u + k), new PointF(c.X - u + k, c.Y - u + k), new PointF(c.X - u + k, c.Y - u) });
                    g.DrawLines(pen, new[] { new PointF(c.X + u - k, c.Y - u), new PointF(c.X + u - k, c.Y - u + k), new PointF(c.X + u, c.Y - u + k) });
                    g.DrawLines(pen, new[] { new PointF(c.X - u, c.Y + u - k), new PointF(c.X - u + k, c.Y + u - k), new PointF(c.X - u + k, c.Y + u) });
                    g.DrawLines(pen, new[] { new PointF(c.X + u - k, c.Y + u), new PointF(c.X + u - k, c.Y + u - k), new PointF(c.X + u, c.Y + u - k) });
                }
            }
        }

        void DrawHover(Graphics g, Rectangle r, BarPart part)
        {
            if (hover != part) return;
            Rectangle h = r;
            h.Inflate(-App.S(2), part == BarPart.Time ? 0 : -App.S(4));
            using (SolidBrush b = new SolidBrush(App.HoverBack))
            using (GraphicsPath p = App.Round(h, App.S(7))) g.FillPath(b, p);
        }

        static PointF Center(Rectangle r) { return new PointF(r.Left + r.Width / 2f, r.Top + r.Height / 2f); }

        static void DrawSpeaker(Graphics g, Rectangle r, bool off)
        {
            PointF c = Center(r);
            c.X -= App.S(2);
            float u = App.S(7);
            using (SolidBrush ink = new SolidBrush(App.Ink))
                g.FillPolygon(ink, new[] {
                    new PointF(c.X - u, c.Y - u * 0.4f), new PointF(c.X - u * 0.45f, c.Y - u * 0.4f), new PointF(c.X + u * 0.15f, c.Y - u),
                    new PointF(c.X + u * 0.15f, c.Y + u), new PointF(c.X - u * 0.45f, c.Y + u * 0.4f), new PointF(c.X - u, c.Y + u * 0.4f) });
            using (Pen pen = new Pen(App.Ink, App.S(1.6f)))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                if (off)
                {
                    g.DrawLine(pen, c.X + u * 0.5f, c.Y - u * 0.4f, c.X + u * 1.25f, c.Y + u * 0.4f);
                    g.DrawLine(pen, c.X + u * 0.5f, c.Y + u * 0.4f, c.X + u * 1.25f, c.Y - u * 0.4f);
                }
                else
                    g.DrawArc(pen, c.X - u * 0.2f, c.Y - u * 0.7f, u * 1.2f, u * 1.4f, -55, 110);
            }
        }
    }

    // ---------------- 화면: 어두운 단추·창 (단축키·정보) ----------------

    public class DarkButton : Control, IButtonControl
    {
        public bool Primary;
        bool hot, down;
        DialogResult result = DialogResult.None;

        public DarkButton(string text, bool primary)
        {
            Text = text;
            Primary = primary;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Font = primary ? App.BoldFont : App.UiFont;
            Cursor = Cursors.Hand;
            Size = new Size(Math.Max(App.S(96), TextRenderer.MeasureText(text, Font).Width + App.S(32)), App.S(36));
        }

        public DialogResult DialogResult { get { return result; } set { result = value; } }
        public void NotifyDefault(bool value) { }
        public void PerformClick() { OnClick(EventArgs.Empty); }

        protected override void OnClick(EventArgs e)
        {
            Form f = FindForm();
            if (f != null && result != DialogResult.None) f.DialogResult = result;
            base.OnClick(e);
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override bool IsInputKey(Keys k) { return k == Keys.Enter || k == Keys.Space || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = true; PerformClick(); }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : App.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color back = Primary ? (hot || down ? App.AccentHot : App.Accent) : (hot || down ? App.MenuHot : App.SpeedOff);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = App.Round(r, App.S(8)))
            {
                using (SolidBrush b = new SolidBrush(back)) g.FillPath(b, p);
                if (Focused && ShowFocusCues)
                    using (Pen pen = new Pen(App.AccentText, App.S(1.5f))) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Primary ? Color.White : App.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }

    public class DarkDialog : Form
    {
        protected readonly DarkButton CloseButton;

        public DarkDialog(string title)
        {
            Text = title;
            Icon = App.AppIcon;
            BackColor = App.DropBack;
            ForeColor = App.Ink;
            Font = App.UiFont;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            CloseButton = new DarkButton("닫기", true);
            CloseButton.DialogResult = DialogResult.OK;
            Controls.Add(CloseButton);
            AcceptButton = CloseButton;
            CancelButton = CloseButton;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.DarkTitle(Handle);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            CloseButton.Focus();
        }

        protected static void Section(Graphics g, string text, int x, int y, int w)
        {
            TextRenderer.DrawText(g, text, App.BoldFont, new Rectangle(x, y, w, App.S(24)), App.AccentText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        // 글쇠 모양(둥근 칸) + 설명 한 줄
        protected static void KeyRow(Graphics g, string keys, string desc, int x, int y, int keyW, int w)
        {
            TextFormatFlags f = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            int h = App.S(30);
            int kx = x;
            foreach (string k in keys.Split(new[] { "  " }, StringSplitOptions.RemoveEmptyEntries))
            {
                int kw = TextRenderer.MeasureText(k, App.SmallFont, Size.Empty, TextFormatFlags.NoPadding).Width + App.S(14);
                if (kx + kw > x + keyW) break;
                Rectangle kr = new Rectangle(kx, y + App.S(4), kw, h - App.S(8));
                using (GraphicsPath p = App.Round(kr, App.S(5)))
                {
                    using (SolidBrush b = new SolidBrush(App.KeyBack)) g.FillPath(b, p);
                    using (Pen pen = new Pen(App.Line)) g.DrawPath(pen, p);
                }
                TextRenderer.DrawText(g, k, App.SmallFont, kr, App.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                kx += kw + App.S(5);
            }
            TextRenderer.DrawText(g, desc, App.UiFont, new Rectangle(x + keyW + App.S(8), y, w - keyW - App.S(8), h), App.Ink, f);
        }
    }

    public class KeysDialog : DarkDialog
    {
        // 두 칸으로 나눠 보인다. 글쇠 여럿은 두 칸 띄어 쓴다
        static readonly string[][] LeftCol = {
            new[] { "#배속" },
            new[] { "C  ]", "0.1배 빠르게" },
            new[] { "X  [", "0.1배 느리게" },
            new[] { "Z  Backspace", "1배와 직전 배속 오가기" },
            new[] { "0~9", "배속 직접 입력 (예: 1.85 Enter)" },
            new[] { "휠", "배속 칸 위에서 0.1배씩" },
            new[] { "#재생" },
            new[] { "Space", "재생 / 일시정지" },
            new[] { "←  →", "5초 (Shift 1초)" },
            new[] { "Ctrl+←  Ctrl+→", "30초" },
            new[] { ",  .", "한 장면씩 (일시정지 중)" },
            new[] { "Home", "처음부터" },
            new[] { "B", "지금 자리 표시 넣기 / 빼기" },
        };
        static readonly string[][] RightCol = {
            new[] { "#화면·소리" },
            new[] { "Enter  F", "전체 화면 (Esc로 나가기)" },
            new[] { "↑  ↓", "소리 크게 / 작게" },
            new[] { "M", "소리 끄기" },
            new[] { "S", "자막 보이기 / 숨기기" },
            new[] { "T", "항상 위" },
            new[] { "H", "전체 화면에서 조작 줄 자동 숨기기" },
            new[] { "#파일" },
            new[] { "Ctrl+O", "열기" },
            new[] { "PgUp  PgDn", "같은 폴더의 앞·다음 파일" },
            new[] { "Ctrl+W", "닫기" },
            new[] { "F1", "단축키" },
        };

        readonly int colW, keyW, rowH, pad;

        public KeysDialog() : base("weplay 단축키")
        {
            colW = App.S(330); keyW = App.S(132); rowH = App.S(30); pad = App.S(24);
            int rows = Math.Max(ColHeight(LeftCol), ColHeight(RightCol));
            ClientSize = new Size(pad * 2 + colW * 2 + App.S(24), pad + rows + App.S(20) + CloseButton.Height + pad);
            CloseButton.Location = new Point(ClientSize.Width - pad - CloseButton.Width, ClientSize.Height - pad - CloseButton.Height);
        }

        int ColHeight(string[][] col)
        {
            int h = 0;
            foreach (string[] r in col) h += r.Length == 1 ? (h == 0 ? App.S(28) : App.S(40)) : rowH;
            return h;
        }

        void DrawColumn(Graphics g, string[][] col, int x)
        {
            int y = pad;
            bool first = true;
            foreach (string[] r in col)
            {
                if (r.Length == 1)
                {
                    if (!first) y += App.S(12);
                    Section(g, r[0].Substring(1), x, y, colW);
                    y += App.S(28);
                }
                else { KeyRow(g, r[0], r[1], x, y, keyW, colW); y += rowH; }
                first = false;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            DrawColumn(g, LeftCol, pad);
            DrawColumn(g, RightCol, pad + colW + App.S(24));
        }
    }

    public class AboutDialog : DarkDialog
    {
        readonly string mpvVersion;
        readonly int pad;
        Bitmap icon;

        public AboutDialog(string mpvVer) : base("weplay 정보")
        {
            mpvVersion = string.IsNullOrEmpty(mpvVer) ? "준비 중" : mpvVer;
            pad = App.S(24);
            ClientSize = new Size(App.S(500), App.S(286));
            DarkButton notices = new DarkButton("라이선스 보기", false);
            notices.Click += delegate { OpenNotices(); };
            Controls.Add(notices);
            CloseButton.Location = new Point(ClientSize.Width - pad - CloseButton.Width, ClientSize.Height - pad - CloseButton.Height);
            notices.Location = new Point(CloseButton.Left - App.S(8) - notices.Width, CloseButton.Top);
            Icon ic = App.LoadIcon(new Size(256, 256));
            if (ic != null) { icon = ic.ToBitmap(); ic.Dispose(); }
        }

        void OpenNotices()
        {
            string path = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "THIRD-PARTY-NOTICES.txt");
            try
            {
                if (File.Exists(path)) Process.Start(path);
                else MessageBox.Show(this, "THIRD-PARTY-NOTICES.txt 파일을 찾지 못했어요.\n" + path, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { Log.Write("라이선스 파일 열기 실패: " + ex.Message); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            int isz = App.S(56), x = pad + isz + App.S(18), w = ClientSize.Width - x - pad, y = pad;
            if (icon != null) g.DrawImage(icon, new Rectangle(pad, pad, isz, isz));
            TextFormatFlags f = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak;
            TextRenderer.DrawText(g, "weplay", App.TitleFont, new Rectangle(x, y, w, App.S(30)), App.Ink, f);
            Size ts = TextRenderer.MeasureText("weplay", App.TitleFont, Size.Empty, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, App.Version, App.UiFont, new Rectangle(x + ts.Width + App.S(8), y + ts.Height - TextRenderer.MeasureText("0", App.UiFont, Size.Empty, TextFormatFlags.NoPadding).Height - App.S(1), App.S(120), App.S(24)), App.InkSub, f);
            y += App.S(34);
            TextRenderer.DrawText(g, "배속이 편한 가벼운 동영상 플레이어", App.UiFont, new Rectangle(x, y, w, App.S(24)), App.Ink, f);
            y += App.S(26);
            TextRenderer.DrawText(g, "© 2026 WENIV Corp.", App.SmallFont, new Rectangle(x, y, w, App.S(22)), App.InkSub, f);
            y += App.S(40);
            using (Pen p = new Pen(App.Line)) g.DrawLine(p, pad, y, ClientSize.Width - pad, y);
            y += App.S(16);
            string body = "영상 재생에는 mpv " + mpvVersion.Replace("mpv ", "") + "(GPL v3)를 별도 프로그램으로 실행해 써요. " +
                "mpv와 함께 든 라이브러리의 저작권·라이선스·소스 안내는 설치 폴더의 THIRD-PARTY-NOTICES.txt에 있어요.";
            TextRenderer.DrawText(g, body, App.SmallFont, new Rectangle(pad, y, ClientSize.Width - pad * 2, App.S(70)), App.InkSub, f);
        }
    }

    // ---------------- 창 ----------------

    public class Track
    {
        public int Id;
        public string Type, Title, Lang;
        public bool Selected, External;

        public string Label(int n)
        {
            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrEmpty(Title)) sb.Append(Title);
            if (!string.IsNullOrEmpty(Lang)) { if (sb.Length > 0) sb.Append("  "); sb.Append('(').Append(Lang).Append(')'); }
            if (sb.Length == 0) sb.Append((Type == "sub" ? "자막 " : "소리 ") + n);
            if (External) sb.Append("  · 파일");
            return sb.ToString().Replace("&", "&&");
        }
    }

    public partial class MainForm : Form
    {
        readonly Settings st;
        readonly VideoPanel video;
        readonly ControlBar bar;
        readonly MenuStrip menu = new MenuStrip();
        readonly Mpv mpv = new Mpv();
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer tipTimer = new System.Windows.Forms.Timer();
        readonly ContextMenuStrip speedMenu = new ContextMenuStrip();
        readonly ContextMenuStrip ctxMenu = new ContextMenuStrip();
        readonly Dictionary<string, Action> cmds = new Dictionary<string, Action>();
        readonly List<ToolStripItem> fileItems = new List<ToolStripItem>();   // 파일이 열려 있어야 쓸 수 있는 메뉴
        ToolStripMenuItem mFile, mPlay, mAudio, mView, mHelp;
        TipWindow tip;
        BarPart tipPart;
        Rectangle tipRect;
        bool menusBuilt, menuActive;
        string pendingOpen;

        // mpv가 알려 준 상태 (읽기 스레드가 쓰고 화면 타이머가 읽는다)
        readonly object stateGate = new object();
        double mPos, mDur;
        bool mPaused = true, mEof, mIdle = true, mDirty, mSubVisible = true;
        int mVideoW, mVideoH;
        string mpvVersion;
        List<Track> tracks = new List<Track>();

        string currentPath;
        List<double> marks = new List<double>();   // 보다가 B로 표시해 둔 시각 (UI 스레드에서만 만진다)
        bool closing, fullscreen, firstFrameTraced, resumeChecked, mpvRestarted;
        Rectangle normalBounds;
        FormWindowState normalState;
        Point lastCursor;
        long lastMoveTick;
        bool cursorHidden;
        long saveDueTick;
        long lastClickTick;
        long messageUntil, tipUntil;
        bool tipWarn, forceIdle, testQuiet;

        protected override bool ShowWithoutActivation { get { return testQuiet; } }

        public MainForm(Settings s, string openAtStart)
        {
            st = s;
            pendingOpen = openAtStart;
            Text = App.Name;
            Icon = App.AppIcon;
            Font = App.UiFont;
            BackColor = App.Back;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            AllowDrop = true;
            MinimumSize = new Size(App.S(520), App.S(320));
            StartPosition = FormStartPosition.Manual;

            Rectangle b = st.Bounds;
            bool visible = false;
            if (b.Width >= MinimumSize.Width && b.Height >= MinimumSize.Height)
                foreach (Screen sc in Screen.AllScreens)
                    if (sc.WorkingArea.IntersectsWith(new Rectangle(b.X + 40, b.Y + 10, Math.Max(1, b.Width - 80), App.S(30)))) visible = true;
            Bounds = visible ? FitOnScreen(b) : DefaultBounds();
            // 화면 확인용 (WEPLAY_INSTANCE가 있을 때만): WEPLAY_TEST_WINDOW=x,y,w,h 자리에, 앞으로 가져오지 않고 띄운다 (보통 화면 밖)
            string tw = Single.Tag.Length > 0 ? Environment.GetEnvironmentVariable("WEPLAY_TEST_WINDOW") : null;
            if (!string.IsNullOrEmpty(tw))
            {
                string[] q = tw.Split(',');
                Bounds = new Rectangle(int.Parse(q[0]), int.Parse(q[1]), int.Parse(q[2]), int.Parse(q[3]));
                testQuiet = true;
                ControlBar.TestNoFocus = true;
                TipWindow.NoClamp = true;
            }
            if (st.Maximized) WindowState = FormWindowState.Maximized;
            TopMost = st.OnTop;

            video = new VideoPanel();
            video.Dock = DockStyle.Fill;
            video.Recent = ExistingRecent();
            bar = new ControlBar();
            bar.Dock = DockStyle.Bottom;
            bar.Speed = st.Speed;
            bar.Volume = st.Volume;
            bar.Muted = st.Mute;
            bar.ShowRemaining = st.ShowRemaining;
            CreateMenuBar();
            Controls.Add(video);
            Controls.Add(bar);
            Controls.Add(menu);
            MainMenuStrip = menu;

            // 끌어 놓기는 자식 컨트롤에서 창으로 올라오지 않으므로 둘 다 받는다
            foreach (Control c in new Control[] { video, bar })
            {
                c.AllowDrop = true;
                c.DragEnter += delegate(object o, DragEventArgs e) { OnDragEnter(e); };
                c.DragLeave += delegate(object o, EventArgs e) { OnDragLeave(e); };
                c.DragDrop += delegate(object o, DragEventArgs e) { OnDragDrop(e); };
            }
            video.MouseDown += VideoMouseDown;
            video.MouseWheel += delegate(object o, MouseEventArgs e) { if (currentPath != null) ChangeVolume(e.Delta > 0 ? 5 : -5); };
            video.OpenClicked += OpenDialog;
            video.RecentClicked += delegate(string p) { Open(p); };
            bar.PartDown += BarPartDown;
            bar.SeekTo += delegate(double v) { mpv.Command("seek", v, "absolute+keyframes"); lock (stateGate) { mPos = v; mEof = false; } };
            bar.SeekDone += delegate(double v) { mpv.Command("seek", v, "absolute+exact"); lock (stateGate) { mPos = v; mEof = false; } };
            bar.VolumeTo += delegate(int v) { SetVolume(v, false); };
            bar.Wheel += delegate(BarPart part, int delta)
            {
                if (ControlBar.IsSpeedPart(part)) StepSpeed(delta > 0 ? 1 : -1);
                else ChangeVolume(delta > 0 ? 5 : -5);
            };
            bar.HoverPart += OnBarHover;
            bar.SeekHover += OnSeekHover;
            bar.SpeedTyped += OnSpeedTyped;
            bar.SpeedEditChanged += delegate { if (tipWarn) ShowEditHint(null); };
            bar.SpeedEditEnded += delegate(bool explicitEnd)
            {
                App.Trace("speed edit end");
                HideTip();
                if (explicitEnd) { ActiveControl = null; Focus(); }
            };

            RegisterCommands();

            tick.Interval = 50;
            tick.Tick += Tick;
            tipTimer.Interval = 450;
            tipTimer.Tick += delegate { tipTimer.Stop(); ShowPartTip(); };
        }

        // 처음 크기: 지금 마우스가 있는 화면의 절반쯤, 16:9 영상이 꼭 맞게, 가운데
        Rectangle DefaultBounds()
        {
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int w = (int)Math.Max(App.S(720), Math.Min(App.S(1280), wa.Width * 0.5));
            w = Math.Min(w, wa.Width - App.S(40));
            int h = w * 9 / 16 + App.S(68 + 30 + 32);
            h = Math.Min(h, (int)(wa.Height * 0.9));
            return new Rectangle(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2, w, h);
        }

        // 기억해 둔 자리가 화면보다 크거나 밖으로 나가 있으면 화면 안으로
        static Rectangle FitOnScreen(Rectangle b)
        {
            Rectangle wa = Screen.FromRectangle(b).WorkingArea;
            int w = Math.Min(b.Width, wa.Width), h = Math.Min(b.Height, wa.Height);
            int x = Math.Max(wa.Left, Math.Min(b.X, wa.Right - w)), y = Math.Max(wa.Top, Math.Min(b.Y, wa.Bottom - h));
            return new Rectangle(x, y, w, h);
        }

        List<string> ExistingRecent()
        {
            List<string> r = new List<string>();
            foreach (string p in st.Recent)
            {
                try { if (File.Exists(p)) r.Add(p); } catch { }
                if (r.Count >= VideoPanel.MaxRecentShown) break;
            }
            return r;
        }

        // 창 손잡이가 생기는 즉시 mpv를 띄운다 (창이 그려지는 동안 함께 준비되게)
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.DarkTitle(Handle);
            App.Trace("form handle " + Handle.ToInt64().ToString(CultureInfo.InvariantCulture));
        }

        public void StartEngine()
        {
            string exe = Mpv.FindExe();
            if (exe == null)
            {
                MessageBox.Show(this, "재생 엔진(mpv)을 찾지 못했어요. weplay를 다시 설치해 주세요.", App.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            mpv.Message += OnMpvMessage;
            mpv.Exited += delegate { if (!closing) SafeInvoke(OnMpvExited); };
            mpv.Start(exe, video.Handle, EngineOptions());
            int id = 1;
            foreach (string p in new[] { "time-pos", "duration", "pause", "idle-active", "speed", "volume", "mute", "eof-reached",
                                         "sub-visibility", "track-list", "dwidth", "dheight", "mpv-version" })
                mpv.Observe(id++, p);
            if (!string.IsNullOrEmpty(pendingOpen)) { Open(pendingOpen); pendingOpen = null; }
            else SetIdle(true, null);
        }

        List<string> EngineOptions()
        {
            List<string> o = new List<string> {
                "--no-config", "--idle=yes", "--force-window=yes", "--keep-open=yes",
                "--terminal=no", "--osc=no", "--ytdl=no", "--load-scripts=no", "--load-stats-overlay=no",
                "--load-console=no", "--load-commands=no", "--load-select=no", "--load-positioning=no",
                "--load-auto-profiles=no", "--load-context-menu=no",
                "--input-default-bindings=no", "--input-builtin-bindings=no", "--input-vo-keyboard=no", "--input-cursor=no",
                "--input-builtin-drag-and-drop=no", "--input-builtin-dragging=no", "--cursor-autohide=no",
                "--osd-bar=no", "--osd-font=Malgun Gothic", "--osd-font-size=34", "--osd-duration=900",
                "--sub-font=Malgun Gothic", "--sub-auto=fuzzy", "--slang=ko,kor,kr,en,eng", "--alang=ko,kor,kr",
                "--hwdec=auto-safe", "--af=scaletempo2=max-speed=8", "--background-color=#000000",
                "--resume-playback=yes", "--watch-later-options=start", "--watch-later-dir=" + App.PositionsDir,
                "--gpu-shader-cache-dir=" + Path.Combine(App.DataDir, "cache"), "--icc-cache-dir=" + Path.Combine(App.DataDir, "cache"),
                "--speed=" + st.Speed.ToString("0.##", CultureInfo.InvariantCulture),
                "--volume=" + st.Volume, "--mute=" + (st.Mute ? "yes" : "no"),
            };
            string log = Environment.GetEnvironmentVariable("WEPLAY_MPV_LOG");
            if (!string.IsNullOrEmpty(log)) o.Add("--log-file=" + log);
            return o;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            App.Trace("window shown");
            tick.Start();
            lastCursor = Cursor.Position;
            lastMoveTick = Environment.TickCount;
            // 메뉴 항목은 창이 먼저 그려진 뒤에 만든다 (뜨는 시간을 늘리지 않게)
            BeginInvoke(new Action(BuildMenus));
            BeginInvoke(new Action(StartAiPipe));   // AI 연결 파이프는 그다음에 (뜨는 시간을 늘리지 않게)
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            HideTip();
        }

        void SafeInvoke(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        // ----- mpv 메시지 (읽기 스레드) -----

        void OnMpvMessage(Dictionary<string, object> m)
        {
            object ev;
            if (!m.TryGetValue("event", out ev)) return;
            string e = ev as string;
            if (e == "property-change")
            {
                object nameObj, data;
                m.TryGetValue("name", out nameObj);
                m.TryGetValue("data", out data);
                string name = nameObj as string;
                lock (stateGate)
                {
                    switch (name)
                    {
                        case "time-pos": mPos = data is double ? (double)data : 0; break;
                        case "duration": mDur = data is double ? (double)data : 0; break;
                        case "pause": mPaused = data is bool && (bool)data; break;
                        case "eof-reached": mEof = data is bool && (bool)data; break;
                        case "idle-active": mIdle = data is bool && (bool)data; break;
                        case "sub-visibility": mSubVisible = !(data is bool) || (bool)data; break;
                        case "dwidth": mVideoW = data is double ? (int)(double)data : 0; break;
                        case "dheight": mVideoH = data is double ? (int)(double)data : 0; break;
                        case "mpv-version": mpvVersion = data as string; break;
                        case "track-list": tracks = ParseTracks(data as List<object>); break;
                    }
                    mDirty = true;
                }
                if (name == "speed" && data is double) { double v = (double)data; SafeInvoke(delegate { OnSpeedFromEngine(v); }); }
                else if (name == "volume" && data is double) { double v = (double)data; SafeInvoke(delegate { bar.Volume = (int)Math.Round(v); bar.Invalidate(); }); }
                else if (name == "mute" && data is bool) { bool v = (bool)data; SafeInvoke(delegate { bar.Muted = v; bar.Invalidate(); }); }
            }
            else if (e == "file-loaded") SafeInvoke(OnFileLoaded);
            else if (e == "playback-restart") SafeInvoke(OnPlaybackRestart);
            else if (e == "end-file")
            {
                object reason;
                m.TryGetValue("reason", out reason);
                if ((reason as string) == "error") SafeInvoke(delegate { OnOpenFailed(); });
            }
        }

        static List<Track> ParseTracks(List<object> list)
        {
            List<Track> r = new List<Track>();
            if (list == null) return r;
            foreach (object o in list)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d == null) continue;
                object v;
                Track t = new Track();
                if (d.TryGetValue("id", out v) && v is double) t.Id = (int)(double)v;
                if (d.TryGetValue("type", out v)) t.Type = v as string;
                if (d.TryGetValue("title", out v)) t.Title = v as string;
                if (d.TryGetValue("lang", out v)) t.Lang = v as string;
                if (d.TryGetValue("selected", out v)) t.Selected = v is bool && (bool)v;
                if (d.TryGetValue("external", out v)) t.External = v is bool && (bool)v;
                r.Add(t);
            }
            return r;
        }

        void OnMpvExited()
        {
            // mpv가 갑자기 끝났으면 한 번만 다시 띄우고 보던 파일을 다시 연다
            if (closing || mpvRestarted) return;
            mpvRestarted = true;
            Log.Write("mpv가 끝나서 다시 띄워요.");
            pendingOpen = currentPath;
            currentPath = null;
            mpv.Message -= OnMpvMessage;
            StartEngine();
        }

        void OnSpeedFromEngine(double v)
        {
            if (Math.Abs(bar.Speed - v) > 0.0001) { bar.Speed = v; bar.Invalidate(); }
        }

        void OnFileLoaded()
        {
            firstFrameTraced = false;
            resumeChecked = false;
            App.Trace("file loaded");
        }

        void OnPlaybackRestart()
        {
            if (!firstFrameTraced) { firstFrameTraced = true; App.Trace("first frame"); }
            if (!resumeChecked && currentPath != null)
            {
                resumeChecked = true;
                double p;
                lock (stateGate) p = mPos;
                if (p > 5) mpv.ShowText("이어서 재생해요 (" + App.TimeText(p) + ")  ·  처음부터: Home", 2500);
            }
        }

        void OnOpenFailed()
        {
            string name = currentPath == null ? "" : Path.GetFileName(currentPath);
            currentPath = null;
            marks = new List<double>();
            Text = App.Name;
            SetIdle(true, "열지 못했어요: " + name);
        }

        // 파일이 없을 때는 mpv 영상 창을 숨기고 우리 시작 화면(열기 단추·최근 파일)을 보인다
        void SetIdle(bool on, string message)
        {
            video.Idle = on;
            video.Message = message;
            messageUntil = message != null ? Environment.TickCount + 6000 : 0;
            if (on) video.Recent = ExistingRecent();
            SyncEngineWindow();
            video.Invalidate();
        }

        void SyncEngineWindow()
        {
            IntPtr child = Native.GetWindow(video.Handle, Native.GW_CHILD);
            if (child == IntPtr.Zero) return;
            if (Native.IsWindowEnabled(child)) Native.EnableWindow(child, false);
            bool want = !video.Idle;
            if (Native.IsWindowVisible(child) != want) Native.ShowWindow(child, want ? 8 : 0);   // SW_SHOWNA / SW_HIDE
            FitEngineWindow(child);
        }

        // mpv 영상 창을 영상 칸에 꼭 맞춘다. 배율이 다른 모니터가 섞여 있으면 mpv가 제 창을 영상 칸 밖(예: 왼쪽으로 창 너비만큼)에
        // 만들 때가 있고, 영상 칸 크기가 바뀌기 전까지 그대로라 영상이 반만 보였다 (전체 화면을 오가야 제자리로 왔다)
        void FitEngineWindow(IntPtr child)
        {
            Native.RECT c, p;
            if (!Native.GetWindowRect(child, out c) || !Native.GetWindowRect(video.Handle, out p)) return;
            int w = p.Right - p.Left, h = p.Bottom - p.Top;
            if (c.Left == p.Left && c.Top == p.Top && c.Right - c.Left == w && c.Bottom - c.Top == h) return;
            App.Trace("engine window fit " + (c.Left - p.Left) + "," + (c.Top - p.Top) + " " + (c.Right - c.Left) + "x" + (c.Bottom - c.Top));
            // 다른 프로그램의 창이라 기다리지 않게 ASYNCWINDOWPOS로 보낸다 (NOZORDER | NOACTIVATE | ASYNCWINDOWPOS)
            Native.SetWindowPos(child, IntPtr.Zero, 0, 0, w, h, 0x0004 | 0x0010 | 0x4000);
        }

        // ----- 열기 -----

        public void Open(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { path = Path.GetFullPath(path); } catch { }
            if (!File.Exists(path))
            {
                if (currentPath == null) SetIdle(true, "파일이 없어요: " + Path.GetFileName(path));
                else mpv.ShowText("파일이 없어요: " + Path.GetFileName(path), 3000);
                st.Recent.Remove(path);
                return;
            }
            if (App.HasExt(path, App.SubExts))
            {
                if (currentPath == null) { SetIdle(true, "자막은 영상을 연 뒤에 넣어 주세요"); return; }
                mpv.Command("sub-add", path, "select");
                mpv.ShowText("자막을 넣었어요: " + Path.GetFileName(path), 2000);
                return;
            }
            SavePosition();
            App.Trace("open " + Path.GetFileName(path));
            currentPath = path;
            marks = ReadMarks(path);
            st.LastDir = Path.GetDirectoryName(path);
            st.AddRecent(path);
            MarkSave();
            SetIdle(false, null);
            mpv.Command("loadfile", path, "replace");
            mpv.Set("pause", false);
            Text = Path.GetFileName(path) + " - " + App.Name;
            bar.HasFile = true;
            bar.Position = 0;
            bar.Duration = 0;
            bar.Invalidate();
        }

        void CloseFile()
        {
            if (currentPath == null) return;
            SavePosition();
            mpv.Command("stop");
            currentPath = null;
            marks = new List<double>();
            Text = App.Name;
            bar.HasFile = false;
            bar.Position = 0;
            bar.Duration = 0;
            bar.Invalidate();
            SetIdle(true, null);
            App.Trace("file closed");
        }

        // 보던 자리를 남긴다. 거의 끝까지 봤거나 막 시작했으면 지운다(다음에 처음부터).
        void SavePosition()
        {
            if (currentPath == null) return;
            double p, d;
            lock (stateGate) { p = mPos; d = mDur; }
            if (p < 5 || (d > 0 && p > d - 8)) mpv.Command("delete-watch-later-config");
            else mpv.Command("write-watch-later-config");
        }

        static string Filter(string[] exts)
        {
            StringBuilder f = new StringBuilder();
            foreach (string e in exts) f.Append('*').Append(e).Append(';');
            return f.ToString();
        }

        void OpenDialog()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Filter = "동영상|" + Filter(App.VideoExts) + "|소리|" + Filter(App.AudioExts) + "|자막|" + Filter(App.SubExts) + "|모든 파일|*.*";
                dlg.Title = "동영상 열기";
                if (!string.IsNullOrEmpty(st.LastDir) && Directory.Exists(st.LastDir)) dlg.InitialDirectory = st.LastDir;
                if (dlg.ShowDialog(this) == DialogResult.OK) Open(dlg.FileName);
            }
        }

        void OpenSubtitleDialog()
        {
            if (currentPath == null) return;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Filter = "자막|" + Filter(App.SubExts) + "|모든 파일|*.*";
                dlg.Title = "자막 불러오기";
                dlg.InitialDirectory = Path.GetDirectoryName(currentPath);
                if (dlg.ShowDialog(this) == DialogResult.OK) Open(dlg.FileName);
            }
        }

        // 같은 폴더의 앞·뒤 파일 (강의 이어 보기)
        void OpenSibling(int dir)
        {
            if (currentPath == null) return;
            try
            {
                string folder = Path.GetDirectoryName(currentPath);
                List<string> files = new List<string>();
                foreach (string f in Directory.GetFiles(folder))
                    if (App.HasExt(f, App.VideoExts) || App.HasExt(f, App.AudioExts)) files.Add(f);
                files.Sort(Native.StrCmpLogicalW);
                int i = files.FindIndex(delegate(string f) { return string.Equals(f, currentPath, StringComparison.OrdinalIgnoreCase); });
                int j = i + dir;
                if (i < 0 || j < 0 || j >= files.Count)
                {
                    mpv.ShowText(dir > 0 ? "다음 파일이 없어요" : "앞 파일이 없어요", 1500);
                    return;
                }
                Open(files[j]);
            }
            catch (Exception ex) { Log.Write("앞뒤 파일 찾기 실패: " + ex.Message); }
        }

        // ----- 배속 -----

        void SetSpeed(double v)
        {
            v = Math.Round(Math.Max(App.MinSpeed, Math.Min(App.MaxSpeed, v)), 2);
            mpv.Set("speed", v);
            st.Speed = v;
            if (Math.Abs(v - 1.0) > 0.001) st.LastSpeed = v;
            bar.Speed = v;
            bar.Invalidate();
            mpv.ShowExpanded("${osd-ass-cc/0}{\\fs56\\b1}" + App.SpeedText(v) + "{\\fs30\\b0}  배속", 900);
            MarkSave();
        }

        // 0.1 칸에 맞춰 한 칸 올리거나 내린다 (1.25에서 올리면 1.3)
        void StepSpeed(int dir)
        {
            double cur = st.Speed;
            double v = dir > 0 ? Math.Floor(cur * 10 + 1e-6) / 10 + 0.1 : Math.Ceiling(cur * 10 - 1e-6) / 10 - 0.1;
            SetSpeed(v);
        }

        // 1.0배와 직전 배속을 오간다
        void ToggleSpeed()
        {
            if (Math.Abs(st.Speed - 1.0) > 0.001) { st.LastSpeed = st.Speed; SetSpeed(1.0); }
            else SetSpeed(Math.Abs(st.LastSpeed - 1.0) > 0.001 ? st.LastSpeed : 1.5);
        }

        const string EditHint = "0.25 ~ 4  ·  Enter 적용  ·  Esc 취소";

        // 배속 입력 중 알약 위 풍선: 안내, 틀렸으면 같은 자리에 빨간 안내
        void ShowEditHint(string warn)
        {
            Rectangle r = bar.SpeedBoxScreenRect;
            ShowTip(warn ?? EditHint, r.Left + r.Width / 2, bar.RectangleToScreen(bar.ClientRectangle).Top - App.S(6), warn != null);
        }

        void BeginSpeedEdit(string initial)
        {
            if (fullscreen && !bar.Visible) bar.Visible = true;
            HideTip();
            bar.BeginEdit(initial);
            ShowEditHint(null);
            App.Trace("speed edit " + bar.EditorHandle.ToInt64().ToString(CultureInfo.InvariantCulture));
        }

        // 입력한 배속: 0.05 단위로 맞춘다. 틀리면 false (입력 칸이 그대로 남는다)
        bool OnSpeedTyped(string text)
        {
            double v = App.ParseSpeed(text);
            if (double.IsNaN(v))
            {
                ShowEditHint("0.25 ~ 4 사이 숫자로 적어 주세요 (예: 1.85)");
                App.Trace("speed typed bad");
                return false;
            }
            v = Math.Max(App.MinSpeed, Math.Min(App.MaxSpeed, Math.Round(v * 20) / 20));
            HideTip();
            SetSpeed(v);
            App.Trace("speed typed " + v.ToString("0.##", CultureInfo.InvariantCulture));
            return true;
        }

        // ----- 소리 -----

        void SetVolume(int v, bool osd)
        {
            v = Math.Max(0, Math.Min(100, v));
            mpv.Set("volume", v);
            if (st.Mute && v > 0) { st.Mute = false; mpv.Set("mute", false); bar.Muted = false; }
            st.Volume = v;
            bar.Volume = v;
            bar.Invalidate();
            if (osd) mpv.ShowText("소리 " + v, 700);
            MarkSave();
        }

        void ChangeVolume(int delta) { SetVolume(st.Volume + delta, true); }

        void ToggleMute()
        {
            st.Mute = !st.Mute;
            mpv.Set("mute", st.Mute);
            bar.Muted = st.Mute;
            bar.Invalidate();
            mpv.ShowText(st.Mute ? "소리 끔" : "소리 " + st.Volume, 700);
            MarkSave();
        }

        // ----- 재생 -----

        void TogglePause()
        {
            if (currentPath == null) { OpenDialog(); return; }
            bool eof;
            lock (stateGate) eof = mEof || (mDur > 0 && mPos >= mDur - 0.3);
            if (eof && mPaused) mpv.Command("seek", 0, "absolute");
            mpv.Command("cycle", "pause");
        }

        void Seek(double sec)
        {
            if (currentPath == null) return;
            mpv.Command("seek", sec, "relative+exact");
            if (fullscreen && !bar.Visible)
                mpv.ShowExpanded("${time-pos} / ${duration}", 800);
        }

        // ----- 전체 화면 -----

        void ToggleFullscreen()
        {
            SuspendLayout();
            HideTip();
            if (!fullscreen)
            {
                normalState = WindowState;
                if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
                normalBounds = Bounds;
                FormBorderStyle = FormBorderStyle.None;
                menu.Visible = false;
                Bounds = Screen.FromControl(this).Bounds;
                fullscreen = true;
            }
            else
            {
                fullscreen = false;
                FormBorderStyle = FormBorderStyle.Sizable;
                menu.Visible = true;
                Bounds = normalBounds;
                WindowState = normalState;
                TopMost = st.OnTop;
                bar.Visible = true;
                ShowCursorAgain();
            }
            bar.Fullscreen = fullscreen;
            lastMoveTick = Environment.TickCount;
            ResumeLayout();
            bar.Invalidate();
        }

        void ShowCursorAgain()
        {
            if (cursorHidden) { Cursor.Show(); cursorHidden = false; mpv.Set("cursor-autohide", "no"); }
        }

        // 창 크기를 영상 크기에 맞춘다 (화면의 90%를 넘지 않게)
        void FitToVideo()
        {
            int vw, vh;
            lock (stateGate) { vw = mVideoW; vh = mVideoH; }
            if (currentPath == null || vw <= 0 || vh <= 0 || fullscreen) return;
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int chromeW = Width - video.Width, chromeH = Height - video.Height;
            double k = Math.Min(1.0, Math.Min((wa.Width * 0.9 - chromeW) / vw, (wa.Height * 0.9 - chromeH) / vh));
            int w = Math.Max(MinimumSize.Width, (int)(vw * k) + chromeW), h = Math.Max(MinimumSize.Height, (int)(vh * k) + chromeH);
            Bounds = FitOnScreen(new Rectangle(Left + (Width - w) / 2, Top + (Height - h) / 2, w, h));
            MarkSave();
        }

        // ----- 마우스 -----

        void VideoMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { ShowContextMenu(video, e.Location); return; }
            if (e.Button != MouseButtons.Left || video.Idle) return;
            long now = Environment.TickCount;
            bool dbl = now - lastClickTick < SystemInformation.DoubleClickTime;
            lastClickTick = dbl ? 0 : now;
            if (dbl)
            {
                if (currentPath != null) mpv.Command("cycle", "pause");   // 첫 클릭의 일시정지를 되돌린다
                ToggleFullscreen();
                return;
            }
            TogglePause();
        }

        void BarPartDown(BarPart part, MouseEventArgs e)
        {
            HideTip();
            tipTimer.Stop();
            if (e.Button == MouseButtons.Right && ControlBar.IsSpeedPart(part))
            {
                bar.EndEdit();
                SetSpeed(1.0);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            switch (part)
            {
                case BarPart.Play: TogglePause(); break;
                case BarPart.Time: st.ShowRemaining = bar.ShowRemaining = !bar.ShowRemaining; bar.Invalidate(); MarkSave(); break;
                case BarPart.Speed: if (!bar.Editing) BeginSpeedEdit(null); break;
                case BarPart.SpeedMenu: bar.EndEdit(); ShowSpeedMenu(); break;
                case BarPart.SpeedDown: bar.EndEdit(); StepSpeed(-1); break;
                case BarPart.SpeedUp: bar.EndEdit(); StepSpeed(1); break;
                case BarPart.Mute: ToggleMute(); break;
                case BarPart.Fullscreen: ToggleFullscreen(); break;
            }
        }

        // ----- 풍선 -----

        TipWindow Tip
        {
            get
            {
                if (tip == null) { tip = new TipWindow(); IntPtr h = tip.Handle; App.Trace("tip handle " + h.ToInt64().ToString(CultureInfo.InvariantCulture)); }
                return tip;
            }
        }

        void ShowTip(string text, int centerX, int bottomY, bool warn)
        {
            Tip.ShowAt(text, centerX, bottomY, warn);
            tipWarn = warn;
            tipUntil = warn ? Environment.TickCount + 3500 : 0;
        }

        void HideTip()
        {
            tipTimer.Stop();
            if (tip != null) tip.HideTip();
        }

        string TipText(BarPart p)
        {
            switch (p)
            {
                case BarPart.Play: return currentPath == null ? "파일 열기 (Ctrl+O)" : bar.Paused ? "재생 (Space)" : "일시정지 (Space)";
                case BarPart.Time: return bar.ShowRemaining ? "누르면 지난 시간" : "누르면 남은 시간";
                case BarPart.Speed: return "눌러서 배속 입력 (숫자 키)";
                case BarPart.SpeedMenu: return "자주 쓰는 배속";
                case BarPart.SpeedDown: return "0.1배 느리게 (X)";
                case BarPart.SpeedUp: return "0.1배 빠르게 (C)";
                case BarPart.Mute: return bar.Muted ? "소리 켜기 (M)" : "소리 끄기 (M)";
                case BarPart.Volume: return "소리 " + (bar.Muted ? 0 : bar.Volume) + " (↑ ↓)";
                case BarPart.Fullscreen: return fullscreen ? "전체 화면 끝내기 (Esc)" : "전체 화면 (Enter)";
            }
            return null;
        }

        void OnBarHover(BarPart part, Rectangle screenRect)
        {
            tipTimer.Stop();
            if (bar.Editing) return;   // 입력 중에는 입력 안내 풍선을 그대로 둔다
            tipPart = part;
            tipRect = screenRect;
            if (tip != null && tip.Showing && part != BarPart.Seek) tip.HideTip();
            if (TipText(part) != null && !(bar.Editing && ControlBar.IsSpeedPart(part))) tipTimer.Start();
        }

        void ShowPartTip()
        {
            string t = TipText(tipPart);
            if (t == null || tipRect.IsEmpty || bar.Dragging || !bar.Visible || bar.Editing) return;
            if (!bar.RectangleToScreen(bar.ClientRectangle).Contains(Cursor.Position)) return;
            ShowTip(t, tipRect.Left + tipRect.Width / 2, bar.RectangleToScreen(bar.ClientRectangle).Top - App.S(6), false);
        }

        void OnSeekHover(bool on, Point p, double sec)
        {
            if (bar.Editing) return;
            if (!on) { if (tipPart == BarPart.Seek || tipPart == BarPart.None) HideTip(); return; }
            tipTimer.Stop();
            tipPart = BarPart.Seek;
            ShowTip(App.TimeText(sec), p.X, p.Y, false);
        }

        // ----- 메뉴 -----

        void CreateMenuBar()
        {
            menu.Renderer = DarkRenderer.Instance;
            menu.BackColor = App.MenuBack;
            menu.ForeColor = App.Ink;
            menu.Font = App.UiFont;
            menu.GripStyle = ToolStripGripStyle.Hidden;
            menu.Padding = new Padding(App.S(6), App.S(2), 0, App.S(3));
            menu.Dock = DockStyle.Top;
            menu.ShowItemToolTips = true;
            mFile = TopItem("파일(&F)");
            mPlay = TopItem("재생(&P)");
            mAudio = TopItem("소리·자막(&A)");
            mView = TopItem("보기(&V)");
            mHelp = TopItem("도움말(&H)");
            menu.MenuActivate += delegate { menuActive = true; HideTip(); };
            menu.MenuDeactivate += delegate { menuActive = false; };
        }

        ToolStripMenuItem TopItem(string text)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            mi.ForeColor = App.Ink;
            mi.Padding = new Padding(App.S(6), App.S(1), App.S(6), App.S(1));
            menu.Items.Add(mi);
            return mi;
        }

        void RegisterCommands()
        {
            cmds["file.open"] = OpenDialog;
            cmds["file.subtitle"] = OpenSubtitleDialog;
            cmds["file.prev"] = delegate { OpenSibling(-1); };
            cmds["file.next"] = delegate { OpenSibling(1); };
            cmds["file.close"] = CloseFile;
            cmds["file.recent-clear"] = delegate { st.Recent.Clear(); MarkSave(); if (video.Idle) SetIdle(true, null); };
            cmds["app.exit"] = Close;
            cmds["play.toggle"] = TogglePause;
            cmds["play.back5"] = delegate { Seek(-5); };
            cmds["play.fwd5"] = delegate { Seek(5); };
            cmds["play.back30"] = delegate { Seek(-30); };
            cmds["play.fwd30"] = delegate { Seek(30); };
            cmds["play.frame-prev"] = delegate { if (currentPath != null) mpv.Command("frame-back-step"); };
            cmds["play.frame-next"] = delegate { if (currentPath != null) mpv.Command("frame-step"); };
            cmds["play.home"] = delegate { if (currentPath != null) mpv.Command("seek", 0, "absolute"); };
            cmds["mark.toggle"] = ToggleMark;
            cmds["mark.clear"] = ClearMarks;
            cmds["ai.code"] = AiConnectCode;
            cmds["ai.desktop"] = AiConnectDesktop;
            cmds["ai.disconnect"] = AiDisconnect;
            cmds["speed.up"] = delegate { StepSpeed(1); };
            cmds["speed.down"] = delegate { StepSpeed(-1); };
            cmds["speed.toggle"] = ToggleSpeed;
            cmds["speed.input"] = delegate { BeginSpeedEdit(null); };
            cmds["audio.mute"] = ToggleMute;
            cmds["audio.up"] = delegate { ChangeVolume(5); };
            cmds["audio.down"] = delegate { ChangeVolume(-5); };
            cmds["sub.toggle"] = ToggleSubs;
            cmds["view.fullscreen"] = ToggleFullscreen;
            cmds["view.ontop"] = ToggleOnTop;
            cmds["view.fit"] = FitToVideo;
            cmds["view.autohide"] = ToggleAutoHide;
            cmds["help.keys"] = ShowKeys;
            cmds["help.about"] = ShowAbout;
        }

        // 메뉴·시험(tools\smoke.ps1)이 같은 이름으로 부른다
        public void Run(string name)
        {
            App.Trace("cmd " + name);
            Action a;
            if (name.StartsWith("speed.set:")) { double v; if (double.TryParse(name.Substring(10), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) SetSpeed(v); return; }
            if (name.StartsWith("speed.type:")) { OnSpeedTyped(name.Substring(11)); return; }
            if (name.StartsWith("recent:")) { int i; if (int.TryParse(name.Substring(7), out i) && i >= 0 && i < st.Recent.Count) Open(st.Recent[i]); return; }
            if (name.StartsWith("test.") && Single.Tag.Length > 0) { RunTest(name.Substring(5)); return; }
            if (cmds.TryGetValue(name, out a)) a();
            else Log.Write("모르는 명령: " + name);
        }

        // 시험·화면 확인용 (tools\smoke.ps1, WEPLAY_INSTANCE가 있을 때만): 메뉴를 열어 두거나 풍선을 띄운다
        void RunTest(string what)
        {
            BuildMenus();
            string[] a = what.Split(':');
            switch (a[0])
            {
                case "menu":
                    {
                        ToolStripMenuItem top = (ToolStripMenuItem)menu.Items[int.Parse(a[1])];
                        top.ShowDropDown();
                        if (a.Length > 2) ((ToolStripMenuItem)top.DropDownItems[int.Parse(a[2])]).ShowDropDown();
                        break;
                    }
                case "speedmenu": ShowSpeedMenu(); break;
                case "ctx": ShowContextMenu(video, new Point(video.Width / 2, video.Height / 3)); break;
                case "close": foreach (ToolStripItem it in menu.Items) ((ToolStripMenuItem)it).HideDropDown(); speedMenu.Close(); ctxMenu.Close(); HideTip(); break;
                case "tip":
                    {
                        BarPart p = (BarPart)Enum.Parse(typeof(BarPart), a[1]);
                        tipPart = p;
                        tipRect = bar.PartScreenRect(p);
                        string t = TipText(p);
                        if (t != null) ShowTip(t, tipRect.Left + tipRect.Width / 2, bar.RectangleToScreen(bar.ClientRectangle).Top - App.S(6), false);
                        break;
                    }
                case "seektip": { Rectangle r = bar.RectangleToScreen(bar.ClientRectangle); ShowTip(App.TimeText(double.Parse(a[1], CultureInfo.InvariantCulture)), r.Left + r.Width / 3, r.Top + App.S(4), false); break; }
                case "menu-names":
                    {
                        List<string> names = new List<string>();
                        int count = 0;
                        foreach (ToolStripItem it in menu.Items)
                        {
                            names.Add(it.Text.Replace("&", ""));
                            foreach (ToolStripItem sub in ((ToolStripMenuItem)it).DropDownItems) if (sub is ToolStripMenuItem) count++;
                        }
                        App.Trace("menu names " + string.Join("|", names.ToArray()) + " items " + count);
                        break;
                    }
                case "edit": bar.TestEdit(a[1], a.Length > 2 ? a[2] : ""); break;
                case "idle": forceIdle = a.Length < 2 || a[1] != "off"; break;   // 마우스가 가만있는 것처럼 (조작 줄 숨기기 시험)
                case "bar-pos": App.Trace("bar pos " + (bar.Duration > 0 ? Math.Round(bar.Position / bar.Duration * 100) : -1).ToString(CultureInfo.InvariantCulture)); break;   // 막대가 찬 정도(%)
                case "bar-visible": App.Trace("bar visible " + (bar.Visible ? "yes" : "no")); break;
                case "keys": BeginInvoke(new Action(ShowKeys)); break;
                case "about": BeginInvoke(new Action(ShowAbout)); break;
                case "dialog-close": foreach (Form f in Application.OpenForms) if (f is DarkDialog) { f.Close(); break; } break;
            }
        }

        ToolStripMenuItem Item(ToolStripItemCollection to, string text, string keys, string cmd, bool needFile)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            mi.ShortcutKeyDisplayString = keys;
            mi.Padding = new Padding(0, App.S(2), 0, App.S(2));
            if (cmd != null) mi.Click += delegate { Run(cmd); };
            if (needFile) fileItems.Add(mi);
            to.Add(mi);
            return mi;
        }

        static void Sep(ToolStripItemCollection to) { to.Add(new ToolStripSeparator()); }

        // 열 때마다 다시 만드는 메뉴: 지난 항목은 버린다
        static void ClearItems(ToolStripItemCollection items)
        {
            List<ToolStripItem> old = new List<ToolStripItem>();
            foreach (ToolStripItem it in items) old.Add(it);
            items.Clear();
            foreach (ToolStripItem it in old) it.Dispose();
        }

        ToolStripMenuItem SubMenu(ToolStripItemCollection to, string text, bool needFile)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            mi.Padding = new Padding(0, App.S(2), 0, App.S(2));
            StyleDrop(mi.DropDown);
            if (needFile) fileItems.Add(mi);
            to.Add(mi);
            return mi;
        }

        static void StyleDrop(ToolStripDropDown d)
        {
            d.Renderer = DarkRenderer.Instance;
            d.Font = App.UiFont;
            d.BackColor = App.DropBack;
            d.ForeColor = App.Ink;
            d.Padding = new Padding(0, App.S(4), 0, App.S(4));
            d.MinimumSize = new Size(App.S(230), 0);
        }

        ToolStripMenuItem muteItem, subItem, onTopItem, autoHideItem, recentMenu, markMenu;
        readonly List<ToolStripMenuItem> speedPresetItems = new List<ToolStripMenuItem>();
        readonly List<ToolStripMenuItem> audioTrackMenus = new List<ToolStripMenuItem>(), subTrackMenus = new List<ToolStripMenuItem>();

        void BuildMenus()
        {
            if (menusBuilt) return;
            menusBuilt = true;
            foreach (ToolStripMenuItem top in new[] { mFile, mPlay, mAudio, mView, mHelp })
            {
                StyleDrop(top.DropDown);
                top.DropDownOpening += delegate { UpdateMenuStates(); };
            }

            ToolStripItemCollection f = mFile.DropDownItems;
            Item(f, "열기…", "Ctrl+O", "file.open", false);
            recentMenu = SubMenu(f, "최근 파일", false);
            recentMenu.DropDownItems.Add(new ToolStripMenuItem("(없어요)"));
            recentMenu.DropDownOpening += delegate { FillRecent(); };
            Item(f, "자막 불러오기…", "", "file.subtitle", true);
            Sep(f);
            Item(f, "앞 파일", "PgUp", "file.prev", true);
            Item(f, "다음 파일", "PgDn", "file.next", true);
            Sep(f);
            Item(f, "닫기", "Ctrl+W", "file.close", true);
            Item(f, "끝내기", "Alt+F4", "app.exit", false);

            ToolStripItemCollection p = mPlay.DropDownItems;
            Item(p, "재생 / 일시정지", "Space", "play.toggle", true);
            Sep(p);
            Item(p, "5초 뒤로", "←", "play.back5", true);
            Item(p, "5초 앞으로", "→", "play.fwd5", true);
            Item(p, "30초 뒤로", "Ctrl+←", "play.back30", true);
            Item(p, "30초 앞으로", "Ctrl+→", "play.fwd30", true);
            Item(p, "한 장면 뒤로", "쉼표(,)", "play.frame-prev", true);
            Item(p, "한 장면 앞으로", "마침표(.)", "play.frame-next", true);
            Item(p, "처음부터", "Home", "play.home", true);
            Sep(p);
            markMenu = SubMenu(p, "표시한 곳", true);
            markMenu.DropDownItems.Add(new ToolStripMenuItem("(없어요)"));
            markMenu.DropDownOpening += delegate { FillMarks(); };
            Sep(p);
            ToolStripMenuItem sp = SubMenu(p, "배속", false);
            FillSpeedItems(sp.DropDownItems);

            ToolStripItemCollection a = mAudio.DropDownItems;
            muteItem = Item(a, "소리 끄기", "M", "audio.mute", false);
            Item(a, "소리 크게", "↑", "audio.up", false);
            Item(a, "소리 작게", "↓", "audio.down", false);
            audioTrackMenus.Add(SubMenu(a, "소리 트랙", true));
            Sep(a);
            subItem = Item(a, "자막 보이기", "S", "sub.toggle", true);
            subTrackMenus.Add(SubMenu(a, "자막 트랙", true));
            Item(a, "자막 불러오기…", "", "file.subtitle", true);

            ToolStripItemCollection v = mView.DropDownItems;
            Item(v, "전체 화면", "Enter", "view.fullscreen", false);
            onTopItem = Item(v, "항상 위", "T", "view.ontop", false);
            autoHideItem = Item(v, "전체 화면에서 조작 줄 자동 숨기기", "H", "view.autohide", false);
            Item(v, "창 크기를 영상에 맞추기", "", "view.fit", true);

            ToolStripItemCollection h = mHelp.DropDownItems;
            Item(h, "단축키", "F1", "help.keys", false);
            Sep(h);
            FillAiMenu(SubMenu(h, "AI 연결", false).DropDownItems);
            Sep(h);
            Item(h, "weplay 정보", "", "help.about", false);

            // 배속 칸의 ▾ (자주 쓰는 배속)
            StyleDrop(speedMenu);
            speedMenu.MinimumSize = new Size(App.S(150), 0);
            foreach (double sv in new[] { 4.0, 3.0, 2.5, 2.0, 1.75, 1.5, 1.25, 1.0, 0.75, 0.5 }) speedPresetItems.Add(PresetItem(speedMenu.Items, sv));
            Sep(speedMenu.Items);
            Item(speedMenu.Items, "직접 입력…", "0~9", "speed.input", false);
            speedMenu.Opening += delegate { UpdateMenuStates(); };

            // 영상 위 오른쪽 클릭
            StyleDrop(ctxMenu);
            ToolStripItemCollection c = ctxMenu.Items;
            Item(c, "열기…", "Ctrl+O", "file.open", false);
            Item(c, "재생 / 일시정지", "Space", "play.toggle", true);
            ToolStripMenuItem csp = SubMenu(c, "배속", false);
            FillSpeedItems(csp.DropDownItems);
            audioTrackMenus.Add(SubMenu(c, "소리 트랙", true));
            subTrackMenus.Add(SubMenu(c, "자막 트랙", true));
            Sep(c);
            Item(c, "전체 화면", "Enter", "view.fullscreen", false);
            ToolStripMenuItem ctxTop = Item(c, "항상 위", "T", "view.ontop", false);
            Sep(c);
            Item(c, "닫기", "Ctrl+W", "file.close", true);
            Item(c, "단축키", "F1", "help.keys", false);
            FillAiMenu(SubMenu(c, "AI 연결", false).DropDownItems);
            ctxMenu.Opening += delegate { UpdateMenuStates(); ctxTop.Checked = st.OnTop; };

            foreach (ToolStripMenuItem t in audioTrackMenus) { ToolStripMenuItem tt = t; tt.DropDownItems.Add(new ToolStripMenuItem("(없어요)")); tt.DropDownOpening += delegate { FillTracks(tt, "audio"); }; }
            foreach (ToolStripMenuItem t in subTrackMenus) { ToolStripMenuItem tt = t; tt.DropDownItems.Add(new ToolStripMenuItem("(없어요)")); tt.DropDownOpening += delegate { FillTracks(tt, "sub"); }; }
            App.Trace("menus built");
        }

        void FillSpeedItems(ToolStripItemCollection to)
        {
            Item(to, "0.1배 빠르게", "C", "speed.up", false);
            Item(to, "0.1배 느리게", "X", "speed.down", false);
            Item(to, "1배와 직전 배속 오가기", "Z", "speed.toggle", false);
            Item(to, "직접 입력…", "0~9", "speed.input", false);
            Sep(to);
            foreach (double v in App.SpeedPresets) speedPresetItems.Add(PresetItem(to, v));
        }

        ToolStripMenuItem PresetItem(ToolStripItemCollection to, double v)
        {
            ToolStripMenuItem mi = Item(to, App.SpeedText(v), "", "speed.set:" + v.ToString("0.##", CultureInfo.InvariantCulture), false);
            mi.Tag = v;
            if (Math.Abs(v - 1.0) < 0.001) mi.Font = App.BoldFont;
            return mi;
        }

        void UpdateMenuStates()
        {
            bool has = currentPath != null;
            foreach (ToolStripItem it in fileItems) it.Enabled = has;
            foreach (ToolStripMenuItem mi in speedPresetItems) mi.Checked = Math.Abs((double)mi.Tag - st.Speed) < 0.001;
            bool subVis;
            lock (stateGate) subVis = mSubVisible;
            if (muteItem != null) muteItem.Checked = st.Mute;
            if (subItem != null) subItem.Checked = has && subVis;
            if (onTopItem != null) onTopItem.Checked = st.OnTop;
            if (autoHideItem != null) autoHideItem.Checked = st.AutoHideBar;
        }

        // ----- 표시한 곳 (B): 보다가 고칠 곳을 표시해 두면 AI(list_marks)가 한꺼번에 읽어 간다 -----

        static string MarksFile(string path)
        {
            using (System.Security.Cryptography.SHA1 sha = System.Security.Cryptography.SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToLowerInvariant()));
                return Path.Combine(Path.Combine(App.DataDir, "marks"), BitConverter.ToString(h).Replace("-", "").ToLowerInvariant() + ".txt");
            }
        }

        public static List<double> ReadMarks(string path)
        {
            List<double> r = new List<double>();
            try
            {
                string f = MarksFile(path);
                if (!File.Exists(f)) return r;
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    double d;
                    if (!line.StartsWith("path=") && double.TryParse(line.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0) r.Add(d);
                }
                r.Sort();
            }
            catch (Exception ex) { Log.Write("표시 읽기 실패: " + ex.Message); }
            return r;
        }

        void SaveMarks()
        {
            if (currentPath == null) return;
            try
            {
                string f = MarksFile(currentPath);
                if (marks.Count == 0) { if (File.Exists(f)) File.Delete(f); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(f));
                StringBuilder sb = new StringBuilder("path=" + currentPath + "\n");
                foreach (double m in marks) sb.Append(m.ToString("0.###", CultureInfo.InvariantCulture)).Append('\n');
                File.WriteAllText(f, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Write("표시 저장 실패: " + ex.Message); }
        }

        // 지금 자리에 표시를 넣는다. 1초 안에 이미 표시가 있으면 그것을 뺀다.
        void ToggleMark()
        {
            if (currentPath == null) return;
            double p;
            lock (stateGate) p = mPos;
            p = Math.Round(Math.Max(0, p), 1);
            int near = marks.FindIndex(delegate(double m) { return Math.Abs(m - p) < 1.0; });
            if (near >= 0)
            {
                double gone = marks[near];
                marks.RemoveAt(near);
                mpv.ShowText("표시를 뺐어요 (" + Ai.Tenths(gone) + ")", 1200);
            }
            else
            {
                marks.Add(p);
                marks.Sort();
                mpv.ShowText("표시했어요 (" + Ai.Tenths(p) + ")  ·  모두 보기: 재생 > 표시한 곳", 1800);
            }
            SaveMarks();
        }

        void ClearMarks()
        {
            if (currentPath == null || marks.Count == 0) return;
            marks.Clear();
            SaveMarks();
            mpv.ShowText("표시를 모두 지웠어요", 1200);
        }

        void FillMarks()
        {
            ToolStripItemCollection items = markMenu.DropDownItems;
            ClearItems(items);
            foreach (double m in marks)
            {
                double mm = m;
                ToolStripMenuItem mi = new ToolStripMenuItem(Ai.Tenths(m));
                mi.Padding = new Padding(0, App.S(2), 0, App.S(2));
                mi.Click += delegate { if (currentPath != null) mpv.Command("seek", mm, "absolute+exact"); };
                items.Add(mi);
            }
            if (marks.Count == 0) { ToolStripMenuItem none = new ToolStripMenuItem("표시한 곳이 없어요"); none.Enabled = false; items.Add(none); }
            Sep(items);
            Item(items, "지금 자리 표시 넣기 / 빼기", "B", "mark.toggle", false);
            Item(items, "표시 모두 지우기", "", "mark.clear", false).Enabled = marks.Count > 0;
        }

        void FillRecent()
        {
            ToolStripItemCollection items = recentMenu.DropDownItems;
            ClearItems(items);
            int n = 0;
            foreach (string path in st.Recent)
            {
                string pth = path;
                ToolStripMenuItem mi = new ToolStripMenuItem((n < 9 ? "&" + (n + 1) + "  " : "    ") + Path.GetFileName(path).Replace("&", "&&"));
                mi.ToolTipText = path;
                mi.Padding = new Padding(0, App.S(2), 0, App.S(2));
                mi.Enabled = File.Exists(path);
                mi.Click += delegate { Open(pth); };
                items.Add(mi);
                n++;
            }
            if (n == 0) { ToolStripMenuItem none = new ToolStripMenuItem("최근에 본 파일이 없어요"); none.Enabled = false; items.Add(none); return; }
            Sep(items);
            Item(items, "목록 지우기", "", "file.recent-clear", false);
        }

        void FillTracks(ToolStripMenuItem parent, string type)
        {
            List<Track> list;
            lock (stateGate) list = tracks;
            ToolStripItemCollection items = parent.DropDownItems;
            ClearItems(items);
            int n = 0;
            bool anySelected = false;
            foreach (Track t in list)
            {
                if (t.Type != type) continue;
                n++;
                Track tt = t;
                ToolStripMenuItem mi = new ToolStripMenuItem(t.Label(n));
                mi.Padding = new Padding(0, App.S(2), 0, App.S(2));
                mi.Checked = t.Selected;
                if (t.Selected) anySelected = true;
                mi.Click += delegate { mpv.Set(type == "sub" ? "sid" : "aid", tt.Id); };
                items.Add(mi);
            }
            if (type == "sub")
            {
                if (n > 0) Sep(items);
                ToolStripMenuItem off = new ToolStripMenuItem("자막 끄기");
                off.Padding = new Padding(0, App.S(2), 0, App.S(2));
                off.Checked = n > 0 && !anySelected;
                off.Enabled = n > 0;
                off.Click += delegate { mpv.Set("sid", "no"); };
                items.Add(off);
                Item(items, "자막 불러오기…", "", "file.subtitle", false).Enabled = currentPath != null;
            }
            else if (n == 0) { ToolStripMenuItem none = new ToolStripMenuItem("소리 트랙이 없어요"); none.Enabled = false; items.Add(none); }
        }

        void ShowSpeedMenu()
        {
            BuildMenus();
            Rectangle r = bar.SpeedBoxScreenRect;
            Size sz = speedMenu.GetPreferredSize(Size.Empty);
            speedMenu.Show(new Point(r.Left + (r.Width - sz.Width) / 2, r.Top - sz.Height - App.S(4)));
        }

        void ShowContextMenu(Control c, Point p)
        {
            BuildMenus();
            HideTip();
            ctxMenu.Show(c, p);
        }

        void ToggleSubs()
        {
            if (currentPath == null) return;
            mpv.Command("cycle", "sub-visibility");
            mpv.ShowExpanded("자막 ${?sub-visibility==yes:보이기}${?sub-visibility==no:숨기기}", 900);
        }

        void ToggleAutoHide()
        {
            st.AutoHideBar = !st.AutoHideBar;
            if (!st.AutoHideBar && fullscreen) bar.Visible = true;
            lastMoveTick = Environment.TickCount;
            mpv.ShowText(st.AutoHideBar ? "전체 화면에서 조작 줄 자동 숨기기: 켬" : "전체 화면에서 조작 줄 자동 숨기기: 끔", 1200);
            App.Trace("autohide " + (st.AutoHideBar ? "on" : "off"));
            MarkSave();
        }

        void ToggleOnTop()
        {
            st.OnTop = !st.OnTop;
            if (!fullscreen) TopMost = st.OnTop;
            mpv.ShowText(st.OnTop ? "항상 위: 켬" : "항상 위: 끔", 900);
            MarkSave();
        }

        void ShowKeys()
        {
            HideTip();
            using (KeysDialog d = new KeysDialog()) { d.TopMost = TopMost; d.ShowDialog(this); }
        }

        void ShowAbout()
        {
            HideTip();
            string v;
            lock (stateGate) v = mpvVersion;
            using (AboutDialog d = new AboutDialog(v)) { d.TopMost = TopMost; d.ShowDialog(this); }
        }

        // ----- 키보드 (어디에 포커스가 있든 여기서 받는다) -----

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // 배속 입력 칸·메뉴가 키를 쓰는 동안은 건드리지 않는다
            if (bar.Editing || menuActive) return base.ProcessCmdKey(ref msg, keyData);
            Keys k = keyData & Keys.KeyCode;
            bool ctrl = (keyData & Keys.Control) != 0, shift = (keyData & Keys.Shift) != 0, alt = (keyData & Keys.Alt) != 0;
            if (alt) return base.ProcessCmdKey(ref msg, keyData);
            if (ctrl)
            {
                switch (k)
                {
                    case Keys.O: OpenDialog(); return true;
                    case Keys.W: CloseFile(); return true;
                    case Keys.Left: Seek(-30); return true;
                    case Keys.Right: Seek(30); return true;
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }
            if (!shift && ((k >= Keys.D0 && k <= Keys.D9) || (k >= Keys.NumPad0 && k <= Keys.NumPad9)))
            {
                int d = k >= Keys.NumPad0 ? k - Keys.NumPad0 : k - Keys.D0;
                BeginSpeedEdit(d.ToString(CultureInfo.InvariantCulture));
                return true;
            }
            switch (k)
            {
                case Keys.Space: case Keys.K: TogglePause(); return true;
                case Keys.Left: Seek(shift ? -1 : -5); return true;
                case Keys.Right: Seek(shift ? 1 : 5); return true;
                case Keys.Up: ChangeVolume(5); return true;
                case Keys.Down: ChangeVolume(-5); return true;
                case Keys.M: ToggleMute(); return true;
                case Keys.C: case Keys.OemCloseBrackets: case Keys.Add: StepSpeed(1); return true;
                case Keys.X: case Keys.OemOpenBrackets: case Keys.Subtract: StepSpeed(-1); return true;
                case Keys.Z: case Keys.Back: ToggleSpeed(); return true;
                case Keys.Enter: case Keys.F: ToggleFullscreen(); return true;
                case Keys.Escape: if (fullscreen) ToggleFullscreen(); return true;
                case Keys.Home: Run("play.home"); return true;
                case Keys.PageDown: OpenSibling(1); return true;
                case Keys.PageUp: OpenSibling(-1); return true;
                case Keys.OemPeriod: Run("play.frame-next"); return true;
                case Keys.Oemcomma: Run("play.frame-prev"); return true;
                case Keys.S: ToggleSubs(); return true;
                case Keys.T: ToggleOnTop(); return true;
                case Keys.H: ToggleAutoHide(); return true;
                case Keys.B: ToggleMark(); return true;
                case Keys.F1: ShowKeys(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ----- 끌어 놓기 -----

        protected override void OnDragEnter(DragEventArgs e)
        {
            bool files = e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effect = files ? DragDropEffects.Copy : DragDropEffects.None;
            if (files && video.Idle && !video.DropHover) { video.DropHover = true; video.Invalidate(); }
        }

        protected override void OnDragLeave(EventArgs e)
        {
            if (video.DropHover) { video.DropHover = false; video.Invalidate(); }
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            if (video.DropHover) { video.DropHover = false; video.Invalidate(); }
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            string sub = null, media = null;
            foreach (string f in files)
            {
                if (App.HasExt(f, App.SubExts)) { if (sub == null) sub = f; }
                else if (media == null) media = f;
            }
            if (media != null) Open(media);
            if (sub != null) Open(sub);
            Activate();
        }

        // ----- 두 번째 실행에서 넘어온 파일 (시험용 명령은 \u0001로 시작) -----

        public void OpenFromOtherInstance(string path)
        {
            if (path != null && path.StartsWith("\u0001"))
            {
                if (Single.Tag.Length > 0) Run(path.Substring(1));
                return;
            }
            if (WindowState == FormWindowState.Minimized) WindowState = st.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
            Activate();
            Native.SetForegroundWindow(Handle);
            if (!string.IsNullOrEmpty(path)) Open(path);
        }

        // ----- 화면 타이머 -----

        void Tick(object sender, EventArgs e)
        {
            // mpv 영상 창이 키보드·마우스를 가져가지 않게 막고, 파일이 없을 때는 숨긴다 (입력은 모두 우리 창으로)
            SyncEngineWindow();

            bool dirty;
            double p, d;
            bool paused, idle;
            lock (stateGate) { dirty = mDirty; mDirty = false; p = mEof && mDur > 0 ? mDur : mPos; d = mDur; paused = mPaused; idle = mIdle; }   // 끝났으면 끝까지 채운다 (영상은 마지막 장면의 시작 시각에서 멈추므로)
            if (dirty && !bar.Dragging)
            {
                bool has = currentPath != null && !idle;
                double step = Math.Min(0.05, d / 1000);   // 짧은 파일은 더 잘게 그린다. 0.05초로 고정하면 0.1초짜리가 절반에서 멈춰 보인다
                if (Math.Abs(bar.Position - p) > step || Math.Abs(bar.Duration - d) > step || bar.Paused != paused || bar.HasFile != has)
                {
                    bar.Position = p; bar.Duration = d; bar.Paused = paused; bar.HasFile = has;
                    bar.Invalidate();
                }
            }

            long now = Environment.TickCount;
            if (messageUntil != 0 && now - messageUntil >= 0) { messageUntil = 0; video.Message = null; video.Invalidate(); }
            if (tipUntil != 0 && now - tipUntil >= 0) { tipUntil = 0; if (bar.Editing) ShowEditHint(null); else HideTip(); }

            // 전체 화면이면 마우스가 2.5초 가만있을 때 조작 줄과 커서를 숨긴다
            Point cur = Cursor.Position;
            if (cur != lastCursor) { lastCursor = cur; lastMoveTick = now; }
            // 전체 화면: 마우스가 2.5초 가만있으면 커서를 숨기고, '조작 줄 자동 숨기기'를 켰을 때만 조작 줄도 숨긴다
            if (fullscreen)
            {
                bool overBar = bar.Visible && bar.RectangleToScreen(bar.ClientRectangle).Contains(cur);
                bool nearBottom = cur.Y >= Bounds.Bottom - App.S(90);
                bool idleMouse = forceIdle || now - lastMoveTick > 2500;
                bool menus = speedMenu.Visible || ctxMenu.Visible;
                if (!st.AutoHideBar && !bar.Visible) bar.Visible = true;
                if (!idleMouse || overBar || menus || bar.Dragging || bar.Editing)
                {
                    if (!bar.Visible && (nearBottom || !idleMouse || bar.Editing)) bar.Visible = true;
                    ShowCursorAgain();
                }
                else if (forceIdle || (Bounds.Contains(cur) && ContainsFocus))
                {
                    if (st.AutoHideBar && bar.Visible) { bar.Visible = false; HideTip(); App.Trace("bar hidden"); }
                    if (!cursorHidden && !forceIdle) { Cursor.Hide(); cursorHidden = true; mpv.Set("cursor-autohide", "always"); App.Trace("cursor hidden"); }
                }
            }

            if (saveDueTick != 0 && now - saveDueTick >= 0) { saveDueTick = 0; SaveSettings(); }
        }

        void MarkSave() { saveDueTick = Environment.TickCount + 1000; }

        void SaveSettings()
        {
            if (!fullscreen)
            {
                st.Maximized = WindowState == FormWindowState.Maximized;
                st.Bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            }
            st.Save();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            closing = true;
            tick.Stop();
            HideTip();
            if (fullscreen) ToggleFullscreen();
            SaveSettings();
            if (currentPath != null)
            {
                double p, d;
                lock (stateGate) { p = mPos; d = mDur; }
                bool keep = p >= 5 && !(d > 0 && p > d - 8);
                if (!keep) mpv.Command("delete-watch-later-config");
                mpv.Quit(keep);
            }
            else mpv.Quit(false);
            base.OnFormClosing(e);
        }
    }

    // ---------------- 하나만 실행 ----------------

    public static class Single
    {
        // WEPLAY_INSTANCE는 시험용: 설치판 weplay와 섞이지 않게 이름을 나눈다(tools\smoke.ps1)
        public static string Tag { get { return Environment.GetEnvironmentVariable("WEPLAY_INSTANCE") ?? ""; } }
        static string PipeName { get { return "weplay_open_v1_" + Environment.UserName.GetHashCode().ToString("x8") + Tag; } }

        // 떠 있는 weplay에 파일을 넘긴다. 넘겼으면 true.
        public static bool SendToRunning(string path)
        {
            try
            {
                using (NamedPipeClientStream c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    c.Connect(3000);
                    uint pid;
                    if (Native.GetNamedPipeServerProcessId(c.SafePipeHandle.DangerousGetHandle(), out pid))
                        Native.AllowSetForegroundWindow((int)pid);
                    byte[] b = Encoding.UTF8.GetBytes(path ?? "");
                    c.Write(b, 0, b.Length);
                    c.Flush();
                }
                return true;
            }
            catch (Exception ex) { Log.Write("떠 있는 weplay에 넘기지 못함: " + ex.Message); return false; }
        }

        public static void Listen(MainForm form)
        {
            Thread t = new Thread(delegate()
            {
                while (true)
                {
                    try
                    {
                        using (NamedPipeServerStream s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1))
                        {
                            s.WaitForConnection();
                            using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                            {
                                string path = r.ReadToEnd();
                                form.BeginInvoke(new Action(delegate { form.OpenFromOtherInstance(path); }));
                            }
                        }
                    }
                    catch (Exception ex) { Log.Write("열기 요청 받기 실패: " + ex.Message); Thread.Sleep(500); }
                }
            });
            t.IsBackground = true;
            t.Name = "open listener";
            t.Start();
        }
    }

    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            try { App.StartOffsetMs = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds; } catch { }
            try { Native.SetProcessDPIAware(); } catch { }

            string file = null, cmd = null;
            for (int ai = 0; ai < args.Length; ai++)
            {
                string a = args[ai];
                // AI 연결(MCP): 창 없이 표준 입출력으로만 말한다. 일은 떠 있는 weplay 앱에 파이프로 넘긴다
                if (string.Equals(a, "--mcp", StringComparison.OrdinalIgnoreCase)) { Environment.ExitCode = McpServer.Run(); return; }
                // 시험용(tools\smoke.ps1): 떠 있는 weplay에 메뉴 명령을 보낸다 (WEPLAY_INSTANCE가 있을 때만 받는다)
                if (string.Equals(a, "-cmd", StringComparison.OrdinalIgnoreCase) && ai + 1 < args.Length) { cmd = args[++ai]; continue; }
                if (string.Equals(a, "-uninstall", StringComparison.OrdinalIgnoreCase))
                {
                    Application.EnableVisualStyles();
                    App.Init();
                    Install.Uninstall();
                    return;
                }
                if (!a.StartsWith("-") && file == null) file = a;
            }

            bool first;
            using (Mutex mtx = new Mutex(true, "Local\\weplay_single_instance_v1" + Single.Tag, out first))
            {
                if (!first)
                {
                    App.Init();
                    if (Single.SendToRunning(cmd != null ? "\u0001" + cmd : file)) return;
                }
                if (cmd != null) return;

                // 두 번째 실행부터는 JIT 기록을 써서 더 빨리 뜬다
                try
                {
                    App.Init();
                    System.Runtime.ProfileOptimization.SetProfileRoot(App.DataDir);
                    System.Runtime.ProfileOptimization.StartProfile("startup.jit");
                }
                catch { }
                App.Trace("main");

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs te) { Log.Write("오류: " + te.Exception); };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs ue) { Log.Write("치명적 오류: " + ue.ExceptionObject); };

                MainForm form = new MainForm(Settings.Load(), file);
                IntPtr h = form.Handle;   // 손잡이를 먼저 만들어 mpv를 띄운다
                form.StartEngine();
                if (first) Single.Listen(form);
                Application.Run(form);
                GC.KeepAlive(mtx);
            }
        }
    }
}
