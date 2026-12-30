using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ChatVoice {
 internal sealed class QwenMember {public string path{get;set;}public string destination{get;set;}public long bytes{get;set;}public string sha256{get;set;}}
 internal sealed class QwenAsset {
  public string kind{get;set;}public string filename{get;set;}public string url{get;set;}public long bytes{get;set;}public string sha256{get;set;}public List<QwenMember> members{get;set;}
 }
 internal sealed class QwenManifest {public int schema{get;set;}public long download_bytes{get;set;}public List<QwenAsset> assets{get;set;}}
 internal sealed class QwenProgress {public string Stage;public long Completed,Total;}
 internal static class QwenPack {
  public const string ManifestSha="e5672f10686b74098c392c2cd904f23a319719e11175f39741368d65e8fe584b",ModelRevision="5d83992436eae1d760afd27aff78a71d676296fc",ModelId="Qwen/Qwen3-TTS-12Hz-0.6B-Base";
  public const string GgufRevision="b7ee2e8c7459c3bea99da23e3d178125a7d1713c",GgufId="Serveurperso/Qwen3-TTS-GGUF";
  public const long RequiredFree=5L*1024*1024*1024;
  const string Child="ChatVoice-Qwen-GPU",Owner=".chatvoice-qwen-owner";
  const string WorkerRel="bin/QwenWorker.exe";
  static readonly byte[] OwnerData=Encoding.ASCII.GetBytes("ChatVoice Studio native Qwen pack v1\n");
  static readonly Regex Hex=new Regex(@"\A[0-9a-f]{64}\z",RegexOptions.CultureInvariant);
  static readonly Regex StageName=new Regex(@"\Astage-[0-9a-f]{32}\z",RegexOptions.CultureInvariant);
  static readonly SemaphoreSlim Gate=new SemaphoreSlim(1,1);
  static int activeLeases;
  static readonly string[] BinNames={"ggml-base.dll","ggml-cpu.dll","ggml-cuda.dll","ggml.dll","qwen.dll","msvcp140.dll","vcomp140.dll","vcruntime140.dll","vcruntime140_1.dll","cudart64_12.dll","cublas64_12.dll","cublasLt64_12.dll"};
  static readonly string[] QuantNames={"Q4_K_M","Q8_0"};
  static IOException Bad(string detail){return new IOException("Qwen3: "+detail);}
  internal static byte[] Resource(string name,int max){using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){if(input==null||input.Length<1||input.Length>max)throw Bad("отсутствует встроенный ресурс.");var bytes=new byte[(int)input.Length];int pos=0,n;while(pos<bytes.Length&&(n=input.Read(bytes,pos,bytes.Length-pos))>0)pos+=n;if(pos!=bytes.Length)throw Bad("неполный ресурс.");return bytes;}}
  internal static string Sha(byte[] b){using(var h=SHA256.Create())return ConvertHash(h.ComputeHash(b));}
  static string ConvertHash(byte[] b){return BitConverter.ToString(b).Replace("-","").ToLowerInvariant();}
  static string StreamSha(Stream f,CancellationToken ct){using(var sha=SHA256.Create()){byte[] b=new byte[1024*1024];int n;while((n=f.Read(b,0,b.Length))>0){ct.ThrowIfCancellationRequested();sha.TransformBlock(b,0,n,b,0);}sha.TransformFinalBlock(new byte[0],0,0);return ConvertHash(sha.Hash);}}
  internal static string FileSha(string p,CancellationToken ct){QwenSandbox.NoLinks(p);using(var f=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read))return StreamSha(f,ct);}
  static bool Within(string root,string full){return Path.GetFullPath(full).StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);}
  internal static bool SafeRelative(string text){
   if(String.IsNullOrEmpty(text)||text.Length>500||text.Contains("\\")||text.StartsWith("/")||text.Contains(":")||text.Contains("\0"))return false;
   foreach(string seg in text.Split('/')){if(seg==""||seg=="."||seg==".."||seg.EndsWith(".")||seg.EndsWith(" ")||seg.Length>200||seg.Any(ch=>char.IsControl(ch)||"<>\"|?*".IndexOf(ch)>=0))return false;
    string stem=seg.Split('.')[0].ToLowerInvariant();if(new[]{"con","prn","aux","nul","conin$","conout$"}.Contains(stem)||stem.Length==4&&(stem.StartsWith("com",StringComparison.Ordinal)||stem.StartsWith("lpt",StringComparison.Ordinal))&&(Char.IsDigit(stem[3])||"¹²³".Contains(stem[3])))return false;}
   return true;
  }
  static string Join(string root,string rel){if(!SafeRelative(rel))throw Bad("недопустимый путь.");string dest=Path.GetFullPath(Path.Combine(root,rel.Replace('/',Path.DirectorySeparatorChar)));if(!Within(root,dest))throw Bad("путь вне пакета.");QwenSandbox.NoLinks(dest);return dest;}
  public static string Quant(Config c){return c!=null&&c.QwenQuant=="Q8_0"?"Q8_0":"Q4_K_M";}
  public static string RootFor(Config c){
   string input=c==null||String.IsNullOrWhiteSpace(c.QwenPackParent)?Paths.Root:c.QwenPackParent;
   if(String.IsNullOrWhiteSpace(input)||!Regex.IsMatch(input,@"\A[A-Za-z]:[\\/]",RegexOptions.CultureInvariant)||input.StartsWith(@"\\",StringComparison.Ordinal)||input.Substring(2).Contains(":"))throw Bad("выберите локальную папку на диске NTFS.");
   string tail=input.Substring(3).Replace('\\','/').TrimEnd('/');if(tail.Length!=0&&!SafeRelative(tail))throw Bad("недопустимая папка для GPU.");
   string parent=Path.GetFullPath(input);QwenSandbox.NoLinks(parent);
   foreach(var special in new[]{Environment.SpecialFolder.Windows,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86}){string forbidden=Environment.GetFolderPath(special);if(!String.IsNullOrEmpty(forbidden)&&(String.Equals(parent.TrimEnd(Path.DirectorySeparatorChar),forbidden.TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase)||Within(forbidden,parent)))throw Bad("не выбирайте системную папку Windows.");}
   if(!Directory.Exists(parent))throw Bad("папка установки не существует.");
   var drive=new DriveInfo(Path.GetPathRoot(parent));if(!drive.IsReady||drive.DriveType!=DriveType.Fixed||!drive.DriveFormat.Equals("NTFS",StringComparison.OrdinalIgnoreCase))throw Bad("GPU pack нужен локальный диск NTFS.");
   string root=Join(parent,Child);if(!String.Equals(Path.GetFileName(root),Child,StringComparison.Ordinal)||!String.Equals(Path.GetDirectoryName(root),parent.TrimEnd(Path.DirectorySeparatorChar)==Path.GetPathRoot(parent).TrimEnd(Path.DirectorySeparatorChar)?Path.GetPathRoot(parent):parent.TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))throw Bad("неожиданный путь пакета.");
   return root;
  }
  public static string Installed(Config c){return RootFor(c);}
  public static string Worker(Config c){return Join(RootFor(c),WorkerRel);}
  static string[] ModelNames(string q){return new[]{"qwen-talker-0.6b-base-"+q+".gguf","qwen-tokenizer-12hz-"+q+".gguf"};}
  static bool ModelFor(QwenAsset a,string q){return a.kind=="model"&&ModelNames(q).Contains(a.filename);}
  static Uri AssetUri(QwenAsset a){
   Uri uri;if(a==null||!Uri.TryCreate(a.url,UriKind.Absolute,out uri)||uri.Scheme!="https"||!uri.IsDefaultPort||uri.UserInfo!=""||uri.Query!=""||uri.Fragment!=""||!SafeRelative(a.filename)||a.filename.Contains("/")||a.bytes<1||a.bytes>2L*1024*1024*1024||a.sha256==null||!Hex.IsMatch(a.sha256)||!Uri.UnescapeDataString(uri.Segments.Last()).Equals(a.filename,StringComparison.Ordinal))throw Bad("неверный lock manifest.");
   if(a.kind=="wheel"){if(!a.filename.EndsWith(".whl",StringComparison.Ordinal)||uri.Host!="files.pythonhosted.org"||!uri.AbsolutePath.StartsWith("/packages/",StringComparison.Ordinal))throw Bad("неизвестный wheel.");}
   else if(a.kind=="native-zip"){if(uri.Host!="github.com"||!uri.AbsolutePath.StartsWith("/thenem1roff/chatvoice-studio/releases/download/",StringComparison.Ordinal)||!a.filename.EndsWith(".zip",StringComparison.Ordinal))throw Bad("неизвестный native ZIP.");}
   else if(a.kind=="model"||a.kind=="model-notice"){if(uri.AbsoluteUri!="https://huggingface.co/"+GgufId+"/resolve/"+GgufRevision+"/"+a.filename||!(a.kind=="model"&&QuantNames.Any(q=>ModelNames(q).Contains(a.filename))||a.kind=="model-notice"&&a.filename=="README.md"))throw Bad("неизвестные веса.");}
   else throw Bad("неизвестный ресурс.");
   return uri;
  }
  static string Destination(QwenAsset a){return a.kind=="model"?"downloads/"+a.filename:"licenses/model-README.md";}
  static bool AllowedMemberDestination(string d){
   if(!SafeRelative(d))return false;
   return BinNames.Any(n=>d=="bin/"+n)||new[]{"licenses/realtimetts-qwen-native-LICENSE.txt","licenses/nvidia-cuda-runtime-cu12-LICENSE.txt","licenses/nvidia-cublas-cu12-LICENSE.txt","licenses/native-build-LICENSE.txt","licenses/native-build-NOTICE.txt","licenses/microsoft-crt-NOTICE.txt"}.Contains(d);
  }
  internal static QwenManifest ReadManifest(){
   byte[] raw=Resource("ChatVoice.Assets.QwenNativeLock.json",128*1024);if(Sha(raw)!=ManifestSha)throw Bad("lock manifest повреждён.");
   var m=new JavaScriptSerializer{MaxJsonLength=128*1024}.Deserialize<QwenManifest>(new UTF8Encoding(false,true).GetString(raw));
   if(m==null||m.schema!=2||m.assets==null||m.assets.Count!=8||m.assets.Any(a=>a==null)||m.download_bytes!=m.assets.Sum(x=>x.bytes))throw Bad("неверная версия lock manifest.");
   var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var dest=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(var a in m.assets){AssetUri(a);if(!files.Add(a.filename))throw Bad("дубли в lock manifest.");
    if(a.kind=="wheel"||a.kind=="native-zip"){if(a.members==null||a.members.Count<1||a.members.Count>30)throw Bad("пустой архив.");var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
     foreach(var x in a.members){if(x==null||!SafeRelative(x.path)||!paths.Add(x.path)||!AllowedMemberDestination(x.destination)||!dest.Add(x.destination)||x.bytes<1||x.bytes>800L*1024*1024||x.sha256==null||!Hex.IsMatch(x.sha256))throw Bad("недопустимая запись архива.");}}
    else{if(a.members!=null&&a.members.Count!=0||!dest.Add(Destination(a)))throw Bad("неверные веса.");}
   }
   if(!BinNames.All(n=>dest.Contains("bin/"+n))||!QuantNames.All(q=>m.assets.Count(a=>ModelFor(a,q))==2)||m.assets.Count(a=>a.kind=="model-notice")!=1)throw Bad("неполный пакет.");
   return m;
  }
  static bool RedirectAllowed(QwenAsset asset,Uri next){if(next==null||!next.IsAbsoluteUri||next.Scheme!="https"||!next.IsDefaultPort||next.UserInfo!=""||next.Fragment!="")return false;string origin=AssetUri(asset).Host;
   return next.Host==origin||asset.kind.StartsWith("model",StringComparison.Ordinal)&&new[]{"us.aws.cdn.hf.co","cdn-lfs.hf.co","cdn-lfs-us-1.hf.co","cdn-lfs.huggingface.co","cas-bridge.xethub.hf.co"}.Contains(next.Host)||asset.kind=="native-zip"&&new[]{"release-assets.githubusercontent.com","objects.githubusercontent.com"}.Contains(next.Host);}
  static async Task<HttpResponseMessage> Open(HttpClient client,QwenAsset asset,CancellationToken ct){
   Uri uri=AssetUri(asset);for(int i=0;i<6;i++){using(var req=new HttpRequestMessage(HttpMethod.Get,uri)){req.Headers.TryAddWithoutValidation("User-Agent","ChatVoiceStudio-QwenSetup");req.Headers.TryAddWithoutValidation("Accept-Encoding","identity");var response=await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
    if(response.StatusCode==HttpStatusCode.OK)return response;int status=(int)response.StatusCode;if(status>=300&&status<=399){var loc=response.Headers.Location;response.Dispose();Uri next=loc==null?null:loc.IsAbsoluteUri?loc:new Uri(uri,loc);if(!RedirectAllowed(asset,next))throw Bad("недопустимое перенаправление.");uri=next;continue;}response.Dispose();throw Bad("поставщик недоступен: HTTP "+status+".");}}
   throw Bad("слишком много перенаправлений.");
  }
  static bool Good(string p,long bytes,string sha,CancellationToken ct){try{QwenSandbox.NoLinks(p);return File.Exists(p)&&new FileInfo(p).Length==bytes&&FileSha(p,ct)==sha;}catch(OperationCanceledException){throw;}catch{return false;}}
  static bool GoodMember(string root,QwenMember x,CancellationToken ct){return Good(Join(root,x.destination),x.bytes,x.sha256,ct);}
  static bool CurrentMarker(string root){string p=Join(root,Owner);return File.Exists(p)&&new FileInfo(p).Length==OwnerData.Length&&File.ReadAllBytes(p).SequenceEqual(OwnerData);}
  static void RequireOwner(string root){QwenSandbox.NoLinks(root);if(!Directory.Exists(root)||!CurrentMarker(root))throw Bad("папка не принадлежит ChatVoice Qwen pack.");}
  static void CreateRoot(string root){
   QwenSandbox.NoLinks(root);
   if(Directory.Exists(root)){if(CurrentMarker(root))return;if(Directory.EnumerateFileSystemEntries(root).Any())throw Bad("существующая папка не принадлежит ChatVoice.");}
   else Directory.CreateDirectory(root);
   using(var f=new FileStream(Join(root,Owner),FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(OwnerData,0,OwnerData.Length);f.Flush(true);}
  }
  static void EnsureDirs(string root,params string[] dirs){foreach(var d in dirs){var p=Join(root,d);Directory.CreateDirectory(p);QwenSandbox.NoLinks(p);}}
  static void Report(Action<QwenProgress> cb,string stage,long done,long total){if(cb!=null)cb(new QwenProgress{Stage=stage,Completed=done,Total=total});}
  static async Task Download(HttpClient client,QwenAsset asset,string target,long prior,long total,Action<QwenProgress> progress,CancellationToken ct){
   QwenSandbox.NoLinks(target);using(var limit=CancellationTokenSource.CreateLinkedTokenSource(ct)){limit.CancelAfter(TimeSpan.FromMinutes(90));var token=limit.Token;
    try{using(var resp=await Open(client,asset,token).ConfigureAwait(false)){
     if(resp.Content.Headers.ContentLength.HasValue&&resp.Content.Headers.ContentLength.Value!=asset.bytes||resp.Content.Headers.ContentEncoding.Any(x=>!x.Equals("identity",StringComparison.OrdinalIgnoreCase)))throw Bad("неверный размер или кодировка ответа.");
     using(var stream=await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))using(token.Register(()=>{try{stream.Dispose();}catch{}}))using(var dst=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,1024*1024,true))using(var hash=SHA256.Create()){
      long count=0;var buffer=new byte[1024*1024];int n;while((n=await stream.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0){token.ThrowIfCancellationRequested();count+=n;if(count>asset.bytes)throw Bad("превышен размер файла.");hash.TransformBlock(buffer,0,n,buffer,0);await dst.WriteAsync(buffer,0,n,token).ConfigureAwait(false);Report(progress,"Загрузка "+asset.filename,prior+count,total);}
      hash.TransformFinalBlock(new byte[0],0,0);if(count!=asset.bytes||ConvertHash(hash.Hash)!=asset.sha256)throw Bad("SHA-256 или размер не совпадает.");dst.Flush(true);
     }
    }}catch{ct.ThrowIfCancellationRequested();if(limit.IsCancellationRequested)throw Bad("истекло время загрузки.");throw;}
   }
  }
  static bool SafeEntry(ZipArchiveEntry e){int attrs=e.ExternalAttributes;int unix=(attrs>>16)&0xf000;return (unix==0||unix==0x8000||unix==0x4000)&&(attrs&0x400)==0;}
  // Exact allowlisted members only. No Python/runtime executable other than verified owned worker.
  internal static void ExtractArchive(string archive,string stage,QwenAsset a,CancellationToken ct){
   using(var f=new FileStream(archive,FileMode.Open,FileAccess.Read,FileShare.Read)){
    if(f.Length!=a.bytes||StreamSha(f,ct)!=a.sha256)throw Bad("архив повреждён.");f.Position=0;
    using(var z=new ZipArchive(f,ZipArchiveMode.Read,false)){
     var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.Ordinal);
     if(z.Entries.Count>20000)throw Bad("слишком много файлов.");
     foreach(var e in z.Entries){ct.ThrowIfCancellationRequested();string name=e.FullName.TrimEnd('/');if(!SafeRelative(name)||!SafeEntry(e)||!names.Add(name))throw Bad("небезопасный путь ZIP.");if(e.FullName.EndsWith("/",StringComparison.Ordinal)){if(e.Length!=0)throw Bad("неверная папка ZIP.");continue;}entries.Add(e.FullName,e);}
     foreach(var x in a.members){ct.ThrowIfCancellationRequested();if(x==null||!SafeRelative(x.path)||!AllowedMemberDestination(x.destination)||x.sha256==null||!Hex.IsMatch(x.sha256)||x.bytes<1||x.bytes>800L*1024*1024)throw Bad("неверная запись ZIP.");ZipArchiveEntry e;if(!entries.TryGetValue(x.path,out e)||e.Length!=x.bytes)throw Bad("в архиве нет ожидаемого файла.");
      string dest=Join(stage,x.destination);Directory.CreateDirectory(Path.GetDirectoryName(dest));QwenSandbox.NoLinks(dest);using(var src=e.Open())using(var dst=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None))using(var hash=SHA256.Create()){
       byte[] b=new byte[1024*1024];long count=0;int n;while((n=src.Read(b,0,b.Length))>0){ct.ThrowIfCancellationRequested();count+=n;if(count>x.bytes)throw Bad("неверный размер ZIP.");hash.TransformBlock(b,0,n,b,0);dst.Write(b,0,n);}hash.TransformFinalBlock(new byte[0],0,0);if(count!=x.bytes||ConvertHash(hash.Hash)!=x.sha256)throw Bad("контрольная сумма файла ZIP не совпадает.");dst.Flush(true);}
     }
    }
   }
  }
  sealed class ExpectedFile {public string Rel;public long Size;public string Hash;public byte[] Data;}
  static ExpectedFile Expected(string rel,byte[] b){return new ExpectedFile{Rel=rel,Size=b.Length,Hash=Sha(b),Data=b};}
  static List<ExpectedFile> Embedded(){return new List<ExpectedFile>{
   Expected(WorkerRel,Resource("ChatVoice.Assets.QwenWorker.exe",32*1024*1024)),
   Expected("licenses/model-LICENSE.txt",Resource("ChatVoice.Assets.QwenLicense.txt",32768)),
   Expected("licenses/qwentts-cpp-LICENSE.txt",Resource("ChatVoice.Assets.QwenNativeLicense.txt",32768)),
   Expected("licenses/ggml-LICENSE.txt",Resource("ChatVoice.Assets.QwenGgmlLicense.txt",32768)),
   Expected("licenses/upstream-lock.json",Resource("ChatVoice.Assets.QwenNativeLock.json",128*1024))
  };}
  static IEnumerable<ExpectedFile> ExpectedFiles(QwenManifest m,string q){
   foreach(var a in m.assets){if(a.members!=null){foreach(var x in a.members)yield return new ExpectedFile{Rel=x.destination,Size=x.bytes,Hash=x.sha256};}
    else if(ModelFor(a,q)||a.kind=="model-notice")yield return new ExpectedFile{Rel=Destination(a),Size=a.bytes,Hash=a.sha256};}
   foreach(var x in Embedded())yield return x;
  }
  static HashSet<string> AllKnown(QwenManifest m){
   var s=new HashSet<string>(StringComparer.OrdinalIgnoreCase){Owner};
   foreach(var a in m.assets){if(a.members!=null)foreach(var x in a.members)s.Add(x.destination);else s.Add(Destination(a));}
   foreach(var x in Embedded())s.Add(x.Rel);return s;
  }
  static void ExactBin(string root,QwenManifest m,bool requireAll){
   string dir=Join(root,"bin");var allowed=new HashSet<string>(m.assets.Where(a=>a.members!=null).SelectMany(a=>a.members).Where(x=>x.destination.StartsWith("bin/",StringComparison.Ordinal)).Select(x=>x.destination.Substring(4)),StringComparer.Ordinal);
   allowed.Add("QwenWorker.exe");if(!Directory.Exists(dir)){if(requireAll)throw Bad("нет runtime.");return;}
   int count=0;foreach(string p in Directory.EnumerateFileSystemEntries(dir)){QwenSandbox.NoLinks(p);if(!File.Exists(p)||!allowed.Contains(Path.GetFileName(p)))throw Bad("неизвестный файл в runtime; удалите его вручную.");count++;}if(requireAll&&count!=allowed.Count)throw Bad("runtime неполный.");
  }
  static void ExactTree(string root,QwenManifest m,bool requireAll,bool allowStage){
   RequireOwner(root);ExactBin(root,m,requireAll);var allowed=AllKnown(m);
   foreach(string p in Directory.EnumerateFileSystemEntries(root)){QwenSandbox.NoLinks(p);string name=Path.GetFileName(p);if(name==Owner&&File.Exists(p))continue;
    if(new[]{"bin","downloads","licenses"}.Contains(name)&&Directory.Exists(p))continue;
    if(allowStage&&StageName.IsMatch(name)&&Directory.Exists(p)&&CurrentMarker(p))continue;
    throw Bad("неизвестный файл в GPU pack: "+name+".");
   }
   foreach(string d in new[]{"downloads","licenses"}){var dir=Join(root,d);if(!Directory.Exists(dir)){if(requireAll)throw Bad("нет "+d+".");continue;}
    foreach(string p in Directory.EnumerateFileSystemEntries(dir)){QwenSandbox.NoLinks(p);if(!File.Exists(p)||!allowed.Contains(d+"/"+Path.GetFileName(p)))throw Bad("неизвестный файл в "+d+".");}
   }
  }
  public static bool LooksInstalled(Config c){try{var r=RootFor(c);RequireOwner(r);var m=ReadManifest();ExactTree(r,m,true,false);return ExpectedFiles(m,Quant(c)).All(x=>{var p=Join(r,x.Rel);return File.Exists(p)&&new FileInfo(p).Length==x.Size&&(x.Data==null||Good(p,x.Size,x.Hash,CancellationToken.None));});}catch{return false;}}
  sealed class Lease:IDisposable{readonly List<FileStream> Files=new List<FileStream>();int armed,disposed;public void Add(FileStream f){Files.Add(f);}public void Arm(){armed=1;Interlocked.Increment(ref activeLeases);}public void Dispose(){if(Interlocked.Exchange(ref disposed,1)!=0)return;try{foreach(var f in Files)f.Dispose();}finally{Files.Clear();if(armed!=0)Interlocked.Decrement(ref activeLeases);}}}
  public static IDisposable VerifyAndPin(Config c,CancellationToken ct){
   Gate.Wait(ct);var lease=new Lease();try{var r=RootFor(c);RequireOwner(r);var m=ReadManifest();ExactTree(r,m,true,false);
    foreach(var x in ExpectedFiles(m,Quant(c))){ct.ThrowIfCancellationRequested();string p=Join(r,x.Rel);var f=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read);lease.Add(f);if(f.Length!=x.Size||StreamSha(f,ct)!=x.Hash)throw Bad("файл повреждён: "+Path.GetFileName(p)+". Переустановите GPU.");
    }ExactTree(r,m,true,false);lease.Arm();return lease;
   }catch{lease.Dispose();throw;}finally{Gate.Release();}
  }
  public static void VerifyInstalled(Config c,CancellationToken ct){using(VerifyAndPin(c,ct)){}}
  static List<QwenAsset> Needed(QwenManifest m,string q,string root,CancellationToken ct){
   var needed=new List<QwenAsset>();foreach(var a in m.assets){if(a.members!=null){if(!a.members.All(x=>GoodMember(root,x,ct)))needed.Add(a);}
    else if(ModelFor(a,q)||a.kind=="model-notice"){if(!Good(Join(root,Destination(a)),a.bytes,a.sha256,ct))needed.Add(a);}}
   return needed;
  }
  // Estimate maximum for selected quant; does not hash installed multi-GB files on UI thread.
  public static long DownloadBytesFor(Config c){var m=ReadManifest();return m.assets.Where(a=>a.members!=null||ModelFor(a,Quant(c))||a.kind=="model-notice").Sum(a=>a.bytes);}
  static void WriteEmbedded(string stage,ExpectedFile x){string p=Join(stage,x.Rel);using(var f=new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(x.Data,0,x.Data.Length);f.Flush(true);}}
  static void SafeDelete(string p){QwenSandbox.NoLinks(p);if(File.Exists(p))File.Delete(p);}
  static void RemoveEmpty(string p){QwenSandbox.NoLinks(p);if(Directory.Exists(p)&&!Directory.EnumerateFileSystemEntries(p).Any())Directory.Delete(p);}
  static void CleanStage(string stage,QwenManifest m){
   if(!Directory.Exists(stage))return;RequireOwner(stage);if(!StageName.IsMatch(Path.GetFileName(stage)))throw Bad("неизвестная временная папка.");
   foreach(var rel in AllKnown(m).Where(x=>x!=Owner))SafeDelete(Join(stage,rel));
   foreach(var a in m.assets)SafeDelete(Join(stage,"archive/"+a.filename));
   foreach(var d in new[]{"bin","downloads","licenses","archive"})RemoveEmpty(Join(stage,d));
   // Never erase unknown files or recursively delete. Retain marker if any leftovers.
   if(Directory.EnumerateFileSystemEntries(stage).All(p=>Path.GetFileName(p)==Owner)){SafeDelete(Join(stage,Owner));RemoveEmpty(stage);}
  }
  static void Promote(string stage,string root,string rel){
   string src=Join(stage,rel),dst=Join(root,rel);if(!File.Exists(src))return;
   Directory.CreateDirectory(Path.GetDirectoryName(dst));QwenSandbox.NoLinks(dst);
   if(File.Exists(dst)){File.Replace(src,dst,null,false);}else File.Move(src,dst);
  }
  public static async Task Setup(Config c,Action<QwenProgress> progress,CancellationToken ct){
   // Capture paths and quant before await: Config can be edited in UI.
   string root=RootFor(c),q=Quant(c);await Gate.WaitAsync(ct).ConfigureAwait(false);
   string stage=null;QwenManifest m=null;
   try{
    if(Volatile.Read(ref activeLeases)!=0)throw Bad("остановите GPU-озвучку перед изменением пакета.");
    m=ReadManifest();CreateRoot(root);ExactTree(root,m,false,true);EnsureDirs(root,"bin","downloads","licenses");
    foreach(var p in Directory.EnumerateDirectories(root,"stage-*")){if(StageName.IsMatch(Path.GetFileName(p))&&CurrentMarker(p)){try{CleanStage(p,m);}catch(IOException){}catch(UnauthorizedAccessException){}}}
    ExactTree(root,m,false,false);
    var needed=await Task.Run(()=>Needed(m,q,root,ct),ct).ConfigureAwait(false);var embedded=Embedded().Where(x=>!Good(Join(root,x.Rel),x.Size,x.Hash,ct)).ToList();
    long total=needed.Sum(a=>a.bytes),additional=needed.Sum(a=>a.bytes+(a.members==null?0:a.members.Sum(x=>x.bytes)))+embedded.Sum(x=>x.Size);
    if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<additional+128L*1024*1024)throw Bad("недостаточно места для безопасной установки.");
    Report(progress,"Подготовка проверенного GPU pack",0,total);
    if(needed.Count==0&&embedded.Count==0){ExactTree(root,m,true,false);Report(progress,"GPU pack уже установлен",total,total);return;}
    stage=Join(root,"stage-"+Guid.NewGuid().ToString("N"));CreateRoot(stage);EnsureDirs(stage,"bin","downloads","licenses","archive");
    long done=0;using(var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,Credentials=null,AutomaticDecompression=DecompressionMethods.None}){Timeout=Timeout.InfiniteTimeSpan}){
     foreach(var a in needed){ct.ThrowIfCancellationRequested();string file=Join(stage,a.members!=null?"archive/"+a.filename:Destination(a));await Download(client,a,file,done,total,progress,ct).ConfigureAwait(false);done+=a.bytes;
      if(a.members!=null){Report(progress,"Проверка "+a.filename,done,total);await Task.Run(()=>ExtractArchive(file,stage,a,ct),ct).ConfigureAwait(false);SafeDelete(file);}
     }
    }
    foreach(var x in embedded){ct.ThrowIfCancellationRequested();WriteEmbedded(stage,x);}
    // Each promotion is same-volume atomic. Existing valid files remain usable; interrupted
    // pair/runtime is never runnable because pinning checks the complete selected set.
    foreach(var x in ExpectedFiles(m,q)){ct.ThrowIfCancellationRequested();string p=Join(stage,x.Rel);if(File.Exists(p)&&!Good(p,x.Size,x.Hash,ct))throw Bad("повреждён staging.");if(!File.Exists(p)&&!Good(Join(root,x.Rel),x.Size,x.Hash,ct))throw Bad("неполный staging.");}
    // Gate prevents verification concurrently. Leases (FileShare.Read) prohibit replacement of running DLLs/models.
    foreach(var x in ExpectedFiles(m,q)){ct.ThrowIfCancellationRequested();if(!Good(Join(root,x.Rel),x.Size,x.Hash,ct))Promote(stage,root,x.Rel);}
    CleanStage(stage,m);if(Directory.Exists(stage))throw Bad("временная папка содержит неизвестные файлы.");stage=null;
    ExactTree(root,m,true,false);
    foreach(var x in ExpectedFiles(m,q)){ct.ThrowIfCancellationRequested();if(!Good(Join(root,x.Rel),x.Size,x.Hash,ct))throw Bad("установка не завершена.");}
    Report(progress,"GPU pack проверен",total,total);
   }finally{if(stage!=null&&m!=null){try{CleanStage(stage,m);}catch(IOException){}catch(UnauthorizedAccessException){}}Gate.Release();}
  }
  public static void Uninstall(Config c){
   string root=RootFor(c);Gate.Wait();try{if(Volatile.Read(ref activeLeases)!=0)throw Bad("остановите GPU-озвучку перед удалением пакета.");if(!Directory.Exists(root))return;RequireOwner(root);var m=ReadManifest();ExactBin(root,m,false);
    // Exact known files only; no recursive delete, user files retained.
    foreach(var p in Directory.EnumerateDirectories(root,"stage-*")){if(StageName.IsMatch(Path.GetFileName(p))&&CurrentMarker(p))CleanStage(p,m);}
    foreach(var rel in AllKnown(m).Where(x=>x!=Owner))SafeDelete(Join(root,rel));
    foreach(var d in new[]{"bin","downloads","licenses"})RemoveEmpty(Join(root,d));
    QwenSandbox.DeleteProfile(root);
    if(Directory.EnumerateFileSystemEntries(root).All(p=>Path.GetFileName(p)==Owner)){SafeDelete(Join(root,Owner));RemoveEmpty(root);}
   }finally{Gate.Release();}
  }
 }
}
