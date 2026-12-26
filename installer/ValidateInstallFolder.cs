using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using WixToolset.Dtf.WindowsInstaller;
using FileAttributes = System.IO.FileAttributes;

public static class InstallFolderCheck
{
    [CustomAction]
    public static ActionResult Validate(Session session)
    {
        try
        {
            var destination = new DirectoryInfo(session.GetTargetPath("INSTALLFOLDER"));
            if (destination.Parent == null || new DriveInfo(destination.Root.FullName).DriveType != DriveType.Fixed)
                return Reject(session, "Choose a program folder on a local fixed drive.");

            for (var directory = destination; directory != null; directory = directory.Parent)
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(directory.FullName); }
                catch (FileNotFoundException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    return Reject(session, "Choose a destination that uses ordinary folders.");
            }

            if (!destination.Exists) return ActionResult.Success;
            var installed = InstalledFolder();
            if (SamePath(destination, installed)) return ActionResult.Success;

            var entries = Directory.EnumerateFileSystemEntries(destination.FullName).Take(2).ToArray();
            if (entries.Length == 0) return ActionResult.Success;
            // Version 0.1.4 may have installed a second CodexDock folder below the intended destination.
            if (entries.Length == 1 && installed != null && SamePath(destination, installed.Parent) &&
                SamePath(new DirectoryInfo(entries[0]), installed) &&
                (File.GetAttributes(entries[0]) & FileAttributes.ReparsePoint) == 0)
                return ActionResult.Success;

            return Reject(session, "Choose an empty program folder or the existing Codex Dock installation folder.");
        }
        catch (Exception error)
        {
            session.Log("Install folder validation failed: {0}", error.Message);
            return Reject(session, "Setup could not verify the selected folder. Choose a new or empty program folder.");
        }
    }

    private static DirectoryInfo InstalledFolder()
    {
        using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var registration = machine.OpenSubKey(@"Software\Codex Dock\Installer"))
        {
            if (registration == null) return null;
            var location = registration.GetValue("InstallLocation") as string;
            if (!String.IsNullOrWhiteSpace(location)) return new DirectoryInfo(location);
            var parent = registration.GetValue("InstallRoot") as string;
            return String.IsNullOrWhiteSpace(parent) ? null : new DirectoryInfo(Path.Combine(parent, "CodexDock"));
        }
    }

    private static bool SamePath(DirectoryInfo left, DirectoryInfo right)
    {
        return left != null && right != null &&
            String.Equals(left.FullName.TrimEnd('\\'), right.FullName.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    private static ActionResult Reject(Session session, string message)
    {
        session.Log("Install folder rejected: {0}", message);
        using (var record = new Record(0))
        {
            record.FormatString = message;
            session.Message(InstallMessage.Error, record);
        }
        return ActionResult.Failure;
    }
}
