using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Collections.Generic;

internal static class EnrollmentFileProbe
{
    private static int Main(string[] args)
    {
        try
        {
            Guid id;
            if(args.Length!=2 || args[0]!="--inspect-temp" || !Guid.TryParseExact(args[1],"N",out id)) throw new ArgumentException("Supply --inspect-temp and a fresh test ID.");
            var folder=Path.Combine(Path.GetTempPath(),"CodexDock.FileProbe."+args[1]);
            if(Directory.Exists(folder)) throw new IOException("The test directory already exists.");
            Directory.CreateDirectory(folder);
            using(var file=new FileStream(Path.Combine(folder,"nonce.txt"),FileMode.CreateNew,FileAccess.Write,FileShare.Read))
            using(var writer=new StreamWriter(file)) {writer.Write(args[1]);writer.Flush();file.Flush(true);}
            Console.WriteLine(new JavaScriptSerializer().Serialize(new {created=true,temp=Path.GetTempPath(),folder=folder,nonceReadback=File.ReadAllText(Path.Combine(folder,"nonce.txt"))==args[1]}));
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(error.GetType().Name+": "+error.Message);return 1;}
    }
}
