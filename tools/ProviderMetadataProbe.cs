using System;
using System.Web.Script.Serialization;
using CodexDock;

internal static class ProviderMetadataProbe
{
    private static int Main(string[] args)
    {
        if(args.Length!=4) return 2;
        try
        {
            var metadata=ProviderProcessMetadata.Read(Int32.Parse(args[0]),Int64.Parse(args[1]),args[2],args[3]);
            Console.WriteLine(new JavaScriptSerializer().Serialize(new {qualificationOnly=true,metadata=metadata}));return 0;
        }
        catch(Exception error)
        {Console.Error.WriteLine("Provider metadata was not verified ("+error.GetType().Name+").");return 1;}
    }
}
