using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using CodexDock;

internal static class HarnessConnectionProbe
{
    private static int Main(string[] args)
    {
        try
        {
            if(args.Length!=3) throw new ArgumentException("Supply profile-id context-chat-id target-chat-id.");
            var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock","profiles.json");
            DockSettings settings;
            using(var file=new StreamReader(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)))
                settings=new JavaScriptSerializer().Deserialize<DockSettings>(file.ReadToEnd());
            ProfileIsolation.Validate(settings);
            var profile=settings.Profiles.Single(p=>p.Id==args[0]);
            var reader=DesktopHarnessReader.Bind(profile,args[1]);
            Console.WriteLine(new JavaScriptSerializer().Serialize(reader.ReadThread(args[2])));
            return 0;
        }
        catch(Exception) {Console.Error.WriteLine("The selected account's native read-only observation is unavailable; ownership remains unchanged.");return 1;}
    }
}
