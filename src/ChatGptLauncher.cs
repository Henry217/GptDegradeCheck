using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using static GptDegradeCheck.Lang;

namespace GptDegradeCheck
{
    public sealed class ChatGptInstall
    {
        public string Aumid;          // Store (MSIX) app id, e.g. OpenAI.ChatGPT-Desktop_xxx!ChatGPT
        public string ExePath;        // direct exe path (non-Store installs, or Store fallback)
        public string Display;
        public override string ToString() => Display;
    }

    public static class ChatGptLauncher
    {
        static readonly string[] ProcessNames = { "ChatGPT" };

        public static List<ChatGptInstall> FindInstalls(Action<string> log)
        {
            var list = new List<ChatGptInstall>();

            // 1) Microsoft Store / MSIX package. Newer builds ship ChatGPT.exe inside the "OpenAI.Codex"
            //    package, so match on the executable name instead of relying on the package name alone.
            try
            {
                const string ps =
                    "$ErrorActionPreference='SilentlyContinue';" +
                    "Get-AppxPackage | Where-Object { $_.Name -like '*ChatGPT*' -or $_.Name -like 'OpenAI.*' } | ForEach-Object {" +
                    " $p=$_; $m=Get-AppxPackageManifest $p;" +
                    " foreach($a in $m.Package.Applications.Application){" +
                    "  if(-not $a.Executable -or (Split-Path $a.Executable -Leaf) -ne 'ChatGPT.exe'){ continue };" +
                    "  $exe = Join-Path $p.InstallLocation $a.Executable;" +
                    "  Write-Output ($p.PackageFamilyName + '!' + $a.Id + '|' + $exe + '|' + $p.Version) } }";
                string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes("[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + ps));
                var psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8,
                };
                using (var p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(20000);
                    foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var parts = line.Split('|');
                        if (parts.Length < 2 || !parts[0].Contains("!")) continue;
                        list.Add(new ChatGptInstall
                        {
                            Aumid = parts[0].Trim(),
                            ExePath = parts[1].Trim(),
                            Display = T("Store app ", "商店版 ") + (parts.Length > 2 ? parts[2].Trim() + "  " : "") + parts[0].Trim(),
                        });
                    }
                }
            }
            catch (Exception ex) { log?.Invoke(T("Failed to query Store apps: ", "查询商店应用失败：") + ex.Message); }

            // 2) Classic installer locations
            var candidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ChatGPT", "ChatGPT.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChatGPT", "ChatGPT.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ChatGPT", "ChatGPT.exe"),
            };
            foreach (var c in candidates)
                if (File.Exists(c) && !list.Any(i => string.Equals(i.ExePath, c, StringComparison.OrdinalIgnoreCase)))
                    list.Add(new ChatGptInstall { ExePath = c, Display = T("Installed ", "本地安装 ") + c });

