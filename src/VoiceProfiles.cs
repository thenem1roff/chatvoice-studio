using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ChatVoice {
 public sealed class VoiceCatalogEntry {
  public string Id {get;set;} public string Name {get;set;} public string Language {get;set;}
  public string Commit {get;set;} public string Sha256 {get;set;} public int Size {get;set;}
  public string Source {get;set;} public string Attribution {get;set;} public string Origin {get;set;}
  public string License {get;set;} public bool RedistributionApproved {get;set;} public bool Synthetic {get;set;}
  internal VoiceCatalogEntry Copy(){return (VoiceCatalogEntry)MemberwiseClone();}
 }
 public sealed class VoiceCatalogDocument {
  public int Schema {get;set;} public string Format {get;set;}
  public string ModelSha256 {get;set;} public string RuntimeSha256 {get;set;}
  public List<VoiceCatalogEntry> Voices {get;set;}
 }
 public static class VoiceCatalog {
  public const int MaxCatalogEntries=128,MaxInstalled=32,MaxCatalogBytes=256*1024;
  public const string Format="supertonic3-style-bin-v1",ModelFingerprint="128a4ab199deb31373afccc66624a8c21a12907f0ab23d17ea1cb1176317cf9a",RuntimeFingerprint="9b4b2f8872918b49b993f69a8eeec72a3ee480708830e9df480c0b26aee9383f";
  public const string TokenPrefix="Supertonic-profile:";
  public const string RawRoot="https://raw.githubusercontent.com/thenem1roff/chatvoice-studio/";
  public const string CatalogUrl=RawRoot+"main/voice-catalog.json";
  static readonly Regex Hex40=new Regex(@"\A[0-9a-f]{40}\z"),Hex64=new Regex(@"\A[0-9a-f]{64}\z");
  public static bool ValidId(string id){return Config.ValidNeuralProfileId(id);}
  public static string Token(string id){if(!ValidId(id))throw new ArgumentException("Голос: некорректный ID.");return TokenPrefix+id;}
  public static string DecodeToken(string token){if(string.IsNullOrEmpty(token)||!token.StartsWith(TokenPrefix,StringComparison.OrdinalIgnoreCase))return null;var id=token.Substring(TokenPrefix.Length);return ValidId(id)?id:null;}
  public static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
  static bool Visible(string s,int max){if(string.IsNullOrWhiteSpace(s)||s.Length>max)return false;for(int i=0;i<s.Length;i++){char ch=s[i];if(char.IsControl(ch)||char.GetUnicodeCategory(ch)==UnicodeCategory.Format)return false;if(char.IsHighSurrogate(ch)){if(i+1==s.Length||!char.IsLowSurrogate(s[++i]))return false;}else if(char.IsLowSurrogate(ch))return false;}return true;}
  public static void ValidateEntry(VoiceCatalogEntry e){
   if(e==null||!ValidId(e.Id)||!Visible(e.Name,80)||!new[]{"ru","en","multilingual"}.Contains(e.Language)||e.Commit==null||!Hex40.IsMatch(e.Commit)||e.Sha256==null||!Hex64.IsMatch(e.Sha256)||e.Size!=VoiceBinary.SingleSize||!Visible(e.Source,240)||!Visible(e.Attribution,240)||!new[]{"original","consented","licensed"}.Contains(e.Origin)||e.License!="OpenRAIL-M"||!e.RedistributionApproved||!e.Synthetic)
    throw new InvalidDataException("Голоса: неверная запись каталога, формат или условия распространения.");
  }
  public static VoiceCatalogDocument Empty(){return new VoiceCatalogDocument{Schema=1,Format=Format,ModelSha256=ModelFingerprint,RuntimeSha256=RuntimeFingerprint,Voices=new List<VoiceCatalogEntry>()};}
  public static void Validate(VoiceCatalogDocument doc,int limit){
   if(doc==null||doc.Schema!=1||doc.Format!=Format||doc.ModelSha256!=ModelFingerprint||doc.RuntimeSha256!=RuntimeFingerprint||NeuralPack.ModelVoiceFingerprint()!=ModelFingerprint||NeuralPack.RuntimeVoiceFingerprint()!=RuntimeFingerprint||doc.Voices==null||doc.Voices.Count>limit)throw new InvalidDataException("Голоса: каталог не подходит к этой версии модели / движка.");
   var ids=new HashSet<string>(StringComparer.Ordinal);foreach(var e in doc.Voices){ValidateEntry(e);if(!ids.Add(e.Id))throw new InvalidDataException("Голоса: повторяющиеся ID каталога.");}
  }
  public static VoiceCatalogDocument Parse(byte[] data,int limit=MaxCatalogEntries){if(data==null||data.Length>MaxCatalogBytes||data.Length==0)throw new InvalidDataException("Голоса: недопустимый размер каталога.");var doc=J.Read<VoiceCatalogDocument>(new UTF8Encoding(false,true).GetString(data));Validate(doc,limit);return doc;}
  public static Uri AssetUri(VoiceCatalogEntry entry){ValidateEntry(entry);return new Uri(RawRoot+entry.Commit+"/voice-profiles/"+entry.Id+".bin");}
  public static string Label(VoiceCatalogEntry e){return e.Name+" · "+e.Id;}
 }
 public static class VoiceBinary {
  public const int Header=48,TtlBytes=50*256*4,DpBytes=8*16*4,SingleSize=Header+TtlBytes+DpBytes;
  public static void Validate(byte[] data,int speakers){
   if(speakers<1||speakers>10+VoiceCatalog.MaxInstalled||data==null||data.Length!=Header+speakers*(TtlBytes+DpBytes))throw new InvalidDataException("Голоса: неверная длина профиля.");
   using(var reader=new BinaryReader(new MemoryStream(data,false))){
    foreach(long dim in new long[]{speakers,50,256,speakers,8,16})if(reader.ReadInt64()!=dim)throw new InvalidDataException("Голоса: несовместимый заголовок профиля.");
    // The official stock style vectors are L2-normalized (row norms ~1).
    // Reject malformed/extreme finite vectors too, rather than passing untrusted input into native synthesis.
    foreach(var tensor in new[]{new[]{speakers*50,256},new[]{speakers*8,16}})for(int row=0;row<tensor[0];row++){double sum=0;for(int j=0;j<tensor[1];j++){float x=reader.ReadSingle();if(float.IsNaN(x)||float.IsInfinity(x)||Math.Abs(x)>4f)throw new InvalidDataException("Голоса: недопустимые значения профиля.");sum+=(double)x*x;}if(sum<0.0625||sum>16)throw new InvalidDataException("Голоса: недопустимая норма вектора.");}
    if(reader.BaseStream.Position!=data.Length)throw new InvalidDataException("Голоса: лишние данные.");
   }
  }
  public static void Verify(VoiceCatalogEntry e,byte[] data){VoiceCatalog.ValidateEntry(e);if(data==null||data.Length!=e.Size||VoiceCatalog.Hash(data)!=e.Sha256)throw new InvalidDataException("Голоса: SHA-256 или размер профиля не совпадает.");Validate(data,1);}
  static void HeaderFor(BinaryWriter w,int n){foreach(long x in new long[]{n,50,256,n,8,16})w.Write(x);}
  public static byte[] Combine(byte[] stock,IList<byte[]> extras){
   Validate(stock,10);if(extras==null||extras.Count>VoiceCatalog.MaxInstalled)throw new InvalidDataException("Голоса: превышен предел установленных профилей.");
   foreach(var e in extras)Validate(e,1);
   using(var m=new MemoryStream())using(var w=new BinaryWriter(m)){int n=10+extras.Count;HeaderFor(w,n);w.Write(stock,Header,10*TtlBytes);foreach(var e in extras)w.Write(e,Header,TtlBytes);w.Write(stock,Header+10*TtlBytes,10*DpBytes);foreach(var e in extras)w.Write(e,Header+TtlBytes,DpBytes);w.Flush();var b=m.ToArray();Validate(b,n);return b;}
  }
  internal static byte[] ExtractStock(byte[] stock,int sid){Validate(stock,10);if(sid<0||sid>=10)throw new ArgumentOutOfRangeException("sid");using(var m=new MemoryStream())using(var w=new BinaryWriter(m)){HeaderFor(w,1);w.Write(stock,Header+sid*TtlBytes,TtlBytes);w.Write(stock,Header+10*TtlBytes+sid*DpBytes,DpBytes);w.Flush();return m.ToArray();}}
 }
 public sealed class VoiceCatalogClient:IDisposable {
  readonly HttpClient http;
  public VoiceCatalogClient():this(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,Credentials=null,AutomaticDecompression=DecompressionMethods.None}){}
  internal VoiceCatalogClient(HttpMessageHandler handler){http=new HttpClient(handler){Timeout=Timeout.InfiniteTimeSpan};}
  public void Dispose(){http.Dispose();}
  internal async Task<byte[]> Download(Uri uri,int cap,bool exact,CancellationToken ct){
   if(uri==null||uri.Scheme!="https"||!uri.IsDefaultPort||uri.Host!="raw.githubusercontent.com"||uri.UserInfo!=""||uri.Query!=""||uri.Fragment!=""||!uri.AbsoluteUri.StartsWith(VoiceCatalog.RawRoot,StringComparison.Ordinal))throw new InvalidDataException("Голоса: недопустимый адрес.");
   using(var timer=CancellationTokenSource.CreateLinkedTokenSource(ct)){timer.CancelAfter(TimeSpan.FromSeconds(60));var token=timer.Token;
    try{using(var req=new HttpRequestMessage(HttpMethod.Get,uri)){
     req.Headers.TryAddWithoutValidation("User-Agent","ChatVoiceStudio-VoiceCatalog");req.Headers.TryAddWithoutValidation("Accept","application/octet-stream");req.Headers.TryAddWithoutValidation("Accept-Encoding","identity");
     using(var resp=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false)){
      if(resp.StatusCode!=HttpStatusCode.OK)throw new IOException("Голоса: каталог или профиль недоступен (HTTP "+(int)resp.StatusCode+").");
      long? len=resp.Content.Headers.ContentLength;if(len.HasValue&&(len.Value>cap||len.Value<1||exact&&len.Value!=cap))throw new InvalidDataException("Голоса: недопустимый размер загрузки.");
      if(resp.Content.Headers.ContentEncoding.Any(x=>!x.Equals("identity",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Голоса: неожиданный формат передачи.");
      using(var stream=await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))using(token.Register(()=>stream.Dispose()))using(var mem=new MemoryStream()){
       var buffer=new byte[16384];int n;while((n=await stream.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0){token.ThrowIfCancellationRequested();if(mem.Length+n>cap)throw new InvalidDataException("Голоса: превышен размер загрузки.");mem.Write(buffer,0,n);}
       token.ThrowIfCancellationRequested();if(mem.Length<1||exact&&mem.Length!=cap)throw new InvalidDataException("Голоса: неполная загрузка.");return mem.ToArray();
      }
     }
    }}catch(Exception){ct.ThrowIfCancellationRequested();if(timer.IsCancellationRequested)throw new IOException("Голоса: истекло время загрузки.");throw;}
   }
  }
  public async Task<VoiceCatalogDocument> Fetch(CancellationToken ct){var doc=VoiceCatalog.Parse(await Download(new Uri(VoiceCatalog.CatalogUrl),VoiceCatalog.MaxCatalogBytes,false,ct).ConfigureAwait(false));return doc;}
  public async Task<byte[]> FetchProfile(VoiceCatalogEntry entry,CancellationToken ct){var bytes=await Download(VoiceCatalog.AssetUri(entry),VoiceBinary.SingleSize,true,ct).ConfigureAwait(false);VoiceBinary.Verify(entry,bytes);return bytes;}
 }
 internal sealed class InstalledVoice {
  public VoiceCatalogEntry Entry;public bool Available;
 }
 internal sealed class VoiceBundle:IDisposable {
  public string Path;public FileStream Pin;public string[] Ids=new string[0];public long Revision;
  public void Dispose(){if(Pin!=null){Pin.Dispose();Pin=null;}if(Path!=null)VoiceStore.RemoveRuntime(Path);Path=null;}
 }
 internal static class VoiceStore {
  static readonly object gate=new object(); static string loadedRoot,problem;static VoiceCatalogDocument index;static long revision;
  static string Folder{get{return System.IO.Path.Combine(Paths.Root,"voice-profiles");}}
  static string IndexFile{get{return System.IO.Path.Combine(Folder,"installed.dat");}}
  static readonly byte[] ReceiptEntropy=new UTF8Encoding(false).GetBytes("ChatVoice Studio / voice profile receipts / v1");
  const int MaxReceiptBytes=512*1024;
  static string Seal(VoiceCatalogDocument doc){byte[] data=new UTF8Encoding(false).GetBytes(J.Write(doc));if(data.Length>VoiceCatalog.MaxCatalogBytes)throw new InvalidDataException("Голоса: слишком большой список установленных профилей.");return Convert.ToBase64String(ProtectedData.Protect(data,ReceiptEntropy,DataProtectionScope.CurrentUser));}
  static VoiceCatalogDocument OpenReceipt(string path){byte[] envelope=ReadBounded(path,MaxReceiptBytes);byte[] plain=ProtectedData.Unprotect(Convert.FromBase64String(new UTF8Encoding(false,true).GetString(envelope)),ReceiptEntropy,DataProtectionScope.CurrentUser);return VoiceCatalog.Parse(plain,VoiceCatalog.MaxInstalled);}
  static string ProfilePath(VoiceCatalogEntry e){VoiceCatalog.ValidateEntry(e);return System.IO.Path.Combine(Folder,"profile-"+e.Id+"."+e.Sha256+".bin");}
  // Reject links/reparse points in the complete existing path, not just the leaf.
  static void NoLinks(string path){for(string p=System.IO.Path.GetFullPath(path);p!=null;){try{if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("Голоса: папка или файл является ссылкой.");}catch(FileNotFoundException){}catch(DirectoryNotFoundException){}var parent=System.IO.Path.GetDirectoryName(p);if(parent==p)break;p=parent;}}
  static void EnsureFolder(){NoLinks(Folder);Directory.CreateDirectory(Folder);NoLinks(Folder);}
  static byte[] ReadBounded(string path,int cap){NoLinks(path);using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){if(f.Length<1||f.Length>cap)throw new InvalidDataException("Голоса: недопустимый размер файла.");var b=new byte[(int)f.Length];int pos=0,n;while(pos<b.Length&&(n=f.Read(b,pos,b.Length-pos))>0)pos+=n;if(pos!=b.Length||f.ReadByte()!=-1)throw new InvalidDataException("Голоса: неполный файл.");return b;}}
  static void Ensure(){
   string root=System.IO.Path.GetFullPath(Paths.Root);
   if(loadedRoot==root&&index!=null)return;
   loadedRoot=root;revision++;index=VoiceCatalog.Empty();problem=null;
   try{NoLinks(Folder);CleanupRuntime();NoLinks(IndexFile);if(File.Exists(IndexFile)){index=OpenReceipt(IndexFile);}else if(File.Exists(IndexFile+".bak")||Directory.Exists(IndexFile))throw new InvalidDataException("Голоса: основной список отсутствует или повреждён.");}
   catch(Exception){index=VoiceCatalog.Empty();problem="Не читается список установленных голосов; встроенные доступны, файлы не изменены.";}
  }
  public static long Revision{get{lock(gate){Ensure();return revision;}}}
  public static string Problem{get{lock(gate){Ensure();return problem;}}}
  static byte[] ReadVerified(VoiceCatalogEntry e){var b=ReadBounded(ProfilePath(e),VoiceBinary.SingleSize);VoiceBinary.Verify(e,b);return b;}
  public static InstalledVoice[] Installed(){lock(gate){Ensure();return index.Voices.Select(e=>{bool ok;try{ReadVerified(e);ok=true;}catch{ok=false;}return new InstalledVoice{Entry=e.Copy(),Available=ok};}).ToArray();}}
  public static VoiceCatalogEntry Get(string id){lock(gate){Ensure();var e=index.Voices.FirstOrDefault(x=>x.Id==id);return e==null?null:e.Copy();}}
  static void Save(VoiceCatalogDocument next){VoiceCatalog.Validate(next,VoiceCatalog.MaxInstalled);EnsureFolder();NoLinks(IndexFile);NoLinks(IndexFile+".bak");J.Atomic(IndexFile,Seal(next));index=next;revision++;}
  static void RequireHealthy(){if(problem!=null)throw new IOException("Голоса: список установленных голосов повреждён; файлы сохранены.");}
  static void SafeDelete(string file){try{NoLinks(file);if(File.Exists(file))File.Delete(file);}catch{}}
  static bool InstallVerified(VoiceCatalogEntry entry,byte[] data,CancellationToken ct){
   EnsureFolder();string target=ProfilePath(entry);NoLinks(target);
   if(File.Exists(target)){try{VoiceBinary.Verify(entry,ReadBounded(target,VoiceBinary.SingleSize));return false;}catch(InvalidDataException){}}
   string tmp=target+"."+Guid.NewGuid().ToString("N")+".partial";bool own=false;try{NoLinks(tmp);using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){own=true;f.Write(data,0,data.Length);f.Flush(true);}ct.ThrowIfCancellationRequested();VoiceBinary.Verify(entry,ReadBounded(tmp,VoiceBinary.SingleSize));NoLinks(target);
    if(File.Exists(target)){string backup=target+"."+Guid.NewGuid().ToString("N")+".old";NoLinks(backup);File.Replace(tmp,target,backup);SafeDelete(backup);}else File.Move(tmp,target);
   }finally{if(own)SafeDelete(tmp);}return true;
  }
  public static void Install(VoiceCatalogEntry entry,byte[] data,CancellationToken ct){
   VoiceCatalog.ValidateEntry(entry);entry=entry.Copy();if(data!=null)data=(byte[])data.Clone();VoiceBinary.Verify(entry,data);ct.ThrowIfCancellationRequested();lock(gate){Ensure();RequireHealthy();var previous=index.Voices.FirstOrDefault(x=>x.Id==entry.Id);
    if(previous==null&&index.Voices.Count>=VoiceCatalog.MaxInstalled)throw new IOException("Голоса: достигнут предел установленных профилей.");
    var next=VoiceCatalog.Empty();next.Voices.AddRange(index.Voices.Where(x=>x.Id!=entry.Id));next.Voices.Add(entry.Copy());VoiceCatalog.Validate(next,VoiceCatalog.MaxInstalled);
    bool wrote=false;try{wrote=InstallVerified(entry,data,ct);Save(next);}catch{if(wrote&&(previous==null||previous.Sha256!=entry.Sha256))SafeDelete(ProfilePath(entry));throw;}
    if(previous!=null&&previous.Sha256!=entry.Sha256)SafeDelete(ProfilePath(previous));
   }MemoryAudio.Clear();NeuralTts.RequestUnload();
  }
  public static bool Remove(string id){if(!VoiceCatalog.ValidId(id))return false;lock(gate){Ensure();RequireHealthy();var old=index.Voices.FirstOrDefault(x=>x.Id==id);if(old==null)return false;var next=VoiceCatalog.Empty();next.Voices.AddRange(index.Voices.Where(x=>x.Id!=id));Save(next);SafeDelete(ProfilePath(old));}MemoryAudio.Clear();NeuralTts.RequestUnload();return true;}
  public static VoiceBundle Build(FileStream stock,CancellationToken ct){
   lock(gate){Ensure();var result=new VoiceBundle{Revision=revision};if(index.Voices.Count==0)return result;
    var ids=new List<string>();var bytes=new List<byte[]>();foreach(var e in index.Voices.OrderBy(x=>x.Id,StringComparer.Ordinal)){ct.ThrowIfCancellationRequested();try{bytes.Add(ReadVerified(e));ids.Add(e.Id);}catch{/* Damaged optional voice never prevents built-in voices from starting. */}}
    if(bytes.Count==0)return result;stock.Position=0;var original=new byte[(int)stock.Length];int pos=0,n;while(pos<original.Length&&(n=stock.Read(original,pos,original.Length-pos))>0)pos+=n;if(pos!=original.Length)throw new IOException("Supertonic: встроенный профиль не читается.");
    byte[] aggregate=VoiceBinary.Combine(original,bytes);ct.ThrowIfCancellationRequested();
    try{EnsureFolder();string path=System.IO.Path.Combine(Folder,"runtime-"+Guid.NewGuid().ToString("N")+".bin");NoLinks(path);
     using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){result.Path=path;f.Write(aggregate,0,aggregate.Length);f.Flush(true);}
     NoLinks(path);var pin=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);result.Pin=pin;using(var sha=SHA256.Create()){var actual=BitConverter.ToString(sha.ComputeHash(pin)).Replace("-","").ToLowerInvariant();if(actual!=VoiceCatalog.Hash(aggregate))throw new IOException("Supertonic: проверка набора голосов не пройдена.");}
     result.Ids=ids.ToArray();return result;
    }catch{result.Dispose();throw;}
   }
  }
  static bool RuntimeName(string name){Guid g;return name!=null&&name.StartsWith("runtime-",StringComparison.Ordinal)&&name.EndsWith(".bin",StringComparison.Ordinal)&&name.Length==44&&Guid.TryParseExact(name.Substring(8,32),"N",out g);}
  static void CleanupRuntime(){try{if(!Directory.Exists(Folder))return;NoLinks(Folder);foreach(string path in Directory.EnumerateFiles(Folder,"runtime-*.bin",SearchOption.TopDirectoryOnly))if(RuntimeName(System.IO.Path.GetFileName(path)))SafeDelete(path);}catch{/* A locked previous aggregate is harmless and remains until next restart. */}}
  internal static void RemoveRuntime(string path){try{if(RuntimeName(System.IO.Path.GetFileName(path))&&System.IO.Path.GetFullPath(path).StartsWith(System.IO.Path.GetFullPath(Folder)+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))SafeDelete(path);}catch{}}
 }
}
