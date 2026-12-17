// weplay — AI 연결(MCP)
//
//  - `weplay.exe --mcp`: 표준 입출력으로 말하는 MCP 서버(JSON-RPC 2.0, 한 줄에 한 메시지, BOM 없는 UTF-8).
//    직접 일하지 않고, 떠 있는 weplay 앱의 AI 파이프로 요청을 넘긴다(앱이 꺼져 있으면 켠다).
//  - 앱 쪽(MainForm의 AI 부분): AI용 파이프를 지금 사용자만 열 수 있게 열고, 요청을 받아 사람이 키로 하는 것과 같은 코드로 한다.
//  - 연결 메뉴: Claude Code(`claude mcp add-json`)와 Claude Desktop(claude_desktop_config.json)에 weplay를 넣고 뺀다.
//
// C# 5 문법만 쓴다(윈도우 내장 csc.exe).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace WePlay
{
    public class AiError : Exception
    {
        public AiError(string message) : base(message) { }
    }

    // ---------------- 공통: 이름·JSON 쓰기·시각 글자 ----------------

    public static class Ai
    {
        public const string ServerName = "weplay";

        // 시험 때는(WEPLAY_INSTANCE) 이름이 달라 설치판과 섞이지 않는다. 기존 열기 파이프·mpv 파이프와도 다르다.
        public static string PipeName()
        {
            string tag = Environment.GetEnvironmentVariable("WEPLAY_INSTANCE") ?? "";
            return "weplay_ai_v1_" + Environment.UserName.GetHashCode().ToString("x8") + tag;
        }

        // 0:12.3 / 1:02:03.4
        public static string Tenths(double sec)
        {
            if (double.IsNaN(sec) || double.IsInfinity(sec) || sec < 0) sec = 0;
            long tenth = (long)Math.Floor(sec * 10 + 1e-6);
            long total = tenth / 10;
            int f = (int)(tenth % 10);
            long h = total / 3600;
            int m = (int)((total / 60) % 60), s = (int)(total % 60);
            return h > 0 ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}.{3}", h, m, s, f)
                         : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}.{2}", m, s, f);
        }

        public static string N(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "null";
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        // Dictionary / List / 문자열 / 숫자 / 참거짓 / null을 JSON으로 쓴다
        public static string Write(object v, bool pretty)
        {
            StringBuilder sb = new StringBuilder();
            W(sb, v, pretty, 0);
            return sb.ToString();
        }

        static void Indent(StringBuilder sb, int depth) { sb.Append('\n').Append(' ', depth * 2); }

        static void W(StringBuilder sb, object v, bool pretty, int depth)
        {
            Dictionary<string, object> d = v as Dictionary<string, object>;
            List<object> l = v as List<object>;
            if (d != null)
            {
                if (d.Count == 0) { sb.Append("{}"); return; }
                sb.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, object> kv in d)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    if (pretty) Indent(sb, depth + 1);
                    sb.Append(Json.Q(kv.Key)).Append(pretty ? ": " : ":");
                    W(sb, kv.Value, pretty, depth + 1);
                }
                if (pretty) Indent(sb, depth);
                sb.Append('}');
            }
            else if (l != null)
            {
                if (l.Count == 0) { sb.Append("[]"); return; }
                sb.Append('[');
                for (int i = 0; i < l.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    if (pretty) Indent(sb, depth + 1);
                    W(sb, l[i], pretty, depth + 1);
                }
                if (pretty) Indent(sb, depth);
                sb.Append(']');
            }
            else if (v is double)
            {
                double x = (double)v;
                sb.Append(double.IsNaN(x) || double.IsInfinity(x) ? "null" : x.ToString("R", CultureInfo.InvariantCulture));
            }
            else sb.Append(Json.Encode(v));
        }

        // ---- 도구 결과(MCP result)를 만든다 ----
        public static string TextBlock(string text) { return "{\"type\":\"text\",\"text\":" + Json.Q(text) + "}"; }
        public static string ImageBlock(string base64Png) { return "{\"type\":\"image\",\"data\":\"" + base64Png + "\",\"mimeType\":\"image/png\"}"; }
        public static string Result(bool isError, params string[] blocks)
        {
            return "{\"content\":[" + string.Join(",", blocks) + "],\"isError\":" + (isError ? "true" : "false") + "}";
        }
        public static string ErrorResult(string why) { return Result(true, TextBlock(why)); }
    }

    // ---------------- MCP 서버 (weplay.exe --mcp) ----------------

    public static class McpServer
    {
        static readonly string[] ToolDefs = {
            Tool("status", "weplay가 지금 보여 주는 영상의 상태를 알려 줘요. 파일 경로, 재생 위치(초와 0:00.0), 전체 길이, 멈춤 여부, 배속, 음량, 구간 반복(있으면)을 돌려줘요. 사람이 '지금 보는 곳'이라고 하면 먼저 이것을 부르세요.",
                "{}", null),
            Tool("open", "영상 파일을 weplay에서 열어 사람이 바로 볼 수 있게 해요. 고친 곳을 '열어 둘게요' 할 때 쓰세요. at으로 시각을, speed로 배속을, paused로 멈춘 채 열지를 정할 수 있어요.",
                "{\"path\":{\"type\":\"string\",\"description\":\"영상 파일의 전체 경로\"},\"at\":{\"type\":\"number\",\"description\":\"열고 나서 이동할 시각(초). 없으면 이어 보던 자리나 처음\"},\"speed\":{\"type\":\"number\",\"description\":\"배속(0.25~4)\"},\"paused\":{\"type\":\"boolean\",\"description\":\"true면 멈춘 채로 둠\"}}", "\"path\""),
            Tool("play", "지금 영상을 재생해요.", "{}", null),
            Tool("pause", "지금 영상을 멈춰요.", "{}", null),
            Tool("seek", "재생 위치를 옮겨요. relative가 true면 지금 자리에서 그만큼(음수면 뒤로), 아니면 그 시각(초)으로 가요.",
                "{\"seconds\":{\"type\":\"number\",\"description\":\"옮길 초\"},\"relative\":{\"type\":\"boolean\",\"description\":\"true면 지금 자리에서 상대로\"}}", "\"seconds\""),
            Tool("set_speed", "배속을 바꿔요(0.25~4배). 소리 높낮이는 그대로예요.",
                "{\"rate\":{\"type\":\"number\",\"description\":\"배속 (예: 1.5)\"}}", "\"rate\""),
            Tool("frame", "지금(또는 at 시각)의 장면을 그림으로 받아요. 어느 장면인지 확인할 때 쓰세요. at을 주어도 사람이 보던 자리는 그대로예요.",
                "{\"at\":{\"type\":\"number\",\"description\":\"장면을 볼 시각(초). 없으면 지금 보는 장면\"}}", null),
            Tool("list_marks", "사람이 보다가 B 키로 표시해 둔 시각들을 알려 줘요. path가 없으면 지금 열린 영상의 표시예요.",
                "{\"path\":{\"type\":\"string\",\"description\":\"영상 파일의 전체 경로(없으면 지금 영상)\"}}", null),
        };

        static string Tool(string name, string description, string props, string required)
        {
            return "{\"name\":" + Json.Q(name) + ",\"description\":" + Json.Q(description) +
                   ",\"inputSchema\":{\"type\":\"object\",\"properties\":" + props + (required != null ? ",\"required\":[" + required + "]" : "") + "}}";
        }

        static Stream stdout;

        static void Send(string json)
        {
            byte[] b = new UTF8Encoding(false).GetBytes(json + "\n");
            lock (stdout) { stdout.Write(b, 0, b.Length); stdout.Flush(); }
        }

        static string IdText(object id) { return Json.Encode(id); }

        static void Reply(object id, string resultJson) { Send("{\"jsonrpc\":\"2.0\",\"id\":" + IdText(id) + ",\"result\":" + resultJson + "}"); }
        static void Fail(object id, int code, string message) { Send("{\"jsonrpc\":\"2.0\",\"id\":" + (id == null ? "null" : IdText(id)) + ",\"error\":{\"code\":" + code + ",\"message\":" + Json.Q(message) + "}}"); }

        public static int Run()
        {
            stdout = Console.OpenStandardOutput();
            StreamReader input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            string line;
            while ((line = input.ReadLine()) != null)
            {
                if (line.Trim().Length == 0) continue;
                Dictionary<string, object> msg = Json.Parse(line) as Dictionary<string, object>;
                if (msg == null) { Fail(null, -32700, "JSON을 읽지 못했어요."); continue; }
                object id;
                bool hasId = msg.TryGetValue("id", out id) && id != null;
                object m;
                string method = msg.TryGetValue("method", out m) ? m as string : null;
                if (method == null) continue;   // 응답 같은 것은 무시
                object pr;
                Dictionary<string, object> p = msg.TryGetValue("params", out pr) ? pr as Dictionary<string, object> : null;
                if (p == null) p = new Dictionary<string, object>();
                try
                {
                    switch (method)
                    {
                        case "initialize":
                            {
                                object pv;
                                string ver = p.TryGetValue("protocolVersion", out pv) && pv is string ? (string)pv : "2025-06-18";
                                if (hasId) Reply(id, "{\"protocolVersion\":" + Json.Q(ver) + ",\"capabilities\":{\"tools\":{}},\"serverInfo\":{\"name\":\"weplay\",\"version\":" + Json.Q(App.Version) + "}}");
                                break;
                            }
                        case "ping": if (hasId) Reply(id, "{}"); break;
                        case "tools/list": if (hasId) Reply(id, "{\"tools\":[" + string.Join(",", ToolDefs) + "]}"); break;
                        case "tools/call":
                            {
                                if (!hasId) break;
                                object nm, ar;
                                string name = p.TryGetValue("name", out nm) ? nm as string : null;
                                Dictionary<string, object> args = p.TryGetValue("arguments", out ar) ? ar as Dictionary<string, object> : null;
                                if (name == null || !KnownTool(name)) { Fail(id, -32602, "모르는 도구예요: " + name); break; }
                                Reply(id, AiClient.Call(name, Ai.Write(args ?? new Dictionary<string, object>(), false)));
                                break;
                            }
                        default:
                            if (hasId) Fail(id, -32601, "모르는 메서드예요: " + method);
                            break;   // notifications/initialized 같은 알림은 답하지 않는다
                    }
                }
                catch (Exception ex)
                {
                    if (hasId) { try { Fail(id, -32603, "weplay MCP 오류: " + ex.Message); } catch { } }
                }
            }
            return 0;
        }

        static bool KnownTool(string name)
        {
            foreach (string d in ToolDefs) if (d.StartsWith("{\"name\":" + Json.Q(name) + ",")) return true;
            return false;
        }
    }

    // ---------------- MCP 쪽에서 앱으로 넘기기 ----------------

    public static class AiClient
    {
        // 앱이 떠 있는 AI 파이프에 요청 한 줄을 보내고 답(MCP result JSON) 한 줄을 받는다. 앱이 꺼져 있으면 켠다.
        public static string Call(string tool, string argsJson)
        {
            NamedPipeClientStream c = Connect();
            if (c == null) return Ai.ErrorResult("weplay를 켜지 못했어요. 이미 옛 판 weplay가 떠 있다면 끈 뒤에 다시 시도해 주세요.");
            using (c)
            {
                try
                {
                    UTF8Encoding enc = new UTF8Encoding(false);
                    StreamWriter w = new StreamWriter(c, enc);
                    w.NewLine = "\n";
                    w.AutoFlush = true;
                    w.WriteLine("{\"tool\":" + Json.Q(tool) + ",\"args\":" + argsJson + "}");
                    StreamReader r = new StreamReader(c, enc);
                    string reply = r.ReadLine();
                    if (reply == null) return Ai.ErrorResult("weplay와 연결이 끊겼어요. 다시 시도해 주세요.");
                    return reply;
                }
                catch (Exception ex) { return Ai.ErrorResult("weplay와 이야기하지 못했어요: " + ex.Message); }
            }
        }

        static NamedPipeClientStream TryOnce(int ms)
        {
            NamedPipeClientStream c = new NamedPipeClientStream(".", Ai.PipeName(), PipeDirection.InOut);
            try { c.Connect(ms); return c; }
            catch { c.Dispose(); return null; }
        }

        static NamedPipeClientStream Connect()
        {
            NamedPipeClientStream c = TryOnce(300);
            if (c != null) return c;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName);
                psi.UseShellExecute = false;
                Process.Start(psi);
            }
            catch (Exception ex) { Console.Error.WriteLine("weplay를 켜지 못함: " + ex.Message); return null; }
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 10000)
            {
                c = TryOnce(250);
                if (c != null) return c;
                Thread.Sleep(100);
            }
            return null;
        }
    }

    // ---------------- 앱 쪽: 파이프 서버와 도구 ----------------

    public partial class MainForm
    {
        readonly object aiGate = new object();
        bool aiStarted;

        // 창이 뜬 뒤에 연다(뜨는 시간을 늘리지 않게)
        void StartAiPipe()
        {
            if (aiStarted) return;
            aiStarted = true;
            Thread t = new Thread(AiAccept);
            t.IsBackground = true;
            t.Name = "ai pipe";
            t.Start();
        }

        static PipeSecurity AiSecurity()
        {
            PipeSecurity ps = new PipeSecurity();
            ps.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
            ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            return ps;
        }

        void AiAccept()
        {
            string name = Ai.PipeName();
            PipeSecurity ps = AiSecurity();
            while (!closing)
            {
                NamedPipeServerStream s = null;
                try
                {
                    s = new NamedPipeServerStream(name, PipeDirection.InOut, 8, PipeTransmissionMode.Byte, PipeOptions.None, 1 << 16, 1 << 16, ps);
                    s.WaitForConnection();
                    NamedPipeServerStream conn = s;
                    s = null;
                    Thread t = new Thread(delegate() { AiServe(conn); });
                    t.IsBackground = true;
                    t.Name = "ai client";
                    t.Start();
                }
                catch (Exception ex)
                {
                    Log.Write("AI 파이프 받기 실패: " + ex.Message);
                    if (s != null) s.Dispose();
                    Thread.Sleep(500);
                }
            }
        }

        void AiServe(NamedPipeServerStream conn)
        {
            using (conn)
            {
                try
                {
                    UTF8Encoding enc = new UTF8Encoding(false);
                    StreamReader r = new StreamReader(conn, enc);
                    StreamWriter w = new StreamWriter(conn, enc);
                    w.NewLine = "\n";
                    w.AutoFlush = true;
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        string reply;
                        lock (aiGate) reply = AiHandle(line);
                        w.WriteLine(reply);
                    }
                }
                catch (Exception ex) { Log.Write("AI 요청 처리 중 끊김: " + ex.Message); }
            }
        }

        // ----- 도구 -----

        string AiHandle(string line)
        {
            Dictionary<string, object> req = Json.Parse(line) as Dictionary<string, object>;
            if (req == null) return Ai.ErrorResult("요청을 읽지 못했어요.");
            object t, ao;
            string tool = req.TryGetValue("tool", out t) ? t as string : null;
            Dictionary<string, object> a = req.TryGetValue("args", out ao) ? ao as Dictionary<string, object> : null;
            if (a == null) a = new Dictionary<string, object>();
            App.Trace("ai " + tool);
            try
            {
                switch (tool)
                {
                    case "status": return Ai.Result(false, Ai.TextBlock(AiStatus()));
                    case "open": return AiOpen(a);
                    case "play": AiPlay(true); return Ai.Result(false, Ai.TextBlock(AiStatus()));
                    case "pause": AiPlay(false); return Ai.Result(false, Ai.TextBlock(AiStatus()));
                    case "seek": AiSeek(a); return Ai.Result(false, Ai.TextBlock(AiStatus()));
                    case "set_speed":
                        {
                            double v;
                            if (!AiNum(a, "rate", out v)) throw new AiError("rate(배속)를 숫자로 알려 주세요. 예: 1.5");
                            AiOnUi<object>(delegate { SetSpeed(v); return null; });
                            return Ai.Result(false, Ai.TextBlock(AiStatus()));
                        }
                    case "frame": return AiFrame(a);
                    case "list_marks": return AiListMarks(a);
                    default: return Ai.ErrorResult("모르는 도구예요: " + tool);
                }
            }
            catch (AiError e) { return Ai.ErrorResult(e.Message); }
            catch (Exception ex)
            {
                Log.Write("AI 도구 오류(" + tool + "): " + ex);
                return Ai.ErrorResult("weplay 안에서 오류가 났어요: " + ex.Message);
            }
        }

        T AiOnUi<T>(Func<T> f)
        {
            if (closing || IsDisposed || !IsHandleCreated) throw new AiError("weplay 창이 닫히는 중이에요.");
            return (T)Invoke(f);
        }

        static bool AiNum(Dictionary<string, object> a, string key, out double v)
        {
            v = 0;
            object o;
            if (!a.TryGetValue(key, out o) || o == null) return false;
            if (o is double) { v = (double)o; return !double.IsNaN(v) && !double.IsInfinity(v); }
            string s = o as string;
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }

        static bool AiBool(Dictionary<string, object> a, string key, out bool v)
        {
            v = false;
            object o;
            if (!a.TryGetValue(key, out o) || !(o is bool)) return false;
            v = (bool)o;
            return true;
        }

        // mpv에 속성 값을 물어 본다. 못 받으면 null
        object MpvGet(string prop)
        {
            Dictionary<string, object> r = mpv.Request(2000, "get_property", prop);
            object err, data;
            if (r == null || !r.TryGetValue("error", out err) || (err as string) != "success") return null;
            r.TryGetValue("data", out data);
            return data;
        }

        static double AsNum(object o, double fallback) { return o is double ? (double)o : fallback; }

        bool AiWait(Func<bool> cond, int ms)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                if (cond()) return true;
                Thread.Sleep(20);
            }
            return cond();
        }

        string AiCurrent()
        {
            return AiOnUi<string>(delegate { return currentPath; });
        }

        string AiNeedFile()
        {
            string path = AiCurrent();
            if (path == null) throw new AiError("열려 있는 영상이 없어요. open으로 먼저 영상을 열어 주세요.");
            return path;
        }

        string AiStatus()
        {
            string path = AiCurrent();
            if (path == null) return "{\"open\":false,\"message\":\"열려 있는 영상이 없어요.\"}";
            double fp, fd;
            lock (stateGate) { fp = mPos; fd = mDur; }
            double pos = AsNum(MpvGet("time-pos"), fp);
            double dur = AsNum(MpvGet("duration"), fd);
            object pz = MpvGet("pause");
            bool paused = pz is bool ? (bool)pz : mPaused;
            double speed = AsNum(MpvGet("speed"), st.Speed);
            double vol = AsNum(MpvGet("volume"), st.Volume);
            object mu = MpvGet("mute");
            bool muted = mu is bool ? (bool)mu : st.Mute;
            object la = MpvGet("ab-loop-a"), lb = MpvGet("ab-loop-b");
            int markCount = AiOnUi<int>(delegate { return marks.Count; });

            StringBuilder sb = new StringBuilder("{");
            sb.Append("\"open\":true");
            sb.Append(",\"path\":").Append(Json.Q(path));
            sb.Append(",\"name\":").Append(Json.Q(Path.GetFileName(path)));
            sb.Append(",\"seconds\":").Append(Ai.N(pos));
            sb.Append(",\"time\":").Append(Json.Q(Ai.Tenths(pos)));
            sb.Append(",\"duration\":").Append(Ai.N(dur));
            sb.Append(",\"durationText\":").Append(Json.Q(Ai.Tenths(dur)));
            sb.Append(",\"paused\":").Append(paused ? "true" : "false");
            sb.Append(",\"speed\":").Append(Ai.N(speed));
            sb.Append(",\"volume\":").Append(Ai.N(vol));
            sb.Append(",\"muted\":").Append(muted ? "true" : "false");
            if (la is double || lb is double)
            {
                sb.Append(",\"loop\":{");
                bool any = false;
                if (la is double) { sb.Append("\"from\":").Append(Ai.N((double)la)).Append(",\"fromText\":").Append(Json.Q(Ai.Tenths((double)la))); any = true; }
                if (lb is double) { if (any) sb.Append(','); sb.Append("\"to\":").Append(Ai.N((double)lb)).Append(",\"toText\":").Append(Json.Q(Ai.Tenths((double)lb))); }
                sb.Append('}');
            }
            sb.Append(",\"marks\":").Append(markCount);
            sb.Append('}');
            return sb.ToString();
        }

        string AiOpen(Dictionary<string, object> a)
        {
            object po;
            string path = a.TryGetValue("path", out po) ? po as string : null;
            if (string.IsNullOrEmpty(path)) throw new AiError("path(영상 파일의 전체 경로)를 알려 주세요.");
            try { path = Path.GetFullPath(path); } catch { throw new AiError("경로가 올바르지 않아요: " + path); }
            if (!File.Exists(path)) throw new AiError("파일이 없어요: " + path);
            if (App.HasExt(path, App.SubExts)) throw new AiError("자막 파일이 아니라 영상 파일을 열어 주세요.");
            double at = 0, speed = 0;
            bool hasAt = AiNum(a, "at", out at), hasSpeed = AiNum(a, "speed", out speed), paused, hasPaused = AiBool(a, "paused", out paused);
            if (hasAt && at < 0) at = 0;

            string cur = AiCurrent();
            bool same = cur != null && string.Equals(cur, path, StringComparison.OrdinalIgnoreCase);
            if (!same)
            {
                int load0 = mpv.LoadCount, restart0 = mpv.RestartCount;
                AiOnUi<object>(delegate { Open(path); return null; });
                if (!AiWait(delegate { return mpv.LoadCount != load0 || currentPath == null; }, 12000) || currentPath == null)
                    throw new AiError("영상을 열지 못했어요: " + Path.GetFileName(path));
                AiWait(delegate { return mpv.RestartCount != restart0; }, 4000);
            }
            if (hasAt)
            {
                int r0 = mpv.RestartCount;
                if (mpv.Request(3000, "seek", at, "absolute+exact") == null) throw new AiError("그 시각으로 옮기지 못했어요.");
                AiWait(delegate { return mpv.RestartCount != r0; }, 3000);
            }
            if (hasSpeed) AiOnUi<object>(delegate { SetSpeed(speed); return null; });
            if (hasPaused) mpv.Request(2000, "set_property", "pause", paused);
            AiOnUi<object>(delegate
            {
                if (!testQuiet)
                {
                    if (WindowState == FormWindowState.Minimized) WindowState = st.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
                    Activate();
                }
                return null;
            });
            return Ai.Result(false, Ai.TextBlock(AiStatus()));
        }

        void AiPlay(bool play)
        {
            AiNeedFile();
            if (play)
            {
                double p = AsNum(MpvGet("time-pos"), 0), d = AsNum(MpvGet("duration"), 0);
                if (d > 0 && p >= d - 0.3) mpv.Request(2000, "seek", 0, "absolute+exact");   // 끝까지 봤으면 처음부터
            }
            mpv.Request(2000, "set_property", "pause", !play);
        }

        void AiSeek(Dictionary<string, object> a)
        {
            AiNeedFile();
            double s;
            if (!AiNum(a, "seconds", out s)) throw new AiError("seconds(옮길 초)를 숫자로 알려 주세요.");
            bool rel;
            AiBool(a, "relative", out rel);
            if (!rel && s < 0) s = 0;
            int r0 = mpv.RestartCount;
            if (mpv.Request(3000, "seek", s, rel ? "relative+exact" : "absolute+exact") == null) throw new AiError("재생 위치를 옮기지 못했어요.");
            AiWait(delegate { return mpv.RestartCount != r0; }, 2500);
        }

        // ----- 장면 그림 -----

        string AiFrame(Dictionary<string, object> a)
        {
            string path = AiNeedFile();
            double at;
            bool hasAt = AiNum(a, "at", out at);
            double cur = AsNum(MpvGet("time-pos"), 0), dur = AsNum(MpvGet("duration"), 0);
            if (hasAt && at < 0) at = 0;
            if (hasAt && dur > 0 && at > dur) throw new AiError("그 시각에는 장면이 없어요. 영상 길이는 " + Ai.Tenths(dur) + "예요.");

            string dir = Path.Combine(Path.GetTempPath(), "weplay-ai-" + Process.GetCurrentProcess().Id + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                string png = Path.Combine(dir, "frame.png");
                double when;
                if (!hasAt || Math.Abs(at - cur) < 0.05)
                {
                    // 사람이 보고 있는 그 장면 (자막 포함)
                    Dictionary<string, object> r = mpv.Request(8000, "screenshot-to-file", png, "subtitles");
                    object err;
                    if (r == null || !r.TryGetValue("error", out err) || (err as string) != "success" || !File.Exists(png))
                        throw new AiError("지금 장면을 그림으로 만들지 못했어요. 영상이 아직 열리는 중일 수 있어요.");
                    when = AsNum(MpvGet("time-pos"), cur);
                }
                else
                {
                    // 사람이 보던 자리를 건드리지 않게, 같은 mpv로 그 시각의 한 장면만 따로 뽑는다
                    string exe = Mpv.FindExe();
                    if (exe == null) throw new AiError("재생 엔진(mpv)을 찾지 못했어요.");
                    string outDir = Path.Combine(dir, "out");
                    Directory.CreateDirectory(outDir);
                    ProcessStartInfo psi = new ProcessStartInfo(exe);
                    psi.Arguments = "--no-config --idle=no --force-window=no --no-audio --ytdl=no --load-scripts=no --sub-auto=no --resume-playback=no --terminal=no --hr-seek=yes --frames=1 --vo=image --vo-image-format=png " +
                                    "--start=" + at.ToString("0.###", CultureInfo.InvariantCulture) + " " + Mpv.Quote("--vo-image-outdir=" + outDir) + " " + Mpv.Quote(path);
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.WorkingDirectory = Path.GetDirectoryName(exe);
                    using (Process p = Process.Start(psi))
                    {
                        // 그림 한 장이 다 써지면(크기가 두 번 같으면) 끝나길 기다리지 않고 닫는다 (mpv가 안 끝나는 때가 있다)
                        Stopwatch sw = Stopwatch.StartNew();
                        long lastSize = -1;
                        while (!p.HasExited)
                        {
                            if (sw.ElapsedMilliseconds > 30000) { try { p.Kill(); } catch { } throw new AiError("그 시각의 장면을 뽑는 데 너무 오래 걸렸어요."); }
                            string[] cur2 = Directory.GetFiles(outDir, "*.png");
                            if (cur2.Length > 0)
                            {
                                long size = new FileInfo(cur2[0]).Length;
                                if (size > 0 && size == lastSize) { try { p.Kill(); } catch { } p.WaitForExit(2000); break; }
                                lastSize = size;
                            }
                            Thread.Sleep(80);
                        }
                    }
                    string[] outs = Directory.GetFiles(outDir, "*.png");
                    if (outs.Length == 0) throw new AiError("그 시각의 장면을 뽑지 못했어요.");
                    png = outs[0];
                    when = at;
                }
                string b64 = AiScaledPng(png);
                string text = "{\"seconds\":" + Ai.N(when) + ",\"time\":" + Json.Q(Ai.Tenths(when)) + ",\"name\":" + Json.Q(Path.GetFileName(path)) + "}";
                return Ai.Result(false, Ai.TextBlock(text), Ai.ImageBlock(b64));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        // 긴 변이 1568px 안이 되게 줄여 PNG(base64)로
        static string AiScaledPng(string file)
        {
            using (MemoryStream src = new MemoryStream(File.ReadAllBytes(file)))
            using (Image img = Image.FromStream(src))
            {
                int w = img.Width, h = img.Height;
                int longSide = Math.Max(w, h);
                MemoryStream ms = new MemoryStream();
                if (longSide <= 1568) img.Save(ms, ImageFormat.Png);
                else
                {
                    double k = 1568.0 / longSide;
                    int nw = Math.Max(1, (int)Math.Round(w * k)), nh = Math.Max(1, (int)Math.Round(h * k));
                    using (Bitmap bmp = new Bitmap(nw, nh))
                    {
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.SmoothingMode = SmoothingMode.HighQuality;
                            g.DrawImage(img, 0, 0, nw, nh);
                        }
                        bmp.Save(ms, ImageFormat.Png);
                    }
                }
                return Convert.ToBase64String(ms.ToArray());
            }
        }

        // ----- 표시한 곳 -----

        string AiListMarks(Dictionary<string, object> a)
        {
            object po;
            string path = a.TryGetValue("path", out po) ? po as string : null;
            List<double> list;
            if (string.IsNullOrEmpty(path))
            {
                path = AiNeedFile();
                list = AiOnUi<List<double>>(delegate { return new List<double>(marks); });
            }
            else
            {
                try { path = Path.GetFullPath(path); } catch { throw new AiError("경로가 올바르지 않아요: " + path); }
                list = ReadMarks(path);
            }
            StringBuilder sb = new StringBuilder("{\"path\":").Append(Json.Q(path)).Append(",\"count\":").Append(list.Count).Append(",\"marks\":[");
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"seconds\":").Append(Ai.N(list[i])).Append(",\"time\":").Append(Json.Q(Ai.Tenths(list[i]))).Append('}');
            }
            sb.Append("]}");
            return Ai.Result(false, Ai.TextBlock(sb.ToString()));
        }

        // ----- 연결 메뉴 -----

        void FillAiMenu(ToolStripItemCollection to)
        {
            Item(to, "Claude Code에 연결", "", "ai.code", false);
            Item(to, "Claude Desktop에 연결", "", "ai.desktop", false);
            Sep(to);
            Item(to, "연결 끊기", "", "ai.disconnect", false);
        }

        // 연결 결과를 알린다. 시험(WEPLAY_INSTANCE)에서는 창을 띄우지 않고 기록만 한다.
        void AiReport(string kind, string message, string clipboard)
        {
            App.Trace("ai result " + kind + ": " + message.Replace('\n', ' ') + (clipboard != null ? " [clipboard]" : ""));
            if (Single.Tag.Length > 0) return;
            SafeInvoke(delegate
            {
                if (clipboard != null) { try { Clipboard.SetText(clipboard); } catch { } }
                MessageBox.Show(this, message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }

        void AiConnectCode()
        {
            string exe = Application.ExecutablePath;
            Thread t = new Thread(delegate()
            {
                string cmd = AiConnect.CodeCommandText(exe);
                try
                {
                    string claude = AiConnect.FindClaude();
                    if (claude == null)
                    {
                        AiReport("code", "Claude Code(claude)를 찾지 못했어요.\n연결 명령을 클립보드에 넣었어요. Claude Code가 설치된 터미널에 붙여 넣어 실행해 주세요.", cmd);
                        return;
                    }
                    AiConnect.RunResult rm = AiConnect.Run(claude, new[] { "mcp", "remove", "--scope", "user", Ai.ServerName });
                    if (rm.TimedOut) { AiReport("code", "Claude Code가 답하지 않았어요. 연결 명령을 클립보드에 넣었어요. 터미널에 붙여 넣어 실행해 주세요.", cmd); return; }
                    AiConnect.RunResult ad = AiConnect.Run(claude, new[] { "mcp", "add-json", "--scope", "user", Ai.ServerName, AiConnect.CodeJson(exe) });
                    if (ad.Code != 0)
                    {
                        AiReport("code", "Claude Code에 넣지 못했어요: " + (ad.Output.Trim().Length > 0 ? ad.Output.Trim() : "종료 코드 " + ad.Code) + "\n연결 명령을 클립보드에 넣었어요. 터미널에 붙여 넣어 실행해 주세요.", cmd);
                        return;
                    }
                    AiReport("code", "Claude Code에 연결했어요. 새로 연 Claude Code 대화부터 weplay 도구를 쓸 수 있어요.", null);
                }
                catch (Exception ex) { AiReport("code", "Claude Code에 연결하지 못했어요: " + ex.Message + "\n연결 명령을 클립보드에 넣었어요.", cmd); }
            });
            t.IsBackground = true;
            t.Start();
        }

        void AiConnectDesktop()
        {
            string exe = Application.ExecutablePath;
            Thread t = new Thread(delegate()
            {
                try
                {
                    string msg = AiConnect.DesktopSet(exe, true);
                    AiReport("desktop", msg.Substring(1), null);
                }
                catch (AiError e) { AiReport("desktop", e.Message, AiConnect.DesktopSnippet(exe)); }
                catch (Exception ex) { AiReport("desktop", "Claude Desktop 설정을 고치지 못했어요: " + ex.Message, AiConnect.DesktopSnippet(exe)); }
            });
            t.IsBackground = true;
            t.Start();
        }

        void AiDisconnect()
        {
            Thread t = new Thread(delegate()
            {
                List<string> done = new List<string>();
                List<string> bad = new List<string>();
                try
                {
                    string claude = AiConnect.FindClaude();
                    if (claude != null)
                    {
                        AiConnect.RunResult rm = AiConnect.Run(claude, new[] { "mcp", "remove", "--scope", "user", Ai.ServerName });
                        if (rm.Code == 0) done.Add("Claude Code");
                        else if (rm.TimedOut) bad.Add("Claude Code(답이 없어요)");
                    }
                }
                catch (Exception ex) { bad.Add("Claude Code(" + ex.Message + ")"); }
                try
                {
                    if (AiConnect.DesktopConfigPaths().Count > 0 && AiConnect.DesktopSet(null, false).StartsWith("+")) done.Add("Claude Desktop");
                }
                catch (Exception ex) { bad.Add("Claude Desktop(" + ex.Message + ")"); }
                string msg = done.Count > 0 ? string.Join(", ", done.ToArray()) + "에서 weplay 연결을 끊었어요." : "끊을 연결이 없었어요.";
                if (bad.Count > 0) msg += "\n끊지 못한 곳: " + string.Join(", ", bad.ToArray());
                AiReport("disconnect", msg, null);
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    // ---------------- Claude Code·Desktop 설정 ----------------

    public static class AiConnect
    {
        public class RunResult { public int Code; public string Output = ""; public bool TimedOut; }

        public static string CodeJson(string exe)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["type"] = "stdio";
            d["command"] = exe;
            d["args"] = new List<object> { "--mcp" };
            d["env"] = new Dictionary<string, object>();
            return Ai.Write(d, false);
        }

        public static string CodeCommandText(string exe)
        {
            return "claude mcp add-json --scope user " + Ai.ServerName + " '" + CodeJson(exe) + "'";
        }

        public static string DesktopSnippet(string exe)
        {
            Dictionary<string, object> inner = new Dictionary<string, object>();
            inner["command"] = exe;
            inner["args"] = new List<object> { "--mcp" };
            Dictionary<string, object> outer = new Dictionary<string, object>();
            outer[Ai.ServerName] = inner;
            return "\"mcpServers\": " + Ai.Write(outer, true);
        }

        // claude.exe: PATH → %USERPROFILE%\.local\bin → (npm으로 깔았으면) PATH의 claude.cmd 옆 node_modules 안
        public static string FindClaude()
        {
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in path.Split(';'))
            {
                string d = dir.Trim().Trim('"');
                if (d.Length == 0) continue;
                try
                {
                    string f = Path.Combine(d, "claude.exe");
                    if (File.Exists(f)) return f;
                }
                catch { }
            }
            string home = Environment.GetEnvironmentVariable("USERPROFILE") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string local = Path.Combine(Path.Combine(Path.Combine(home, ".local"), "bin"), "claude.exe");
            if (File.Exists(local)) return local;
            foreach (string dir in path.Split(';'))
            {
                string d = dir.Trim().Trim('"');
                if (d.Length == 0) continue;
                try
                {
                    if (!File.Exists(Path.Combine(d, "claude.cmd"))) continue;
                    string f = Path.Combine(d, @"node_modules\@anthropic-ai\claude-code\bin\claude.exe");
                    if (File.Exists(f)) return f;
                }
                catch { }
            }
            return null;
        }

        // 명령줄 한 칸을 따옴표로 묶는다(CommandLineToArgvW 규칙: 따옴표 앞 역슬래시는 두 배로)
        static string QuoteArg(string a)
        {
            StringBuilder sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in a)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { sb.Append('\\', slashes * 2 + 1).Append('"'); }
                else { sb.Append('\\', slashes).Append(c); }
                slashes = 0;
            }
            sb.Append('\\', slashes * 2).Append('"');
            return sb.ToString();
        }

        public static RunResult Run(string exe, string[] args)
        {
            RunResult rr = new RunResult();
            StringBuilder cl = new StringBuilder();
            foreach (string a in args) { if (cl.Length > 0) cl.Append(' '); cl.Append(QuoteArg(a)); }
            ProcessStartInfo psi = new ProcessStartInfo(exe, cl.ToString());
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardInput = true;
            StringBuilder outp = new StringBuilder();
            using (Process p = Process.Start(psi))
            {
                p.StandardInput.Close();
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (outp) outp.AppendLine(e.Data); };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (outp) outp.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } rr.TimedOut = true; rr.Code = -1; }
                else { p.WaitForExit(); rr.Code = p.ExitCode; }
            }
            lock (outp) rr.Output = outp.ToString();
            return rr;
        }

        // ---- Claude Desktop ----

        static bool IsClaudeData(string file)
        {
            try { return string.Equals(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))), "Claude-Data", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        public static List<string> DesktopConfigPaths()
        {
            List<string> r = new List<string>();
            // 시험용(WEPLAY_INSTANCE가 있을 때만): 설정 파일 하나를 직접 정한다
            string ov = Environment.GetEnvironmentVariable("WEPLAY_DESKTOP_CONFIG");
            if (!string.IsNullOrEmpty(ov) && Single.Tag.Length > 0) { r.Add(ov); return r; }

            string local = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetEnvironmentVariable("APPDATA") ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            const string cfg = "claude_desktop_config.json";
            try
            {
                string data = Path.Combine(local, "Claude-Data");
                if (Directory.Exists(data))
                    foreach (string d in Directory.GetDirectories(data, "claude*")) r.Add(Path.Combine(d, cfg));
            }
            catch { }
            if (r.Count > 0) return r;   // Claude-Data가 있으면 Claude는 옛 자리를 읽지 않는다
            string rd = Path.Combine(roaming, "Claude");
            if (Directory.Exists(rd)) r.Add(Path.Combine(rd, cfg));
            try
            {
                string pk = Path.Combine(local, "Packages");
                if (Directory.Exists(pk))
                    foreach (string d in Directory.GetDirectories(pk, "Claude_*"))
                    {
                        string dir = Path.Combine(Path.Combine(Path.Combine(d, "LocalCache"), "Roaming"), "Claude");
                        string f = Path.Combine(dir, cfg);
                        bool left = false;
                        if (Directory.Exists(dir)) foreach (string n in Directory.GetFileSystemEntries(dir, ".user-data-left.*")) { left = true; break; }
                        if (File.Exists(f) && !left) r.Add(f);
                    }
            }
            catch { }
            return r;
        }

        static Dictionary<string, object> ReadConfig(string file)
        {
            if (!File.Exists(file)) return new Dictionary<string, object>();
            string text = File.ReadAllText(file, Encoding.UTF8);
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            if (text.Trim().Length == 0) return new Dictionary<string, object>();
            Dictionary<string, object> d = Json.Parse(text) as Dictionary<string, object>;
            object ms;
            if (d == null || (d.TryGetValue("mcpServers", out ms) && !(ms is Dictionary<string, object>)))
                throw new AiError("Claude Desktop 설정 파일을 읽지 못했어요(JSON 모양이 달라요). 원래 설정은 그대로 두었어요:\n" + file);
            return d;
        }

        // 넣기(add=true): "+넣었어요 …" / "=이미 …". 빼기(add=false): "+뺐어요 …" / "=없었어요". 못 하면 AiError.
        public static string DesktopSet(string exe, bool add)
        {
            List<string> files = DesktopConfigPaths();
            if (files.Count == 0) throw new AiError("Claude Desktop 설정 폴더를 찾지 못했어요. Claude Desktop을 한 번 켠 뒤 다시 해 보세요.\n설정에 넣을 내용을 클립보드에 넣었어요.");
            // 먼저 모두 읽어 본다(하나라도 못 읽으면 아무것도 바꾸지 않는다)
            List<Dictionary<string, object>> cfgs = new List<Dictionary<string, object>>();
            foreach (string f in files) cfgs.Add(ReadConfig(f));

            List<string> changed = new List<string>();
            for (int i = 0; i < files.Count; i++)
            {
                Dictionary<string, object> cfg = cfgs[i];
                object mso;
                Dictionary<string, object> ms = cfg.TryGetValue("mcpServers", out mso) ? mso as Dictionary<string, object> : null;
                if (add)
                {
                    Dictionary<string, object> entry = new Dictionary<string, object>();
                    entry["command"] = exe;
                    entry["args"] = new List<object> { "--mcp" };
                    object cur;
                    if (ms != null && ms.TryGetValue(Ai.ServerName, out cur) && Ai.Write(cur, false) == Ai.Write(entry, false)) continue;
                    if (ms == null) { ms = new Dictionary<string, object>(); cfg["mcpServers"] = ms; }
                    ms[Ai.ServerName] = entry;
                }
                else
                {
                    if (ms == null || !ms.ContainsKey(Ai.ServerName)) continue;
                    ms.Remove(Ai.ServerName);
                }
                string dir = Path.GetDirectoryName(files[i]);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(files[i])) File.Copy(files[i], files[i] + ".weplay-backup", true);
                File.WriteAllText(files[i], Ai.Write(cfg, true) + "\n", new UTF8Encoding(false));
                changed.Add(files[i]);
            }
            if (changed.Count == 0) return add ? "=Claude Desktop에는 이미 연결돼 있어요." : "=Claude Desktop에는 연결이 없었어요.";
            return (add ? "+Claude Desktop에 연결했어요. Claude Desktop을 완전히 끄고 다시 켜면 weplay 도구를 쓸 수 있어요.\n(고친 파일: " : "+Claude Desktop에서 weplay 연결을 뺐어요. (고친 파일: ") + string.Join(", ", changed.ToArray()) + ")";
        }
    }
}
