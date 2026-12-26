param(
    [Parameter(Mandatory)] [string]$Setup,
    [Parameter(Mandatory)] [string]$Installer
)
$ErrorActionPreference = 'Stop'
$setupPath = (Resolve-Path -LiteralPath $Setup).ProviderPath
$installerPath = (Resolve-Path -LiteralPath $Installer).ProviderPath

# Read the PE manifest as data without starting setup.
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
public static class SetupManifest
{
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
    [DllImport("kernel32", SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr module);
    [DllImport("kernel32", EntryPoint = "FindResourceW", SetLastError = true)]
    private static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);
    [DllImport("kernel32", SetLastError = true)]
    private static extern int SizeofResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32", SetLastError = true)]
    private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32")]
    private static extern IntPtr LockResource(IntPtr resource);
    public static string Read(string path)
    {
        var image = LoadLibraryEx(path, IntPtr.Zero, 2); // LOAD_LIBRARY_AS_DATAFILE
        if (image == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var manifest = FindResource(image, new IntPtr(1), new IntPtr(24)); // RT_MANIFEST
            if (manifest == IntPtr.Zero) throw new Win32Exception();
            var loaded = LoadResource(image, manifest);
            if (loaded == IntPtr.Zero) throw new Win32Exception();
            var buffer = new byte[SizeofResource(image, manifest)];
            Marshal.Copy(LockResource(loaded), buffer, 0, buffer.Length);
            return Encoding.UTF8.GetString(buffer).Trim('\uFEFF', '\0');
        }
        finally { FreeLibrary(image); }
    }
}
'@
[xml]$manifest = [SetupManifest]::Read($setupPath)
$level = $manifest.SelectSingleNode('//*[local-name()="requestedExecutionLevel"]')
if ($level.level -ne 'requireAdministrator' -or $level.uiAccess -ne 'false') {
    throw 'The setup executable must request administrator approval when launched.'
}
$assembly = [Reflection.Assembly]::LoadFile($setupPath)
$stream = $assembly.GetManifestResourceStream('CodexDock-Windows-x64.msi')
if (!$stream) { throw 'The setup executable has no embedded MSI.' }
try {
    $embeddedHash = (Get-FileHash -InputStream $stream).Hash
    if ($embeddedHash -ne (Get-FileHash -LiteralPath $installerPath).Hash) {
        throw 'Setup must contain the same MSI as the standalone download.'
    }
} finally { $stream.Dispose() }
Write-Host 'Verified UAC startup manifest and byte-for-byte MSI payload.'
