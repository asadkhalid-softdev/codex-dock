using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;

[assembly: AssemblyTitle("Codex Dock Setup")]
[assembly: AssemblyDescription("Installs and maintains Codex Dock")]
[assembly: AssemblyProduct("Codex Dock")]

internal static class Setup
{
    private const string PackageName = "CodexDock-Windows-x64.msi";

    [STAThread]
    private static int Main(string[] args)
    {
        var quiet = args.Length == 1 && String.Equals(args[0], "/quiet", StringComparison.OrdinalIgnoreCase);
        try
        {
            if (args.Length != 0 && !quiet)
                throw new ArgumentException("The supported setup option is /quiet.");

            var package = CachePackage();
            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                Arguments = "/i \"" + package + "\" /norestart" + (quiet ? " /qn" : ""),
                UseShellExecute = false,
                CreateNoWindow = quiet
            };
            using (var installer = Process.Start(start))
            {
                installer.WaitForExit();
                return installer.ExitCode;
            }
        }
        catch (Exception error)
        {
            if (quiet) Console.Error.WriteLine(error.Message);
            else MessageBox.Show(error.Message, "Codex Dock Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1603;
        }
    }

    private static string CachePackage()
    {
        byte[] package;
        using (var embedded = Assembly.GetExecutingAssembly().GetManifestResourceStream(PackageName))
        using (var buffer = new MemoryStream())
        {
            if (embedded == null) throw new InvalidDataException("Setup is missing its Windows Installer package.");
            embedded.CopyTo(buffer);
            package = buffer.ToArray();
        }
        using (var sha256 = SHA256.Create())
        {
            var expected = BitConverter.ToString(sha256.ComputeHash(package)).Replace("-", "");
            // Program Files protects the package source used for future repair.
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!Path.IsPathRooted(programFiles)) throw new IOException("Setup could not locate Program Files.");
            var cache = NormalDirectory(Path.Combine(programFiles, "Codex Dock Installer Cache"));
            var version = NormalDirectory(Path.Combine(cache, expected));
            var destination = Path.Combine(version, PackageName);
            if (!File.Exists(destination))
            {
                var temporary = Path.Combine(version, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        output.Write(package, 0, package.Length);
                    try { File.Move(temporary, destination); }
                    catch (IOException) { if (!File.Exists(destination)) throw; }
                }
                finally { File.Delete(temporary); }
            }
            if ((File.GetAttributes(destination) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Setup cannot use a redirected package file.");
            using (var stored = File.OpenRead(destination))
            {
                var actual = BitConverter.ToString(sha256.ComputeHash(stored)).Replace("-", "");
                if (actual != expected) throw new InvalidDataException("The cached setup package is damaged.");
            }
            return destination;
        }
    }

    private static string NormalDirectory(string path)
    {
        var directory = Directory.CreateDirectory(path);
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Setup cannot use a redirected package cache.");
        return directory.FullName;
    }
}