            return list;
        }

        public static Process[] RunningProcesses() =>
            ProcessNames.SelectMany(n => Process.GetProcessesByName(n)).ToArray();

        public static void KillRunning(Action<string> log)
        {
            var procs = RunningProcesses();
            if (procs.Length == 0) return;
            log?.Invoke(T($"Closing {procs.Length} ChatGPT process(es)…", $"正在关闭 {procs.Length} 个 ChatGPT 进程…"));
            foreach (var p in procs)
            {
                try { p.Kill(); } catch { }
            }
            var deadline = DateTime.Now.AddSeconds(10);
            while (DateTime.Now < deadline && RunningProcesses().Length > 0) Thread.Sleep(200);
            Thread.Sleep(500);
        }

        public static void Launch(ChatGptInstall inst, string args, Action<string> log)
        {
            if (!string.IsNullOrEmpty(inst.Aumid))
            {
                try
                {
                    var mgr = (IApplicationActivationManager)new ApplicationActivationManager();
                    mgr.ActivateApplication(inst.Aumid, args, ActivateOptions.None, out uint pid);
                    log?.Invoke(T($"Started ChatGPT through Store app activation (PID {pid})", $"已通过商店应用激活启动 ChatGPT（PID {pid}）"));
                    return;
                }
                catch (Exception ex)
                {
                    log?.Invoke(T("Launch by AUMID failed: ", "通过 AUMID 启动失败：") + ex.Message + T(", trying to run the exe directly…", "，尝试直接运行 exe…"));
                }
            }
            if (string.IsNullOrEmpty(inst.ExePath) || !File.Exists(inst.ExePath))
                throw new InvalidOperationException(T("ChatGPT executable not found", "找不到 ChatGPT 可执行文件"));
            var psi = new ProcessStartInfo(inst.ExePath, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(inst.ExePath) };
            psi.EnvironmentVariables["WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS"] = args;
            Process.Start(psi);
            log?.Invoke(T("Started ", "已启动 ") + inst.ExePath);
        }

        /// <summary>Guess whether the app is Electron or WebView2 by looking at files next to the exe.</summary>
        public static string DetectTech(ChatGptInstall inst)
        {
            try
            {
                if (string.IsNullOrEmpty(inst.ExePath)) return T("Unknown", "未知");
                string dir = Path.GetDirectoryName(inst.ExePath);
                if (!Directory.Exists(dir)) return T("Unknown (cannot read the install folder)", "未知（无法读取安装目录）");
                bool asar = File.Exists(Path.Combine(dir, "resources", "app.asar")) || Directory.Exists(Path.Combine(dir, "resources", "app"));
                bool pak = File.Exists(Path.Combine(dir, "chrome_100_percent.pak")) || File.Exists(Path.Combine(dir, "resources.pak"));
                bool wv2 = Directory.GetFiles(dir, "WebView2Loader.dll", SearchOption.AllDirectories).Length > 0
                        || Directory.GetFiles(dir, "Microsoft.Web.WebView2*.dll", SearchOption.AllDirectories).Length > 0;
                if (asar || pak) return "Electron";
                if (wv2) return "WebView2";
                return T("Unknown (neither Electron nor WebView2)", "未知（既不像 Electron 也不像 WebView2）");
            }
            catch (Exception ex) { return T("Unknown (", "未知（") + ex.Message + T(")", "）"); }
        }

        /// <summary>Command lines of running ChatGPT processes (to verify our switches arrived).</summary>
        public static List<string> CommandLines()
        {
            var r = new List<string>();
            try
            {
                using (var q = new System.Management.ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE Name='ChatGPT.exe'"))
                    foreach (System.Management.ManagementObject o in q.Get())
                        r.Add(o["CommandLine"] as string ?? "");
            }
            catch { }
            return r;
        }

        const string Wv2PolicyKey = @"Software\Policies\Microsoft\Edge\WebView2\AdditionalBrowserArguments";

        /// <summary>
        /// For WebView2-based builds: pass browser switches through the official WebView2 policy
        /// (or the WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS user env var). Returns a cleanup action.
        /// </summary>
        public static Action ApplyWebView2Args(string exeName, string args, Action<string> log)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Wv2PolicyKey))
                {
                    k.SetValue(exeName, args, RegistryValueKind.String);
                    log?.Invoke(T("WebView2 browser-arguments policy written (for WebView2 builds of ChatGPT; removed automatically)", "已写入 WebView2 启动参数策略（用于 WebView2 版 ChatGPT，退出时自动清除）"));
                    return () => { try { using (var k2 = Registry.CurrentUser.OpenSubKey(Wv2PolicyKey, true)) k2?.DeleteValue(exeName, false); } catch { } };
                }
            }
            catch (Exception ex)
            {
                log?.Invoke(T("Failed to write the WebView2 policy (", "写入 WebView2 策略失败（") + ex.Message + T("), using a user environment variable instead", "），改用用户环境变量"));
            }
            try
            {
                using (var env = Registry.CurrentUser.OpenSubKey("Environment", true))
                {
                    var old = env.GetValue("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                    env.SetValue("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", args, RegistryValueKind.String);
                    BroadcastEnv();
                    return () =>
                    {
                        try
                        {
                            using (var e2 = Registry.CurrentUser.OpenSubKey("Environment", true))
                            {
                                if (old == null) e2.DeleteValue("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", false);
                                else e2.SetValue("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", old, RegistryValueKind.String);
                            }
                            BroadcastEnv();
                        }
                        catch { }
                    };
                }
            }
            catch (Exception ex) { log?.Invoke(T("Failed to set the environment variable: ", "设置环境变量失败：") + ex.Message); return () => { }; }
        }

        static void BroadcastEnv()
        {
            try { SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "Environment", 2, 2000, out _); } catch { }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

        // ---- COM interop: IApplicationActivationManager (launch packaged app with arguments) ----
        enum ActivateOptions { None = 0x0 }

        [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IApplicationActivationManager
        {
            void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
                                     [MarshalAs(UnmanagedType.LPWStr)] string arguments,
                                     ActivateOptions options, out uint processId);
            void ActivateForFile([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, IntPtr itemArray,
                                 [MarshalAs(UnmanagedType.LPWStr)] string verb, out uint processId);
            void ActivateForProtocol([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, IntPtr itemArray, out uint processId);
        }

        [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
        class ApplicationActivationManager { }
    }
}
