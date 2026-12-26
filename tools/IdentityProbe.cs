using System;
using System.IO;
using CodexDock;

internal static class IdentityProbe
{
    private static int Main(string[] args)
    {
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock");
        var provider=new AccountIdentity(root); var failed=false;
        foreach(var profile in new ProfileStore(root).Read())
        {
            var view=provider.Get(profile);
            var photo=!String.IsNullOrEmpty(view.AvatarPath) && File.Exists(view.AvatarPath);
            Console.WriteLine(profile.Name+": signedIn="+view.SignedIn+", name="+!String.IsNullOrWhiteSpace(view.DisplayName)+", email="+!String.IsNullOrWhiteSpace(view.Email)+", photo="+photo+", status="+(view.Detail??"loaded"));
            if(!view.SignedIn || !photo) failed=true;
        }
        return failed ? 1 : 0;
    }
}
