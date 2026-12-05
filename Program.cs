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
            bool restore = args.Any(a => string.Equals(a, "--restore", StringComparison.OrdinalIgnoreCase));
            bool check = args.Any(a => string.Equals(a, "--check", StringComparison.OrdinalIgnoreCase));
            bool autoClose = args.Any(a => string.Equals(a, "--close", StringComparison.OrdinalIgnoreCase));
            string targetDir = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal))
                ?? PatcherCore.DetectShareXDirectory();

            if (check)
            {
                var info = PatcherCore.Inspect(targetDir);
                Console.WriteLine("Directory: " + info.DirectoryPath);
                Console.WriteLine("Version:   " + info.Version);
                Console.WriteLine("Status:    " + info.Status);
                return info.Status == PatchStatus.Patched ? 0 : 10;
            }

            try
            {
                if (autoClose && PatcherCore.IsShareXRunningInDir(targetDir))
                {
                    PatcherCore.CloseShareXInDir(targetDir, Console.WriteLine);
                }

                if (restore)
                {
                    return PatcherCore.RestoreBackups(targetDir, Console.WriteLine) ? 0 : 1;
                }

                PatcherCore.ApplyPatch(targetDir, Console.WriteLine);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Error: " + ex.Message);
                return 1;
            }
        }
    }
}
