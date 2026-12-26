using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class AtomicJsonFile<T> where T : new()
    {
        private readonly string file;
        private readonly string marker;
        private readonly string mutexName;
        private readonly Func<T,bool> validate;
        public AtomicJsonFile(string file,Func<T,bool> validate)
        {
            this.file = Path.GetFullPath(file); this.validate = validate;
            marker = this.file+".initialized";
            Directory.CreateDirectory(Path.GetDirectoryName(this.file));
            using(var hash = SHA256.Create())
                mutexName = "Local\\CodexDock.State."+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(this.file.ToUpperInvariant()))).Replace("-","");
        }

        public TResult Update<TResult>(Func<T,TResult> action)
        {
            using(var mutex = new Mutex(false,mutexName))
            {
                var acquired = false;
                try
                {
                    try { acquired = mutex.WaitOne(2000); } catch(AbandonedMutexException) { acquired = true; }
                    if(!acquired) throw new IOException("Checkout ownership is busy. Retry the operation.");
                    var json = new JavaScriptSerializer { MaxJsonLength = 16*1024*1024 };
                    var exists = File.Exists(file);
                    if(!exists && (File.Exists(marker) || File.Exists(file+".bak"))) throw new IOException("The ownership ledger is missing. Restore it before starting another account's work.");
                    var state = exists ? json.Deserialize<T>(File.ReadAllText(file)) : new T();
                    if(state==null || !validate(state)) throw new IOException("The ownership ledger is invalid or from an unsupported version. Ownership has not been reset.");
                    var before = json.Serialize(state);
                    var result = action(state);
                    if(!validate(state)) throw new IOException("The ownership transaction produced invalid state.");
                    var after = json.Serialize(state);
                    if(!exists || after!=before) Write(after);
                    if(!File.Exists(marker)) using(var stream = new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.Read)) { stream.Flush(true); }
                    return result;
                }
                finally { if(acquired) mutex.ReleaseMutex(); }
            }
        }

        private void Write(string content)
        {
            var temp = file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer = new StreamWriter(stream,new UTF8Encoding(false)))
                { writer.Write(content); writer.Flush(); stream.Flush(true); }
                if(File.Exists(file)) File.Replace(temp,file,file+".bak");
                else File.Move(temp,file);
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }
}
