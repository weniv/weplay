// weplay 설치 파일. 서명한 weplay.exe와 mpv(압축)를 리소스로 품고 있다가 사용자 계정에 설치한다.
// 만들기: tools\release.ps1 (버전은 WePlay.cs의 App.Version에서 가져와 SetupInfo로 넣는다)

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace WePlay
{
    public class SetupForm : Form
    {
        readonly CheckBox desktop, openWith;
        readonly Button installBtn, cancelBtn;
        readonly Label status;
        readonly float scale;

        int S(float v) { return (int)Math.Round(v * scale); }

        public SetupForm()
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = Math.Max(1f, g.DpiX / 96f);
            string family = "Malgun Gothic";
            using (Font probe = new Font("Pretendard", 9f)) if (probe.Name == "Pretendard") family = "Pretendard";
            Font font = new Font(family, 9.5f), small = new Font(family, 8.5f), title = new Font(family, 14f, FontStyle.Bold);

            Text = "weplay 설치";
            AutoScaleMode = AutoScaleMode.None;
            Font = font;
            BackColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(480), S(290));
            Icon icon = LoadIcon(new Size(32, 32));
            if (icon != null) Icon = icon;

            PictureBox logo = new PictureBox();
            logo.Bounds = new Rectangle(S(24), S(24), S(48), S(48));
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            Icon big = LoadIcon(new Size(256, 256));
            if (big != null) logo.Image = big.ToBitmap();
            Controls.Add(logo);

            Label name = new Label();
            name.Text = "weplay " + SetupInfo.Version;
            name.Font = title;
            name.AutoSize = true;
            name.Location = new Point(S(88), S(24));
            Controls.Add(name);

            Label about = new Label();
            about.Text = "배속이 편한 가벼운 동영상 플레이어예요.";
            about.ForeColor = Color.FromArgb(90, 96, 106);
            about.AutoEllipsis = true;
            about.Bounds = new Rectangle(S(90), S(58), S(366), S(24));
            Controls.Add(about);

            Label where = new Label();
            where.Text = "설치 위치  " + Install.Dir;
            where.Font = small;
            where.ForeColor = Color.FromArgb(112, 118, 128);
            where.AutoEllipsis = true;
            where.Bounds = new Rectangle(S(24), S(100), S(432), S(20));
            Controls.Add(where);

            desktop = new CheckBox();
            desktop.Text = "바탕 화면에 바로 가기 만들기";
            desktop.Checked = true;
            desktop.AutoSize = true;
            desktop.Location = new Point(S(24), S(132));
            Controls.Add(desktop);

            openWith = new CheckBox();
            openWith.Text = "동영상 파일의 '연결 프로그램'에 weplay 넣기";
            openWith.Checked = true;
            openWith.AutoSize = true;
            openWith.Location = new Point(S(24), S(162));
            Controls.Add(openWith);

            status = new Label();
            status.Font = small;
            status.ForeColor = Color.FromArgb(112, 118, 128);
            status.Bounds = new Rectangle(S(24), S(204), S(432), S(20));
            Controls.Add(status);

            installBtn = new Button();
            installBtn.Text = "설치";
            installBtn.Bounds = new Rectangle(S(260), S(240), S(100), S(32));
            installBtn.Click += delegate { DoInstall(); };
            Controls.Add(installBtn);
            AcceptButton = installBtn;

            cancelBtn = new Button();
            cancelBtn.Text = "취소";
            cancelBtn.Bounds = new Rectangle(S(368), S(240), S(88), S(32));
            cancelBtn.Click += delegate { Close(); };
            Controls.Add(cancelBtn);
            CancelButton = cancelBtn;
        }

        static Icon LoadIcon(Size size)
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("weplay.ico"))
                    return s == null ? null : new Icon(s, size);
            }
            catch { return null; }
        }

        static Stream Res(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        // 임시 이름으로 쓴 뒤 바꿔 끼운다 (막 끈 프로그램이 파일을 놓을 때까지 조금 기다린다)
        static void Put(string target, Stream src, bool gz)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string tmp = target + ".new";
            using (Stream s = gz ? (Stream)new GZipStream(src, CompressionMode.Decompress) : src)
            using (FileStream fs = File.Create(tmp))
                s.CopyTo(fs, 1 << 20);
            for (int i = 0; ; i++)
            {
                try
                {
                    if (File.Exists(target)) File.Delete(target);
                    break;
                }
                catch (Exception)
                {
                    if (i >= 20) throw;
                    Thread.Sleep(250);
                }
            }
            File.Move(tmp, target);
        }

        void DoInstall()
        {
            installBtn.Enabled = false;
            cancelBtn.Enabled = false;
            UseWaitCursor = true;
            status.Text = "설치하고 있어요…";
            Application.DoEvents();
            try
            {
                Install.StopRunning();
                Directory.CreateDirectory(Install.Dir);
                Put(Install.ExePath, Res("weplay.exe"), false);
                Put(Path.Combine(Install.MpvDir, "mpv.exe"), Res("mpv.exe.gz"), true);
                Put(Path.Combine(Path.Combine(Install.MpvDir, "mpv"), "fonts.conf"), Res("fonts.conf"), false);
                Put(Path.Combine(Install.Dir, "THIRD-PARTY-NOTICES.txt"), Res("THIRD-PARTY-NOTICES.txt"), false);
                Put(Path.Combine(Install.Dir, "LICENSE.txt"), Res("LICENSE.txt"), false);

                Install.CreateShortcut(Install.StartMenuLink, Install.ExePath);
                if (desktop.Checked) Install.CreateShortcut(Install.DesktopLink, Install.ExePath);
                else if (File.Exists(Install.DesktopLink)) File.Delete(Install.DesktopLink);
                if (openWith.Checked) Install.RegisterOpenWith();
                else Install.UnregisterOpenWith();
                Install.Register(SetupInfo.Version);
            }
            catch (Exception ex)
            {
                UseWaitCursor = false;
                status.Text = "";
                MessageBox.Show(this, "설치하지 못했어요.\n" + ex.Message, "weplay 설치", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                installBtn.Enabled = true;
                cancelBtn.Enabled = true;
                return;
            }

            try { Process.Start(Install.ExePath); } catch { }
            Close();
        }
    }

    public static class SetupProgram
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        public static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            SetupForm f = new SetupForm();
            // 시험용: -silent면 묻지 않고 설치만 한다 (tools\smoke-install.ps1)
            foreach (string a in args)
                if (a == "-silent") { f.Load += delegate { f.BeginInvoke(new Action(delegate { f.AcceptButton.PerformClick(); })); }; }
            Application.Run(f);
        }
    }
}
