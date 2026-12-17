// 설치·지우기 — 설치 파일(Setup.cs)과 weplay.exe -uninstall이 함께 쓴다.
// 관리자 권한 없이 사용자 계정에만 설치한다: %LOCALAPPDATA%\Programs\weplay
// 동영상 확장자의 '연결 프로그램' 목록에만 넣고, 기본 앱을 억지로 바꾸지 않는다.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WePlay
{
    public static class Install
    {
        public const string Publisher = "WENIV Corp.";
        public const string ProgId = "weplay.video";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\weplay";
        const string CapKey = @"Software\weplay\Capabilities";

        public static readonly string[] AssocExts = {
            ".mp4", ".m4v", ".mkv", ".webm", ".avi", ".mov", ".wmv", ".flv", ".ts", ".m2ts", ".mts",
            ".mpg", ".mpeg", ".3gp", ".ogv", ".vob" };

        static string LocalAppData { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        public static string Dir { get { return Path.Combine(Path.Combine(LocalAppData, "Programs"), "weplay"); } }
        public static string ExePath { get { return Path.Combine(Dir, "weplay.exe"); } }
        public static string MpvDir { get { return Path.Combine(Dir, "mpv"); } }
        public static string DataDir { get { return Path.Combine(LocalAppData, "weplay"); } }
        public static string StartMenuLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "weplay.lnk"); } }
        public static string DesktopLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "weplay.lnk"); } }

        [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        // 떠 있는 weplay(와 그 mpv)를 끝낸다. 파일을 바꾸려고.
        public static void StopRunning()
        {
            int me = Process.GetCurrentProcess().Id;
            List<Process> others = new List<Process>();
            foreach (Process p in Process.GetProcessesByName("weplay"))
                if (p.Id != me) others.Add(p);
            foreach (Process p in others)
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow();
                    if (!p.WaitForExit(5000)) { p.Kill(); p.WaitForExit(3000); }
                }
                catch { }
            }
            // weplay가 끝나면 mpv도 따라 끝나지만(작업 개체), 설치 폴더의 mpv가 남았으면 끝낸다
            foreach (Process p in Process.GetProcessesByName("mpv"))
            {
                try
                {
                    string f = p.MainModule.FileName;
                    if (f.StartsWith(Dir, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(3000); }
                }
                catch { }
            }
        }

        public static void CreateShortcut(string link, string target)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            try
            {
                object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { link });
                try
                {
                    Type lt = lnk.GetType();
                    lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
                    lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(target) });
                    lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
                    lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "weplay - 배속이 편한 동영상 플레이어" });
                    lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
                }
                finally { Marshal.ReleaseComObject(lnk); }
            }
            finally { Marshal.ReleaseComObject(shell); }
        }

        // 설정 > 앱에 보이게 등록한다
        public static void Register(string version)
        {
            long size = 0;
            foreach (string f in Directory.GetFiles(Dir, "*", SearchOption.AllDirectories))
                try { size += new FileInfo(f).Length; } catch { }
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "weplay");
                k.SetValue("DisplayVersion", version);
                k.SetValue("Publisher", Publisher);
                k.SetValue("DisplayIcon", ExePath + ",0");
                k.SetValue("InstallLocation", Dir);
                k.SetValue("UninstallString", "\"" + ExePath + "\" -uninstall");
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("EstimatedSize", (int)Math.Max(1, size / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // 동영상 파일의 '연결 프로그램'에 weplay를 넣는다 (기본 앱은 사용자가 고른다)
        public static void RegisterOpenWith()
        {
            string cmd = "\"" + ExePath + "\" \"%1\"";
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId))
            {
                k.SetValue("", "동영상 (weplay)");
                k.SetValue("FriendlyTypeName", "동영상 (weplay)");
                using (RegistryKey i = k.CreateSubKey("DefaultIcon")) i.SetValue("", ExePath + ",0");
                using (RegistryKey c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", cmd);
            }
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\weplay.exe"))
            {
                k.SetValue("FriendlyAppName", "weplay");
                using (RegistryKey c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", cmd);
                using (RegistryKey s = k.CreateSubKey("SupportedTypes"))
                    foreach (string e in AssocExts) s.SetValue(e, "");
            }
            using (RegistryKey cap = Registry.CurrentUser.CreateSubKey(CapKey))
            {
                cap.SetValue("ApplicationName", "weplay");
                cap.SetValue("ApplicationDescription", "배속이 편한 가벼운 동영상 플레이어");
                cap.SetValue("ApplicationIcon", ExePath + ",0");
                using (RegistryKey fa = cap.CreateSubKey("FileAssociations"))
                    foreach (string e in AssocExts) fa.SetValue(e, ProgId);
            }
            using (RegistryKey ra = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
                ra.SetValue("weplay", CapKey);
            foreach (string e in AssocExts)
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + e + @"\OpenWithProgids"))
                    k.SetValue(ProgId, new byte[0], RegistryValueKind.None);
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);   // SHCNE_ASSOCCHANGED
        }

        public static void UnregisterOpenWith()
        {
            foreach (string e in AssocExts)
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + e + @"\OpenWithProgids", true))
                        if (k != null) k.DeleteValue(ProgId, false);
                }
                catch { }
            }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + ProgId, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\weplay.exe", false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\weplay", false); } catch { }
            try
            {
                using (RegistryKey ra = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true))
                    if (ra != null) ra.DeleteValue("weplay", false);
            }
            catch { }
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        // 설정 > 앱 > weplay > 제거 에서 불린다 (weplay.exe -uninstall)
        public static void Uninstall()
        {
            if (MessageBox.Show("weplay를 지울까요?", "weplay 지우기", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            StopRunning();
            UnregisterOpenWith();
            TryDelete(StartMenuLink);
            TryDelete(DesktopLink);
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            // 설정·보던 자리 기록뿐이라 묻지 않고 지운다
            try { if (Directory.Exists(DataDir)) Directory.Delete(DataDir, true); } catch { }
            try { if (Directory.Exists(MpvDir)) Directory.Delete(MpvDir, true); } catch { }
            TryDelete(Path.Combine(Dir, "THIRD-PARTY-NOTICES.txt"));
            TryDelete(Path.Combine(Dir, "LICENSE.txt"));

            // 지금 돌고 있는 exe는 바로 못 지우니, 끝난 뒤 cmd가 지운다
            string exe = Application.ExecutablePath;
            if (string.Equals(Path.GetDirectoryName(exe), Dir, StringComparison.OrdinalIgnoreCase))
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe",
                    "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + exe + "\" & rmdir /s /q \"" + Dir + "\"");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                try { Process.Start(psi); } catch { }
            }
            MessageBox.Show("weplay를 지웠어요.", "weplay 지우기", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
