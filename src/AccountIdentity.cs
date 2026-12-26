using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodexDock
{
    public sealed class AccountView
    {
        public string Fingerprint { get; set; }
        public string DisplayName { get; set; }
        public string Email { get; set; }
        public string AvatarPath { get; set; }
        public bool SignedIn { get; set; }
        public string Detail { get; set; }
        [ScriptIgnore] public string Signature { get { return Fingerprint+"|"+DisplayName+"|"+Email+"|"+AvatarPath+"|"+SignedIn+"|"+Detail; } }
    }

    internal sealed class AccountIdentity
    {
        private sealed class Cache
        {
            public AccountView View;
            public DateTime Stamp;
            public DateTime NextFetch;
        }
        private readonly string root;
        private readonly Dictionary<string,Cache> cache=new Dictionary<string,Cache>();
        private readonly object gate=new object();
        public AccountIdentity(string root) { this.root=root; }
        public void Invalidate(string id) { lock(gate) cache.Remove(id); }
        public static string Home(Profile profile)
        { return profile.IsDefault ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex") : Path.Combine(profile.Root,"codex"); }

        public AccountView Get(Profile profile)
        {
            var authPath=Path.Combine(Home(profile),"auth.json");
            if(!File.Exists(authPath)) {Invalidate(profile.Id); return new AccountView { DisplayName=profile.Name,Detail="Sign in to load this account" };}
            var stamp=File.GetLastWriteTimeUtc(authPath);
            Cache previous;
            var json=new JavaScriptSerializer {MaxJsonLength=1024*1024};
            AccountView view=null;
            try
            {
                Dictionary<string,object> auth;
                using(var stream=new FileStream(authPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(stream)) auth=json.Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
                var tokens=ObjectAt(auth,"tokens");
                var access=TextAt(tokens,"access_token"); var account=TextAt(tokens,"account_id");
                var claims=DecodeClaims(TextAt(tokens,"id_token"));
                var expectedUser=TextAt(ObjectAt(claims,"https://api.openai.com/auth"),"chatgpt_user_id");
                if(String.IsNullOrEmpty(access) || String.IsNullOrEmpty(account) || String.IsNullOrEmpty(expectedUser))
                    return new AccountView {DisplayName=profile.Name,Detail="Sign in with ChatGPT to load this account"};
                var fingerprint=ScopeKey(account,expectedUser);
                lock(gate) if(cache.TryGetValue(profile.Id,out previous) && previous.Stamp==stamp && previous.View.Fingerprint==fingerprint && previous.NextFetch>DateTime.UtcNow) return previous.View;
                var metadata=Path.Combine(root,"accounts",profile.Id+".json");
                if(File.Exists(metadata))
                {
                    try
                    {
                        var saved=json.Deserialize<AccountView>(File.ReadAllText(metadata));
                        if(saved!=null && saved.Fingerprint==fingerprint) view=saved;
                    } catch { } // A disposable display cache must not prevent a fresh read.
                }
                if(view==null) view=new AccountView {Fingerprint=fingerprint,DisplayName=TextAt(claims,"name")??profile.Name,Email=TextAt(claims,"email"),SignedIn=true,Detail="Account details unavailable"};
                using(var handler=new HttpClientHandler {AllowAutoRedirect=false})
                using(var client=new HttpClient(handler) {Timeout=TimeSpan.FromSeconds(10)})
                {
                    var me=GetApi(client,"me",access,account,json,false);
                    if(TextAt(me,"id")!=expectedUser) throw new IOException("Account identity did not match.");
                    var details=ObjectAt(GetApi(client,"profiles/me",access,account,json,true),"profile_details");
                    var name=TextAt(details,"display_name");
                    var picture=TextAt(details,"profile_picture_url");
                    view.DisplayName=String.IsNullOrWhiteSpace(name) ? TextAt(me,"name")??profile.Name : name.Trim();
                    view.Email=TextAt(me,"email"); view.SignedIn=true; view.Detail=null;
                    if(String.IsNullOrWhiteSpace(picture)) picture=TextAt(me,"picture");
                    if(!String.IsNullOrWhiteSpace(picture))
                    {
                        try { view.AvatarPath=SavePhoto(client,picture,profile.Id,fingerprint); }
                        catch { view.Detail="Profile photo unavailable"; }
                    }
                    else view.AvatarPath=null;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(metadata));
                File.WriteAllText(metadata,json.Serialize(view),new UTF8Encoding(false));
            }
            catch
            {
                // Never print or persist auth JSON, bearer tokens or response bodies.
                if(view==null) view=new AccountView {DisplayName=profile.Name,Detail="Account details unavailable"};
                else view.Detail="Showing saved account details";
            }
            lock(gate) cache[profile.Id]=new Cache {View=view,Stamp=stamp,NextFetch=DateTime.UtcNow.AddMinutes(5)};
            return view;
        }

        private static Dictionary<string,object> GetApi(HttpClient client,string path,string token,string account,JavaScriptSerializer json,bool optional)
        {
            using(var request=new HttpRequestMessage(HttpMethod.Get,"https://chatgpt.com/backend-api/"+path))
            {
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
                request.Headers.Add("ChatGPT-Account-ID",account);
                using(var response=client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                {
                    if(optional && (response.StatusCode==HttpStatusCode.NotFound || response.StatusCode==HttpStatusCode.Forbidden)) return null;
                    if(!response.IsSuccessStatusCode) throw new IOException("Account request failed.");
                    return json.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(ReadLimited(response,1024*1024)));
                }
            }
        }

        private string SavePhoto(HttpClient client,string url,string id,string fingerprint)
        {
            var uri=new Uri(url,UriKind.Absolute);
            for(var redirects=0;redirects<4;redirects++)
            {
                if(!AllowedPhoto(uri)) throw new IOException("Unsupported profile photo host.");
                using(var request=new HttpRequestMessage(HttpMethod.Get,uri))
                {
                    // This client has no default authorization headers. Profile
                    // photo/CDN requests never receive the account bearer token.
                    request.Headers.Accept.ParseAdd("image/png,image/jpeg,image/*;q=0.8");
                    using(var response=client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                    {
                        if((int)response.StatusCode>=300 && (int)response.StatusCode<400 && response.Headers.Location!=null)
                        { uri=new Uri(uri,response.Headers.Location); continue; }
                        if(!response.IsSuccessStatusCode) throw new IOException("Profile photo request failed.");
                        var bytes=ReadLimited(response,3*1024*1024);
                        var path=Path.Combine(root,"avatars",id+"-"+fingerprint.Substring(0,12)+"-"+Digest(bytes).Substring(0,12)+".png");
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        if(File.Exists(path))
                        {
                            try {using(var saved=Image.FromFile(path)) if(saved.Width==128 && saved.Height==128) return path;} catch { }
                        }
                        using(var stream=new MemoryStream(bytes))
                        using(var image=Image.FromStream(stream))
                        {
                            if(image.Width>4096 || image.Height>4096) throw new IOException("Profile photo is too large.");
                            using(var bitmap=new Bitmap(128,128))
                            using(var graphics=Graphics.FromImage(bitmap))
                            {
                                graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;
                                var side=Math.Min(image.Width,image.Height);
                                graphics.DrawImage(image,new Rectangle(0,0,128,128),new Rectangle((image.Width-side)/2,(image.Height-side)/2,side,side),GraphicsUnit.Pixel);
                                var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                                try
                                {
                                    bitmap.Save(temporary,ImageFormat.Png);
                                    if(File.Exists(path)) File.Replace(temporary,path,null);
                                    else File.Move(temporary,path);
                                }
                                finally {if(File.Exists(temporary)) File.Delete(temporary);}
                            }
                        }
                        return path;
                    }
                }
            }
            throw new IOException("Too many profile photo redirects.");
        }

        internal static bool AllowedPhoto(Uri uri)
        {
            if(uri.Scheme!=Uri.UriSchemeHttps || !String.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort) return false;
            var host=uri.DnsSafeHost.ToLowerInvariant();
            return host=="chatgpt.com" || host=="cdn.openai.com" || host=="cdn.auth0.com" || host=="oaistatic.com" || host.EndsWith(".oaistatic.com",StringComparison.Ordinal) || host=="oaiusercontent.com" || host.EndsWith(".oaiusercontent.com",StringComparison.Ordinal) || host.EndsWith(".googleusercontent.com",StringComparison.Ordinal);
        }
        private static byte[] ReadLimited(HttpResponseMessage response,int maximum)
        {
            if(response.Content.Headers.ContentLength>maximum) throw new IOException("Account response is too large.");
            using(var source=response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
            using(var output=new MemoryStream())
            using(var timeout=new CancellationTokenSource(10000))
            {
                var buffer=new byte[8192]; int count;
                while((count=source.ReadAsync(buffer,0,buffer.Length,timeout.Token).GetAwaiter().GetResult())>0)
                { if(output.Length+count>maximum) throw new IOException("Account response is too large."); output.Write(buffer,0,count); }
                return output.ToArray();
            }
        }
        internal static Dictionary<string,object> DecodeClaims(string jwt)
        {
            if(String.IsNullOrEmpty(jwt)) return null;
            var parts=jwt.Split('.'); if(parts.Length!=3) return null;
            var payload=parts[1].Replace('-','+').Replace('_','/'); payload=payload.PadRight(payload.Length+(4-payload.Length%4)%4,'=');
            return new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
        }
        private static Dictionary<string,object> ObjectAt(Dictionary<string,object> value,string key)
        { object result; return value!=null && value.TryGetValue(key,out result) ? result as Dictionary<string,object> : null; }
        private static string TextAt(Dictionary<string,object> value,string key)
        { object result; return value!=null && value.TryGetValue(key,out result) ? result as string : null; }
        internal static string ScopeKey(string account,string user) { return Digest(account+"|"+user); }
        private static string Digest(string value) { return Digest(Encoding.UTF8.GetBytes(value)); }
        private static string Digest(byte[] value) { using(var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(value)).Replace("-","").ToLowerInvariant(); }
    }
}
