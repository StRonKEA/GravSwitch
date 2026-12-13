using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace GravSwitch
{
    internal static class Program
    {
        private const int SwRestore = 9;

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowW(string className, string windowName);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int cmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [STAThread]
        private static void Main()
        {
            EnableDpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                HandleFatal(e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                HandleFatal(e.ExceptionObject as Exception);
            };

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "GravSwitch_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    if (!FocusExistingInstance())
                    {
                        MessageBox.Show("GravSwitch zaten açık.", "GravSwitch",
                                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    return;
                }

                MainForm form;
                try
                {
                    form = new MainForm();
                }
                catch (Exception ex)
                {
                    HandleFatal(ex);
                    return;
                }

                if (Environment.GetEnvironmentVariable("GRAVSWITCH_SMOKE") == "1")
                {
                    System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
                    timer.Interval = 1200;
                    timer.Tick += delegate { timer.Stop(); form.Close(); };
                    timer.Start();
                }
                Application.Run(form);
            }
        }

        private static bool FocusExistingInstance()
        {
            try
            {
                IntPtr hwnd = FindWindowW(null, MainForm.WindowTitle);
                if (hwnd == IntPtr.Zero)
                    return false;

                if (IsIconic(hwnd))
                    ShowWindow(hwnd, SwRestore);
                SetForegroundWindow(hwnd);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void EnableDpi()
        {
            try
            {
                // PER_MONITOR_AWARE_V2 (Windows 10 1703+)
                if (SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    return;
            }
            catch (Exception) { }

            try { SetProcessDPIAware(); }
            catch (Exception) { }
        }

        private static void HandleFatal(Exception exception)
        {
            try
            {
                string detail = exception == null ? "Bilinmeyen hata" : exception.Message;
                MessageBox.Show("Beklenmeyen bir hata oluştu."
                                + Environment.NewLine + Environment.NewLine + detail,
                                "GravSwitch", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception) { }
        }
    }
}
