using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml;

namespace CodexDock
{
    // Streaming projection of the few lifecycle fields the observer uses. The
    // native stream is copied separately and never rewritten. Unknown payload
    // subtrees are skipped, not materialized or spooled to disk.
    internal sealed class HarnessMetadataProjection : IDisposable
    {
        private readonly object gate=new object();
        private readonly Queue<byte[]> buffers=new Queue<byte[]>();
        private readonly HarnessActivity activity;
        private readonly bool frontend;
        private readonly Thread worker;
        private readonly Action<Dictionary<string,object>> observed;
        // The JSON reader can skip string bytes without decoding them. Validate
        // every byte separately so discarded payloads cannot hide invalid UTF-8.
        private readonly Decoder utf8=new UTF8Encoding(false,true).GetDecoder();
        private readonly char[] validation=new char[16386];
        private const int Capacity=256*1024;
        private int offset,queuedBytes;
        private long queuedFrames,completedFrames;
        private bool partial,ended,failed;
        private static readonly HashSet<string> leaves=new HashSet<string>(new[]{
            "id","method","error","params/cwd","params/threadId","params/turnId","params/requestId","params/turn/id",
            "params/item/id","params/item/type","params/item/status","params/thread/id","params/thread/cwd","params/thread/status/type",
            "params/status/type","params/capabilities/optOutNotificationMethods","params/threadSettings/cwd",
            "params/name","params/environmentId",
            "params/path","params/history","params/config","params/expectedTurnId",
            "result/thread/id","result/thread/cwd","result/thread/status/type","result/turn/id","result/cwd","result/turnId"},StringComparer.Ordinal);
        private static readonly HashSet<string> wanted=Prefixes();
        private static HashSet<string> Prefixes()
        {
            var result=new HashSet<string>(leaves,StringComparer.Ordinal) {""};
            foreach(var leaf in leaves) {var path=leaf;while(path.LastIndexOf('/')>=0) {path=path.Substring(0,path.LastIndexOf('/'));result.Add(path);}}
            return result;
        }
        public HarnessMetadataProjection(HarnessActivity activity,bool frontend,Action<Dictionary<string,object>> observed=null)
        {
            this.activity=activity;this.frontend=frontend;this.observed=observed;
            worker=new Thread(Run) {IsBackground=true,Name="Codex Dock bounded lifecycle projection"};worker.Start();
        }
        private void Fail(HarnessLossReason reason)
        {lock(gate) {if(!failed) activity.Lost(reason);failed=true;buffers.Clear();queuedBytes=0;Monitor.PulseAll(gate);}}
        public void Feed(byte[] bytes,int count)
        {
            if(count<0 || count>bytes.Length) throw new ArgumentOutOfRangeException("count");
            for(var position=0;position<count;)
            {
                var take=Math.Min(16384,count-position);
                try
                {
                    int used,characters;bool complete;
                    utf8.Convert(bytes,position,take,validation,0,validation.Length,false,out used,out characters,out complete);
                    if(used!=take || !complete) throw new FormatException("Incomplete UTF-8 validation.");
                    Array.Clear(validation,0,characters);
                }
                catch(Exception) {Array.Clear(validation,0,validation.Length);Fail(HarnessLossReason.InvalidUtf8);return;}
                lock(gate)
                {
                    if(failed || ended) return;
                    var deadline=DateTime.UtcNow.AddSeconds(1);
                    while(queuedBytes+take>Capacity && !failed)
                    {
                        var wait=deadline-DateTime.UtcNow;
                        if(wait<=TimeSpan.Zero) {Fail(HarnessLossReason.ObserverBackpressure);return;}
                        Monitor.Wait(gate,wait);
                    }
                    if(failed) return;
                    var copy=new byte[take];Buffer.BlockCopy(bytes,position,copy,0,take);
                    foreach(var value in copy) {if(value==10) {queuedFrames++;partial=false;}else partial=true;}
                    buffers.Enqueue(copy);queuedBytes+=take;Monitor.PulseAll(gate);
                }
                position+=take;
            }
            // Correlate a completed request before forwarding its terminating
            // newline. An immediate native response must not race registration.
            lock(gate)
            {
                var target=queuedFrames;var deadline=DateTime.UtcNow.AddSeconds(2);
                while(completedFrames<target && !failed)
                {
                    var wait=deadline-DateTime.UtcNow;
                    if(wait<=TimeSpan.Zero) {Fail(HarnessLossReason.ObserverBackpressure);return;}
                    Monitor.Wait(gate,wait);
                }
            }
        }
        private int Read(byte[] target,int start,int count,out bool boundary)
        {
            boundary=false;
            lock(gate)
            {
                while(buffers.Count==0 && !ended && !failed) Monitor.Wait(gate);
                if(failed || buffers.Count==0) return 0;
                var data=buffers.Peek();var take=Math.Min(count,data.Length-offset);
                var newline=Array.IndexOf(data,(byte)10,offset,take);
                if(newline>=0) {take=newline-offset+1;boundary=true;}
                Buffer.BlockCopy(data,offset,target,start,take);offset+=take;queuedBytes-=take;
                if(offset==data.Length) {buffers.Dequeue();offset=0;}
                Monitor.PulseAll(gate);return take;
            }
        }
        private sealed class Frame : Stream
        {
            private readonly HarnessMetadataProjection owner;
            private bool boundary;
            internal bool HadBytes;
            public Frame(HarnessMetadataProjection owner) {this.owner=owner;}
            public override int Read(byte[] bytes,int start,int count)
            {if(boundary || count==0) return 0;var read=owner.Read(bytes,start,count,out boundary);HadBytes|=read>0;return read;}
            public override bool CanRead {get {return true;}} public override bool CanWrite {get {return false;}} public override bool CanSeek {get {return false;}}
            public override long Length {get {throw new NotSupportedException();}}
            public override long Position {get {throw new NotSupportedException();}set {throw new NotSupportedException();}}
            public override void Flush() {} public override long Seek(long x,SeekOrigin y) {throw new NotSupportedException();}
            public override void SetLength(long value) {throw new NotSupportedException();} public override void Write(byte[] x,int y,int z) {throw new NotSupportedException();}
        }
        private static object Value(XmlDictionaryReader reader,string path)
        {
            var kind=reader.GetAttribute("type");
            // Presence only: these alternate resume sources can change the
            // actual chat or effective settings. Their bodies are never copied.
            if(path=="params/path" || path=="params/history" || path=="params/config")
            {reader.Skip();return kind=="null" ? null : (object)true;}
            if(path=="error") {reader.Skip();return kind=="null" ? null : (object)true;}
            if(kind=="object")
            {
                var value=new Dictionary<string,object>();
                if(leaves.Contains(path)) {reader.Skip();return value;}
                var empty=reader.IsEmptyElement;reader.ReadStartElement();
                if(!empty)
                {
                    while(reader.MoveToContent()!=XmlNodeType.EndElement)
                    {
                        if(reader.NodeType!=XmlNodeType.Element) throw new FormatException("Incomplete metadata object.");
                        var name=reader.GetAttribute("item") ?? reader.LocalName;
                        var child=path.Length==0 ? name : path+"/"+name;
                        if(wanted.Contains(child)) value.Add(name,Value(reader,child));else reader.Skip();
                    }
                    reader.ReadEndElement();
                }
                return value;
            }
            if(kind=="array")
            {
                var values=new ArrayList();
                if(path!="params/capabilities/optOutNotificationMethods") {reader.Skip();return values;}
                var empty=reader.IsEmptyElement;reader.ReadStartElement();
                if(!empty)
                {
                    while(reader.MoveToContent()!=XmlNodeType.EndElement)
                    {
                        if(values.Count>=256 || reader.NodeType!=XmlNodeType.Element) throw new FormatException("Excessive metadata array.");
                        values.Add(Value(reader,path+"/*"));
                    }
                    reader.ReadEndElement();
                }
                return values;
            }
            if(kind=="null") {reader.Skip();return null;}
            var text=reader.ReadElementContentAsString();
            if(text.Length>4096) throw new FormatException("Excessive lifecycle field.");
            if(kind=="string") return text;
            if(kind=="boolean") return Boolean.Parse(text);
            if(kind=="number")
            {
                long number;if(Int64.TryParse(text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out number))
                    return number>=Int32.MinValue && number<=Int32.MaxValue ? (object)(int)number : number;
                return Double.Parse(text,NumberStyles.Float,CultureInfo.InvariantCulture);
            }
            throw new FormatException("Unsupported lifecycle field.");
        }
        private void Run()
        {
            try
            {
                while(true)
                {
                    lock(gate) {while(buffers.Count==0 && !ended && !failed) Monitor.Wait(gate);if(failed || (ended && buffers.Count==0)) return;}
                    using(var frame=new Frame(this))
                    {
                        var projected=ReadRecord(frame);
                        activity.Observe(frontend,new JavaScriptSerializer {MaxJsonLength=128*1024}.Serialize(projected));
                        if(observed!=null) observed(projected); // Metadata enqueue only; never blocking broker I/O.
                    }
                    lock(gate) {completedFrames++;Monitor.PulseAll(gate);}
                }
            }
            catch(Exception) {Fail(HarnessLossReason.InvalidRecord);}
        }
        // The caller must separately validate UTF-8, including skipped strings.
        internal static Dictionary<string,object> ReadRecord(Stream stream)
        {
            using(var reader=JsonReaderWriterFactory.CreateJsonReader(stream,Encoding.UTF8,new XmlDictionaryReaderQuotas {
                MaxDepth=128,MaxStringContentLength=4096,MaxArrayLength=256,MaxBytesPerRead=16384,MaxNameTableCharCount=512*1024},null))
            {
                if(reader.MoveToContent()!=XmlNodeType.Element || reader.LocalName!="root" || reader.GetAttribute("type")!="object") throw new FormatException("Invalid native record.");
                var projected=(Dictionary<string,object>)Value(reader,"");
                if(reader.MoveToContent()!=XmlNodeType.None) throw new FormatException("Trailing native record data.");
                return projected;
            }
        }
        public void Dispose()
        {
            try {utf8.GetChars(new byte[0],0,0,validation,0,true);}
            catch(Exception) {Fail(HarnessLossReason.InvalidUtf8);}
            Array.Clear(validation,0,validation.Length);
            lock(gate) {if(!ended) {ended=true;if(partial) queuedFrames++;Monitor.PulseAll(gate);}}
            if(!worker.Join(3000)) Fail(HarnessLossReason.ObserverBackpressure);
        }
    }
}
