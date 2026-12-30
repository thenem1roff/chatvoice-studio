using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ChatVoice {
 // Release checks are intentionally read-only. No exe extraction, launch or replacement.
 public sealed class ReleaseVersion : IComparable<ReleaseVersion> {
  static readonly Regex Pattern=new Regex(@"\Av(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})(?:-rc\.([1-9][0-9]{0,5}))?\z",RegexOptions.CultureInvariant);
  readonly int major,minor,patch,rc;
  public readonly string Tag;
  public bool Prerelease { get {return rc!=int.MaxValue;} }
  ReleaseVersion(string t,Match m){Tag=t;major=I(m,1);minor=I(m,2);patch=I(m,3);rc=m.Groups[4].Success?I(m,4):int.MaxValue;}
  static int I(Match m,int n){return int.Parse(m.Groups[n].Value,CultureInfo.InvariantCulture);}
  public static ReleaseVersion Parse(string tag){if(tag==null||tag.Length>40)return null;var m=Pattern.Match(tag);return m.Success?new ReleaseVersion(tag,m):null;}
  public int CompareTo(ReleaseVersion v){int x=major.CompareTo(v.major);if(x==0)x=minor.CompareTo(v.minor);if(x==0)x=patch.CompareTo(v.patch);return x==0?rc.CompareTo(v.rc):x;}
 }
 public sealed class UpdateRelease {
  public readonly ReleaseVersion Version; public readonly string Name,Hash,Url; public readonly long Size;public readonly bool Immutable;
  internal UpdateRelease(ReleaseVersion v,string name,string hash,string url,long size,bool immutable){Version=v;Name=name;Hash=hash;Url=url;Size=size;Immutable=immutable;}
 }
 public sealed class UpdateFailure : IOException {public UpdateFailure(string text):base(text){}}
 public sealed class ReleaseUpdater : IDisposable {
  public const string PublishedTag="v1.0.0-rc.13";
#if QA_NEXT
   public const string CurrentTag="v1.0.0-rc.14";
#else
   public const string CurrentTag=PublishedTag;
#endif
   public const string Repository="thenem1roff/chatvoice-studio";
  public const string ReleasePage="https://github.com/"+Repository+"/releases";
  public const string ListUrl="https://api.github.com/repos/"+Repository+"/releases?per_page=30";
  public const long MaxArchive=512L*1024*1024,MaxExpanded=1024L*1024*1024;
  const int MaxMetadata=2*1024*1024,MaxEntries=200,MaxManifest=128*1024;
  static readonly Regex Hex=new Regex(@"\A[a-f0-9]{64}\z",RegexOptions.CultureInvariant);
  static readonly Regex Part=new Regex(@"\A[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}\z",RegexOptions.CultureInvariant);
  static readonly Regex Reserved=new Regex(@"\A(?:CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(?:\.|\z)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
  internal static readonly string[] Required={"ChatVoiceStudio.exe","sherpa-onnx.dll","sherpa-onnx-c-api.dll","onnxruntime.dll","README.md","START-HERE.txt","LICENSE","licenses/SUPERTONIC-OpenRAIL-M.txt","licenses/TERMS-SUPERTONIC-RU.md","licenses/SHERPA-APACHE-2.0.txt","licenses/ONNXRUNTIME-MIT.txt","licenses/ONNXRUNTIME-ThirdPartyNotices.txt","licenses/SUPERTONE-Code-MIT.txt","voices/Supertonic3/duration_predictor.int8.onnx","voices/Supertonic3/text_encoder.int8.onnx","voices/Supertonic3/vector_estimator.int8.onnx","voices/Supertonic3/vocoder.int8.onnx","voices/Supertonic3/tts.json","voices/Supertonic3/unicode_indexer.bin","voices/Supertonic3/cpu.conf","voices/Supertonic3/profiles/voice.bin"};
  readonly HttpClient http;
  public ReleaseUpdater():this(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,Credentials=null,AutomaticDecompression=DecompressionMethods.None}){}
  internal ReleaseUpdater(HttpMessageHandler handler){http=new HttpClient(handler){Timeout=Timeout.InfiniteTimeSpan};}
  public void Dispose(){http.Dispose();}
  public static string AssetName(ReleaseVersion v){return "ChatVoice-Studio-"+v.Tag+"-Windows-x64.zip";}
  static string ExpectedUrl(ReleaseVersion v){return ReleasePage+"/download/"+v.Tag+"/"+AssetName(v);}
  static Dictionary<string,object> Obj(object v){var o=v as Dictionary<string,object>;if(o==null)throw new UpdateFailure("Некорректный ответ GitHub.");return o;}
  static object Get(object obj,string k){object v;return Obj(obj).TryGetValue(k,out v)?v:null;}
  static string Str(object obj,string k){return Get(obj,k) as string;}
  static bool Flag(object obj,string k){var b=Get(obj,k);if(!(b is bool))throw new UpdateFailure("Некорректный ответ GitHub.");return (bool)b;}
  static object[] Arr(object v){var a=v as object[];if(a==null)throw new UpdateFailure("Некорректный список GitHub.");return a;}
  static long Size(object v){return v is int?(long)(int)v:v is long?(long)v:-1;}
  static UpdateFailure BadPackage(){return new UpdateFailure("Архив не соответствует проверяемому формату. Обновление не сохранено.");}
  static UpdateFailure BadRelease(){return new UpdateFailure("У новой версии нет единственного полного ZIP с размером и SHA-256 GitHub. Загрузка заблокирована.");}
  public static UpdateRelease Select(string json,ReleaseVersion current){
   if(current==null||json==null||json.Length>MaxMetadata||!json.Trim().StartsWith("[",StringComparison.Ordinal)||!json.Trim().EndsWith("]",StringComparison.Ordinal))throw new UpdateFailure("Некорректный ответ GitHub.");
   object[] releases; try{releases=Arr(new JavaScriptSerializer{MaxJsonLength=MaxMetadata,RecursionLimit=30}.DeserializeObject(json));}catch(Exception){throw new UpdateFailure("Некорректный ответ GitHub.");}
   if(releases.Length>30)throw new UpdateFailure("Слишком много релизов в ответе.");
   ReleaseVersion newest=null;object selected=null;var tags=new HashSet<string>(StringComparer.Ordinal);
   foreach(var release in releases){
    if(Flag(release,"draft"))continue;
    var ver=ReleaseVersion.Parse(Str(release,"tag_name"));if(ver==null)continue;
    if(Flag(release,"prerelease")!=ver.Prerelease)throw new UpdateFailure("Несогласованная версия GitHub.");
    if(!current.Prerelease&&ver.Prerelease)continue;
    if(!tags.Add(ver.Tag))throw new UpdateFailure("Повтор версии GitHub.");
    if(ver.CompareTo(current)>0&&(newest==null||ver.CompareTo(newest)>0)){newest=ver;selected=release;}
   }
   if(newest==null)return null;
   if(Str(selected,"html_url")!=ReleasePage+"/tag/"+newest.Tag)throw BadRelease();
   string expected=AssetName(newest);object chosen=null;
   foreach(var a in Arr(Get(selected,"assets")))if(string.Equals(Str(a,"name"),expected,StringComparison.OrdinalIgnoreCase)){if(chosen!=null||Str(a,"name")!=expected)throw BadRelease();chosen=a;}
   if(chosen==null)throw BadRelease();
   var hash=Str(chosen,"digest");long len=Size(Get(chosen,"size"));
   if(Str(chosen,"state")!="uploaded"||Str(chosen,"browser_download_url")!=ExpectedUrl(newest)||hash==null||!hash.StartsWith("sha256:",StringComparison.Ordinal)||!Hex.IsMatch(hash.Substring(7))||len<1||len>MaxArchive)throw BadRelease();
   var im=Get(selected,"immutable");return new UpdateRelease(newest,expected,hash.Substring(7),ExpectedUrl(newest),len,im is bool&&(bool)im);
  }
  static bool Https(Uri u){return u!=null&&u.IsAbsoluteUri&&u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo.Length==0&&u.Fragment.Length==0;}
  internal static bool AllowedRedirect(Uri u){return Https(u)&&(u.Host=="release-assets.githubusercontent.com"||u.Host=="objects.githubusercontent.com");}
  async Task<HttpResponseMessage> Open(Uri u,bool asset,CancellationToken ct){
   if(!Https(u)||(!asset&&u.AbsoluteUri!=ListUrl)||asset&&u.Host!="github.com")throw new UpdateFailure("Запрещённый адрес GitHub.");
   for(int hop=0;hop<=3;hop++){
    ct.ThrowIfCancellationRequested();HttpResponseMessage r;
    using(var request=new HttpRequestMessage(HttpMethod.Get,u))using(var h=CancellationTokenSource.CreateLinkedTokenSource(ct)){
     h.CancelAfter(TimeSpan.FromSeconds(30));request.Headers.UserAgent.ParseAdd("ChatVoice-Studio/"+CurrentTag.Substring(1));
     if(!asset){request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version","2022-11-28");}
     try{r=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,h.Token).ConfigureAwait(false);}catch(OperationCanceledException){ct.ThrowIfCancellationRequested();throw new UpdateFailure("GitHub не ответил за 30 секунд.");}
    }
    int status=(int)r.StatusCode;
    if(status==200)return r;
    Uri loc=r.Headers.Location;r.Dispose();
    if(asset&&(status==301||status==302||status==303||status==307||status==308)&&hop<3&&AllowedRedirect(loc)){u=loc;continue;}
    if(status>=300&&status<400)throw new UpdateFailure("Неподтверждённое перенаправление GitHub.");
    throw new UpdateFailure(status==404?"Публичный репозиторий или релиз ещё недоступен.":status==403||status==429?"GitHub ограничил запросы. Повторите позднее.":"GitHub вернул HTTP "+status.ToString(CultureInfo.InvariantCulture)+".");
   }
   throw new UpdateFailure("Слишком много перенаправлений.");
  }
  static async Task<int> Read(Stream s,byte[] buffer,CancellationToken ct){
   using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct)){
    deadline.CancelAfter(TimeSpan.FromSeconds(30));
    using(deadline.Token.Register(()=>{try{s.Dispose();}catch{}})){
     try{int n=await s.ReadAsync(buffer,0,buffer.Length,deadline.Token).ConfigureAwait(false);ct.ThrowIfCancellationRequested();if(deadline.IsCancellationRequested)throw new UpdateFailure("Загрузка остановилась: 30 секунд без данных.");return n;}
     catch(Exception){ct.ThrowIfCancellationRequested();if(deadline.IsCancellationRequested)throw new UpdateFailure("Загрузка остановилась: 30 секунд без данных.");throw;}
    }
   }
  }
  public async Task<UpdateRelease> Check(CancellationToken ct){
   using(var limit=CancellationTokenSource.CreateLinkedTokenSource(ct)){
    limit.CancelAfter(TimeSpan.FromMinutes(2));var token=limit.Token;
    try{
     using(var response=await Open(new Uri(ListUrl),false,token).ConfigureAwait(false))using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))using(var mem=new MemoryStream()){
      if(response.Content.Headers.ContentLength>MaxMetadata)throw new UpdateFailure("Слишком большой ответ GitHub.");
      var buffer=new byte[32768];int n;while((n=await Read(stream,buffer,token).ConfigureAwait(false))>0){if(mem.Length+n>MaxMetadata)throw new UpdateFailure("Слишком большой ответ GitHub.");mem.Write(buffer,0,n);}
      token.ThrowIfCancellationRequested();return Select(new UTF8Encoding(false,true).GetString(mem.ToArray()),ReleaseVersion.Parse(CurrentTag));
     }
    }catch(OperationCanceledException){ct.ThrowIfCancellationRequested();throw new UpdateFailure("Проверка GitHub не завершилась за 2 минуты.");}
   }
  }
  static string Digest(SHA256 h){return BitConverter.ToString(h.Hash).Replace("-","").ToLowerInvariant();}
  internal static bool SafeName(string name){
   if(string.IsNullOrEmpty(name)||name.Length>240||name.Contains("\\")||name.Contains(":"))return false;
   string[] parts=name.Split('/');if(parts.Length>5)return false;
   foreach(string p in parts)if(!Part.IsMatch(p)||p.EndsWith(".",StringComparison.Ordinal)||Reserved.IsMatch(p))return false;
   if(parts.Length==1)return new[]{"ChatVoiceStudio.exe","sherpa-onnx.dll","sherpa-onnx-c-api.dll","onnxruntime.dll","README.md","START-HERE.txt","LICENSE","CHANGELOG.md","PROJECT_STATE.md","SHA256SUMS.txt"}.Contains(name,StringComparer.Ordinal);
   string ext=Path.GetExtension(name).ToLowerInvariant();
   if(parts[0]=="docs")return new[]{".md",".txt",".png",".jpg"}.Contains(ext);
   if(parts[0]=="licenses")return ext==".md"||ext==".txt"||parts[parts.Length-1]=="LICENSE";
   return parts[0]=="voices"&&(new[]{".onnx",".bin",".json",".conf",".md",".txt"}.Contains(ext)||parts[parts.Length-1]=="LICENSE");
  }
  static void Frame(Stream f,CancellationToken ct){
   // Our packaging format: ordinary single-volume ZIP (no ZIP64, descriptors, extras, encrypted entries,
   // comments, self-extracting prefix, or hidden local files). Local header names must match central names.
   // Enforcing a single format also avoids alternate Unicode/NTFS metadata changing extractor behavior.
   using(var r=new BinaryReader(f,Encoding.ASCII,true)){
    if(f.Length<22||f.Length>MaxArchive)throw BadPackage();
    f.Position=f.Length-22;if(r.ReadUInt32()!=0x06054b50||r.ReadUInt16()!=0||r.ReadUInt16()!=0)throw BadPackage();
    int disk=r.ReadUInt16(),total=r.ReadUInt16();long bytes=r.ReadUInt32(),start=r.ReadUInt32();
    if(r.ReadUInt16()!=0||disk!=total||total<1||total>MaxEntries||start+bytes!=f.Length-22)throw BadPackage();
    var spans=new List<Tuple<long,long>>();
    f.Position=start;for(int i=0;i<total;i++){
     ct.ThrowIfCancellationRequested();if(f.Position+46>start+bytes||r.ReadUInt32()!=0x02014b50)throw BadPackage();
     r.ReadUInt16();r.ReadUInt16();int flags=r.ReadUInt16(),method=r.ReadUInt16();r.ReadUInt32();
     uint crc=r.ReadUInt32(),packed=r.ReadUInt32(),unpacked=r.ReadUInt32();
     int len=r.ReadUInt16(),extra=r.ReadUInt16(),comment=r.ReadUInt16(),fileDisk=r.ReadUInt16();
     r.ReadUInt16();r.ReadUInt32();long offset=r.ReadUInt32();
     if((flags&~0x0800)!=0||(method!=0&&method!=8)||len<1||len>240||extra!=0||comment!=0||fileDisk!=0||offset+30>start||f.Position+len>start+bytes)throw BadPackage();
     byte[] name=r.ReadBytes(len);if(name.Length!=len||name.Any(b=>b<32||b>126)||!SafeName(Encoding.ASCII.GetString(name)))throw BadPackage();
     long next=f.Position;f.Position=offset;
     if(r.ReadUInt32()!=0x04034b50)throw BadPackage();r.ReadUInt16();
     if(r.ReadUInt16()!=flags||r.ReadUInt16()!=method)throw BadPackage();r.ReadUInt32();
     if(r.ReadUInt32()!=crc||r.ReadUInt32()!=packed||r.ReadUInt32()!=unpacked||r.ReadUInt16()!=len||r.ReadUInt16()!=0)throw BadPackage();
     if(!r.ReadBytes(len).SequenceEqual(name)||f.Position+packed>start)throw BadPackage();
     spans.Add(Tuple.Create(offset,f.Position+packed));f.Position=next;
    }
    if(f.Position!=start+bytes)throw BadPackage();
    long end=0;foreach(var span in spans.OrderBy(s=>s.Item1)){if(span.Item1!=end)throw BadPackage();end=span.Item2;}if(end!=start)throw BadPackage();
   }f.Position=0;
  }
  public static void ValidateArchive(string path,CancellationToken ct){
   using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
    Frame(f,ct);
    using(var zip=new ZipArchive(f,ZipArchiveMode.Read,false)){
    if(zip.Entries.Count<Required.Length+1||zip.Entries.Count>MaxEntries)throw BadPackage();
    var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);long expanded=0;
    foreach(var e in zip.Entries){
     ct.ThrowIfCancellationRequested();int attrs=e.ExternalAttributes;int unix=(attrs>>16)&0xf000;
     if(!SafeName(e.FullName)||entries.ContainsKey(e.FullName)||(unix!=0&&unix!=0x8000)||(attrs&0x410)!=0||e.Length<0||e.Length>MaxExpanded-expanded)throw BadPackage();
     expanded+=e.Length;entries.Add(e.FullName,e);
    }
    foreach(string key in entries.Keys){int slash=key.LastIndexOf('/');while(slash>=0){string parent=key.Substring(0,slash);if(entries.ContainsKey(parent))throw BadPackage();slash=parent.LastIndexOf('/');}}
    foreach(string required in Required){ZipArchiveEntry e;if(!entries.TryGetValue(required,out e)||e.FullName!=required||e.Length==0)throw BadPackage();}
    ZipArchiveEntry manifest;if(!entries.TryGetValue("SHA256SUMS.txt",out manifest)||manifest.FullName!="SHA256SUMS.txt"||manifest.Length<1||manifest.Length>MaxManifest)throw BadPackage();
    string content;
    using(var input=manifest.Open())using(var w=new MemoryStream()){var b=new byte[4096];int n;while((n=input.Read(b,0,b.Length))>0){ct.ThrowIfCancellationRequested();if(w.Length+n>MaxManifest)throw BadPackage();w.Write(b,0,n);}if(w.Length!=manifest.Length)throw BadPackage();content=new UTF8Encoding(false,true).GetString(w.ToArray());}
    entries.Remove("SHA256SUMS.txt");var buffer=new byte[131072];int count=0;
    using(var reader=new StringReader(content)){string line;while((line=reader.ReadLine())!=null){
     ct.ThrowIfCancellationRequested();if(line.Length<67||line.Substring(64,2)!="  "||!Hex.IsMatch(line.Substring(0,64)))throw BadPackage();
     string name=line.Substring(66);ZipArchiveEntry e;if(!entries.TryGetValue(name,out e)||e.FullName!=name)throw BadPackage();
     using(var sha=SHA256.Create())using(var input=e.Open()){long actual=0;int n;while((n=input.Read(buffer,0,buffer.Length))>0){ct.ThrowIfCancellationRequested();actual+=n;if(actual>e.Length)throw BadPackage();sha.TransformBlock(buffer,0,n,buffer,0);}sha.TransformFinalBlock(new byte[0],0,0);if(actual!=e.Length||Digest(sha)!=line.Substring(0,64))throw BadPackage();}
     entries.Remove(name);count++;
    }}
    if(entries.Count!=0||count!=zip.Entries.Count-1)throw BadPackage();
   }}
  }
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
  static extern SafeFileHandle CreateFileW(string file,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
  internal static void WriteInternetMark(string file){
   // .NET Framework FileStream paths reject ADS colons; use the supported Win32 file handle API.
   using(var handle=CreateFileW(file+":Zone.Identifier",0x40000000,1,IntPtr.Zero,1,0x80,IntPtr.Zero)){
    if(handle.IsInvalid)throw new UpdateFailure("Не удалось сохранить метку Internet Zone. ZIP не сохранён.");
    using(var f=new FileStream(handle,FileAccess.Write)){var bytes=Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\n");f.Write(bytes,0,bytes.Length);f.Flush(true);}
   }
  }
  internal static bool HasInternetMark(string file){
   using(var handle=CreateFileW(file+":Zone.Identifier",0x80000000,1,IntPtr.Zero,3,0x80,IntPtr.Zero)){
    if(handle.IsInvalid)return false;using(var f=new FileStream(handle,FileAccess.Read))using(var r=new StreamReader(f,Encoding.ASCII)){return r.ReadToEnd().Contains("ZoneId=3");}
   }
  }
  static void NoReparse(string p){if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new UpdateFailure("Папка загрузок является ссылкой. Сохранение отменено.");}
  internal static void VerifySaved(UpdateRelease release,CancellationToken ct){
   string dir=DownloadFolder;NoReparse(Paths.Root);NoReparse(dir);string path=Path.Combine(dir,release.Name);NoReparse(path);ct.ThrowIfCancellationRequested();
   using(var hold=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
    if(hold.Length!=release.Size||Installer.FileHash(path,ct)!=release.Hash)throw new UpdateFailure("Сохранённый ZIP не соответствует релизу. Переместите старый ZIP из папки загрузок и скачайте обновление заново.");
    ValidateArchive(path,ct);
   }
  }
  public static string DownloadFolder {get{return Path.Combine(Paths.Root,"updates");}}
  public async Task<string> Download(UpdateRelease release,CancellationToken ct,Action<int> progress){
   if(release==null||release.Version.CompareTo(ReleaseVersion.Parse(CurrentTag))<=0||release.Name!=AssetName(release.Version)||release.Url!=ExpectedUrl(release.Version)||!Hex.IsMatch(release.Hash)||release.Size<1||release.Size>MaxArchive)throw BadRelease();
   ct.ThrowIfCancellationRequested();
   // Only the user data subfolder is touched, never the running program, model, DPAPI, settings or ledger.
   string dir=DownloadFolder;Directory.CreateDirectory(Paths.Root);NoReparse(Paths.Root);Directory.CreateDirectory(dir);NoReparse(dir);
   string destination=Path.Combine(dir,release.Name);
   if(File.Exists(destination)||Directory.Exists(destination))throw new UpdateFailure("ZIP с этим именем уже есть. Переместите старый файл из папки загрузок, чтобы скачать заново.");
   string partial=Path.Combine(dir,"download-"+Guid.NewGuid().ToString("N")+".partial");bool own=false;
   try{
    using(var limit=CancellationTokenSource.CreateLinkedTokenSource(ct)){
     limit.CancelAfter(TimeSpan.FromMinutes(30));var token=limit.Token;
     try{
      using(var response=await Open(new Uri(release.Url),true,token).ConfigureAwait(false))using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false)){
       long? len=response.Content.Headers.ContentLength;if(len.HasValue&&len.Value!=release.Size)throw new UpdateFailure("Размер ZIP не совпадает с GitHub.");
       using(var f=new FileStream(partial,FileMode.CreateNew,FileAccess.Write,FileShare.None)){own=true;using(var sha=SHA256.Create()){
        byte[] buffer=new byte[262144];long bytes=0;int n,last=-1;while((n=await Read(stream,buffer,token).ConfigureAwait(false))>0){
         bytes+=n;if(bytes>release.Size)throw new UpdateFailure("Размер ZIP не совпадает с GitHub.");f.Write(buffer,0,n);sha.TransformBlock(buffer,0,n,buffer,0);
         int pct=(int)(bytes*100/release.Size);if(pct!=last){last=pct;if(progress!=null)progress(pct);}
        }
        sha.TransformFinalBlock(new byte[0],0,0);if(bytes!=release.Size||Digest(sha)!=release.Hash)throw new UpdateFailure("Размер или SHA-256 не совпадает. ZIP не сохранён.");f.Flush(true);
       }}
      }
      token.ThrowIfCancellationRequested();
      try{ValidateArchive(partial,token);}catch(UpdateFailure){throw;}catch(OperationCanceledException){throw;}catch(Exception){throw BadPackage();}
      // Preserve Windows Internet Zone/SmartScreen checks. Fail closed if writing this mark is not supported.
      if(Environment.OSVersion.Platform==PlatformID.Win32NT)WriteInternetMark(partial);
      token.ThrowIfCancellationRequested();NoReparse(dir);File.Move(partial,destination);own=false;
      return destination;
     }catch(OperationCanceledException){ct.ThrowIfCancellationRequested();throw new UpdateFailure("Загрузка не завершилась за 30 минут.");}
    }
   }finally{if(own)try{File.Delete(partial);}catch{}}
  }
 }
}
