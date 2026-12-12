// Windows shell for the offline UI review. No recorder, login service or local web server.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("Live Downloader · 交互预览")]
[assembly: AssemblyProduct("Live Downloader Preview")]
[assembly: AssemblyVersion("0.1.2.0")]

namespace LiveDownloader.Review
{
    internal class Preview : Form
    {
        private const string Caption = "Live Downloader · 离线交互预览（模拟录制）";
        private readonly WebView2 view = new WebView2();
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly HashSet<string> allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly string root;
        private readonly string document;
        private readonly string embeddedUri;

        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "LiveDownloader", "Preview", "WebView2");
                using (var window = new Preview(Folders.InitialDirectory(), profile))
                    Application.Run(window);
            }
            catch (Exception)
            {
                MessageBox.Show("无法启动预览。请完整解压 Windows x64 验证包，也可打开同目录的 Preview.html。",
                    Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        internal Preview(string initialDirectory, string profile)
        {
            root = initialDirectory;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Preview.html"))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                document = reader.ReadToEnd().Replace("<head>",
                    "<head><meta name=\"preview-root\" content=\"" + WebUtility.HtmlEncode(root) + "\">");
            // NavigationStarting can receive the data URI underlying NavigateToString.
            embeddedUri = "data:text/html;charset=utf-8;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(document));

            Text = Caption;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = Color.FromArgb(16, 18, 22);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(1320, 880);
            MinimumSize = new Size(680, 510);
            WindowState = FormWindowState.Maximized;
            view.Dock = DockStyle.Fill;
            view.DefaultBackgroundColor = BackColor;
            view.CreationProperties = new CoreWebView2CreationProperties
            {
                UserDataFolder = profile,
                IsInPrivateModeEnabled = true
            };
            Controls.Add(view);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                await view.EnsureCoreWebView2Async(null);
                if (IsDisposed) return;
                var web = view.CoreWebView2;
                view.AllowExternalDrop = false;
                web.Settings.AreHostObjectsAllowed = false;
                web.Settings.AreDefaultContextMenusEnabled = false;
                web.Settings.AreDefaultScriptDialogsEnabled = false;
                web.Settings.AreDevToolsEnabled = false;
                web.Settings.IsStatusBarEnabled = false;
                web.Settings.AreBrowserAcceleratorKeysEnabled = false;
                web.NewWindowRequested += (s, a) => a.Handled = true;
                web.PermissionRequested += (s, a) => a.State = CoreWebView2PermissionState.Deny;
                web.DownloadStarting += (s, a) => a.Cancel = true;
                web.NavigationStarting += (s, a) => a.Cancel = !IsPreview(a.Uri);
                web.FrameNavigationStarting += (s, a) => a.Cancel = true;
                web.WebMessageReceived += Receive;
                LoadPreview();
            }
            catch (Exception)
            {
                if (IsDisposed || Disposing) return;
                MessageBox.Show(this, "无法初始化 Windows WebView2，请打开同目录的 Preview.html 浏览界面。",
                    Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Close();
            }
        }

        private bool IsPreview(string source)
        {
            return source == "about:blank" || source == embeddedUri;
        }

        private void LoadPreview()
        {
            allowed.Clear();
            allowed.Add(root);
            view.CoreWebView2.NavigateToString(document);
        }

        // Only the embedded document runs here. Never load HTML supplied by the caller.
        private void Receive(object sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            if (!IsPreview(args.Source) || !IsPreview(view.CoreWebView2.Source)) return;
            string payload = args.WebMessageAsJson;
            if (payload.Length > 1048576) return;
            // Return from the WebView2 callback before entering a native modal dialog.
            BeginInvoke((Action)delegate
            {
                if (IsDisposed || Disposing || !IsPreview(view.CoreWebView2.Source)) return;
                try
                {
                    var request = json.Deserialize<PreviewMessage>(payload);
                    if (request != null) HandleRequest(request);
                }
                catch (Exception)
                {
                    Error("操作未完成。请检查所选位置是否可用，或换一个本地目录。");
                }
            });
        }

        private void Send(object message)
        {
            if (!IsDisposed && IsPreview(view.CoreWebView2.Source))
                view.CoreWebView2.PostWebMessageAsJson(json.Serialize(message));
        }

        private void Error(string message)
        {
            Send(new { action = "error", message = message });
        }

        private void HandleRequest(PreviewMessage request)
        {
            switch (request.action)
            {
                case "reset":
                    LoadPreview();
                    break;
                case "pick":
                    if (request.field != "directory" && request.field != "temporary-directory") return;
                    string start = allowed.Contains(request.path) && Folders.IsLocal(request.path)
                        ? request.path : root;
                    string selected = ChooseDirectory(start);
                    if (selected == null) return;
                    if (!Folders.IsLocal(selected))
                    {
                        Error("请选择可访问的本地磁盘或移动盘目录。");
                        return;
                    }
                    allowed.Add(selected);
                    Send(new { action = "picked", field = request.field, path = selected });
                    break;
                case "open":
                    if (!allowed.Contains(request.path) || !Folders.IsLocal(request.path))
                    {
                        Error("该目录不可用，请重新选择保存位置。");
                        return;
                    }
                    OpenDirectory(request.path);
                    break;
                case "save-raw":
                case "save-filtered":
                    if (String.IsNullOrEmpty(request.text)) return;
                    bool raw = request.action == "save-raw";
                    string path = ChooseLogFile(raw);
                    if (path == null) return;
                    if (!String.Equals(Path.GetExtension(path), ".log", StringComparison.OrdinalIgnoreCase))
                    {
                        Error("请选择扩展名为 .log 的文件。");
                        return;
                    }
                    File.WriteAllText(path, request.text, new UTF8Encoding(true));
                    Send(new { action = "saved", message = raw ? "原始日志已导出" : "筛选日志已导出" });
                    break;
            }
        }

        protected virtual string ChooseDirectory(string start)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择之后开始录制的保存目录";
                dialog.SelectedPath = start;
                dialog.ShowNewFolderButton = true;
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
            }
        }

        protected virtual void OpenDirectory(string folder)
        {
            // A selected, existing local directory only. No command or program name from the page.
            using (Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true, Verb = "open" })) { }
        }

        protected virtual string ChooseLogFile(bool raw)
        {
            using (var dialog = new SaveFileDialog())
            {
                dialog.Title = raw ? "导出原始日志" : "导出筛选日志";
                dialog.FileName = raw ? "Live-Downloader-raw.log" : "Live-Downloader-demo.log";
                dialog.Filter = "日志文件 (*.log)|*.log";
                dialog.DefaultExt = "log";
                dialog.OverwritePrompt = true;
                dialog.RestoreDirectory = true;
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
            }
        }
    }

    internal sealed class PreviewMessage
    {
        public string action { get; set; }
        public string field { get; set; }
        public string path { get; set; }
        public string text { get; set; }
    }

    internal static class Folders
    {
        internal static bool IsLocal(string path)
        {
            if (String.IsNullOrEmpty(path) || path.Length < 3 || path.Length > 240 ||
                path[1] != ':' || path[2] != '\\' || !Char.IsLetter(path[0])) return false;
            var drive = new DriveInfo(path.Substring(0, 3));
            return (drive.DriveType == DriveType.Fixed || drive.DriveType == DriveType.Removable ||
                    drive.DriveType == DriveType.Ram) && Directory.Exists(path);
        }

        internal static string InitialDirectory()
        {
            foreach (var folder in new[] { Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyDocuments,
                                          Environment.SpecialFolder.UserProfile })
            {
                string path = Environment.GetFolderPath(folder);
                if (IsLocal(path)) return path;
            }
            return Path.GetPathRoot(Environment.SystemDirectory);
        }
    }
}
