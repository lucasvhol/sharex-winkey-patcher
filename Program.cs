// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ShareX.WinKeyPatcher
{
    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [STAThread]
        private static int Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += OnResolveAssembly;

            if (args != null && args.Length > 0)
            {
                AttachConsole(-1);
                return RunCli(args);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        private static Assembly OnResolveAssembly(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            if (string.Equals(name, "Mono.Cecil", StringComparison.OrdinalIgnoreCase))
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Mono.Cecil.dll"))
                {
                    if (s != null)
                    {
                        byte[] data = new byte[s.Length];
                        int read = 0;
                        while (read < data.Length)
                        {
                            int n = s.Read(data, read, data.Length - read);
                            if (n == 0) break;
                            read += n;
                        }
                        return Assembly.Load(data);
                    }
                }
            }
            return null;
        }

        private static int RunCli(string[] args)
        {
            StreamWriter writer = null;
            Action<string> log = delegate(string message)
            {
                if (writer != null) writer.WriteLine(message);
                Console.WriteLine(message);
            };

            try
            {
                string logArg = args.FirstOrDefault(a => a.StartsWith("--log=", StringComparison.OrdinalIgnoreCase));
                if (logArg != null)
                {
                    writer = new StreamWriter(logArg.Substring(6), false);
                    writer.AutoFlush = true;
                }
                bool restore = args.Any(a => string.Equals(a, "--restore", StringComparison.OrdinalIgnoreCase));
                bool check = args.Any(a => string.Equals(a, "--check", StringComparison.OrdinalIgnoreCase));
                bool patch = args.Any(a => string.Equals(a, "--patch", StringComparison.OrdinalIgnoreCase));
                bool autoClose = args.Any(a => string.Equals(a, "--close", StringComparison.OrdinalIgnoreCase));
                var paths = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
                if ((restore ? 1 : 0) + (check ? 1 : 0) + (patch ? 1 : 0) != 1 ||
                    paths.Length > 1 || args.Any(a => a.StartsWith("--", StringComparison.Ordinal) &&
                        !new[] { "--restore", "--check", "--patch", "--close" }.Contains(a, StringComparer.OrdinalIgnoreCase) &&
                        !a.StartsWith("--log=", StringComparison.OrdinalIgnoreCase)))
                {
                    log("Usage: ShareX.WinKeyPatcher.exe --patch|--restore|--check [--close] [directory] [--log=path]");
                    return 2;
                }

                string targetDir = paths.FirstOrDefault() ?? PatcherCore.DetectShareXDirectory();
                log("Directory: " + targetDir);
                if (check)
                {
                    var info = PatcherCore.Inspect(targetDir);
                    log("Version: " + info.Version);
                    log("Status: " + info.Status);
                    if (info.Status == PatchStatus.Patched) return 0;
                    if (info.Status == PatchStatus.Original) return 10;
                    if (info.Status == PatchStatus.PartiallyPatched) return 12;
                    return 11;
                }

                if (autoClose && PatcherCore.IsShareXRunningInDir(targetDir) &&
                    !PatcherCore.CloseShareXInDir(targetDir, log))
                    throw new InvalidOperationException("Could not close ShareX.");

                if (restore)
                    return PatcherCore.RestoreBackups(targetDir, log) ? 0 : 1;

                PatcherCore.ApplyPatch(targetDir, log);
                return 0;
            }
            catch (Exception ex)
            {
                log("Error: " + ex);
                return 1;
            }
            finally
            {
                if (writer != null) writer.Dispose();
            }
        }
    }
}
