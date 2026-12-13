// GravSwitch süreç denetimi — Antigravity'yi bulma, nazikçe kapatma ve yeniden başlatma.
// .NET Framework 4.x / C# 5 uyumlu (csc.exe ile derlenir).

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GravSwitch
{
    internal sealed class ProcessEntry
    {
        public int Id;
        public string Name;
        public string ImagePath;
        public IntPtr MainWindowHandle;
    }

    internal interface IProcessController
    {
        string FindAntigravityExe();
        bool StopAntigravity(Action<string> onProgress, out string error);
        bool LaunchAntigravity(string exePath, out string error);
    }

    internal sealed class WinProcessController : IProcessController
    {
        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const int GracefulWaitMs = 5000;
        private const int KillWaitMs = 5000;
        private const int PollIntervalMs = 200;
        private const int LaunchVerifyMs = 400;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(
            IntPtr hProcess, uint flags, StringBuilder exeName, ref uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        internal static bool IsTargetProcess(string processName, string imagePath)
        {
            if (string.IsNullOrEmpty(processName))
                return false;

            if (string.Equals(processName, "Antigravity", StringComparison.OrdinalIgnoreCase))
                return true;

            if (processName.StartsWith("language_server", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(imagePath) &&
                imagePath.IndexOf("\\Antigravity\\", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        private static string TryGetProcessImagePath(int processId)
        {
            IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (handle == IntPtr.Zero)
                return null;

            try
            {
                StringBuilder buffer = new StringBuilder(1024);
                uint size = (uint)buffer.Capacity;
                if (QueryFullProcessImageNameW(handle, 0, buffer, ref size) && size > 0)
                    return buffer.ToString();
                return null;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        private static List<ProcessEntry> GetTargetProcesses(bool includeWindowHandles)
        {
            List<ProcessEntry> targets = new List<ProcessEntry>();
            int currentPid;
            using (Process self = Process.GetCurrentProcess())
                currentPid = self.Id;

            Process[] all = Process.GetProcesses();
            foreach (Process proc in all)
            {
                try
                {
                    if (proc.Id == currentPid)
                        continue;

                    string name = proc.ProcessName;
                    string imagePath = null;
                    if (name.StartsWith("language_server", StringComparison.OrdinalIgnoreCase))
                        imagePath = TryGetProcessImagePath(proc.Id);

                    if (IsTargetProcess(name, imagePath))
                    {
                        ProcessEntry entry = new ProcessEntry();
                        entry.Id = proc.Id;
                        entry.Name = name;
                        entry.ImagePath = imagePath;
                        if (includeWindowHandles)
                        {
                            try { entry.MainWindowHandle = proc.MainWindowHandle; }
                            catch (Exception) { entry.MainWindowHandle = IntPtr.Zero; }
                        }
                        targets.Add(entry);
                    }
                }
                catch (Exception)
                {
                    // Süreç numaralandırma sırasında kapanmış olabilir.
                }
                finally
                {
                    proc.Dispose();
                }
            }

            return targets;
        }

        private static List<ProcessEntry> WaitUntilTargetsExit(int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (true)
            {
                int remainingMs = timeoutMs - (int)sw.ElapsedMilliseconds;
                if (remainingMs > 0)
                    Thread.Sleep(Math.Min(PollIntervalMs, remainingMs));

                List<ProcessEntry> current = GetTargetProcesses(false);
                if (current.Count == 0 || sw.ElapsedMilliseconds >= timeoutMs)
                    return current;
            }
        }

        public string FindAntigravityExe()
        {
            Process[] running = Process.GetProcessesByName("Antigravity");
            string found = null;
            foreach (Process proc in running)
            {
                try
                {
                    if (found == null)
                    {
                        string path = TryGetProcessImagePath(proc.Id);
                        if (!string.IsNullOrEmpty(path) && File.Exists(path))
                            found = path;
                    }
                }
                catch (Exception) { }
                finally
                {
                    proc.Dispose();
                }
            }
            if (found != null)
                return found;

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");

            string[] candidates = new string[]
            {
                string.IsNullOrEmpty(localAppData) ? null : Path.Combine(localAppData, "Programs", "Antigravity", "Antigravity.exe"),
                string.IsNullOrEmpty(programFiles) ? null : Path.Combine(programFiles, "Antigravity", "Antigravity.exe"),
                string.IsNullOrEmpty(programFilesX86) ? null : Path.Combine(programFilesX86, "Antigravity", "Antigravity.exe")
            };

            foreach (string candidate in candidates)
            {
                if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate))
                    return candidate;
            }

            return null;
        }

        public bool StopAntigravity(Action<string> onProgress, out string error)
        {
            error = null;
            List<ProcessEntry> targets = GetTargetProcesses(true);
            if (targets.Count == 0)
                return true;

            if (onProgress != null)
                onProgress("Antigravity nazikçe kapatılıyor (" + targets.Count + " süreç)...");

            bool sentClose = false;
            foreach (ProcessEntry entry in targets)
            {
                if (!string.Equals(entry.Name, "Antigravity", StringComparison.OrdinalIgnoreCase) ||
                    entry.MainWindowHandle == IntPtr.Zero)
                    continue;

                try
                {
                    using (Process proc = Process.GetProcessById(entry.Id))
                    {
                        if (proc.CloseMainWindow())
                            sentClose = true;
                    }
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            }

            List<ProcessEntry> remaining = sentClose
                ? WaitUntilTargetsExit(GracefulWaitMs)
                : GetTargetProcesses(false);

            if (remaining.Count == 0)
                return true;

            if (onProgress != null)
                onProgress("Kalan süreçler sonlandırılıyor (" + remaining.Count + ")...");

            List<string> killErrors = new List<string>();
            foreach (ProcessEntry entry in remaining)
            {
                try
                {
                    using (Process proc = Process.GetProcessById(entry.Id))
                        proc.Kill();
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                catch (Exception ex)
                {
                    killErrors.Add(entry.Name + " (" + entry.Id + "): " + ex.Message);
                }
            }

            List<ProcessEntry> left = WaitUntilTargetsExit(KillWaitMs);
            if (left.Count == 0)
                return true;

            StringBuilder sb = new StringBuilder();
            sb.Append(left.Count + " süreç kapanmadı: ");
            for (int i = 0; i < left.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(left[i].Name + "#" + left[i].Id);
            }
            if (killErrors.Count > 0)
                sb.Append(" [" + string.Join("; ", killErrors.ToArray()) + "]");

            error = sb.ToString();
            return false;
        }

        public bool LaunchAntigravity(string exePath, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            {
                error = "Antigravity.exe bulunamadı.";
                return false;
            }

            try
            {
                ProcessStartInfo info = new ProcessStartInfo(exePath);
                info.UseShellExecute = false;
                string dir = Path.GetDirectoryName(exePath);
                if (!string.IsNullOrEmpty(dir))
                    info.WorkingDirectory = dir;

                using (Process proc = Process.Start(info))
                {
                    if (proc == null)
                    {
                        error = "Süreç başlatılamadı.";
                        return false;
                    }
                    if (proc.WaitForExit(LaunchVerifyMs) && proc.ExitCode != 0)
                    {
                        error = "Antigravity beklenmedik şekilde kapandı (çıkış kodu " + proc.ExitCode + ").";
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
