namespace CodexDock
{
    // Checkout coordination is deferred. Normal startup/shortcuts deliberately
    // never inspect its marker, start its broker, or read its ownership ledger.
    internal static class LauncherApplication
    {
        internal static DockForm CreateWindow(ProfileStore store) {return new DockForm(store);}
        internal static void Open(Profile profile) {DesktopRuntime.Open(profile);}
    }
}
