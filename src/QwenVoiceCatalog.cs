using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ChatVoice {
 internal sealed class QwenCatalogVoice {
  public string Name { get; set; }
  public string Commit { get; set; }
  public string Sha256 { get; set; }
  public int Size { get; set; }
 }
 internal sealed class QwenCatalogDocument {
  public int Schema { get; set; }
  public string Format { get; set; }
  public string ModelRevision { get; set; }
  public List<QwenCatalogVoice> Voices { get; set; }
 }
 internal static class QwenVoiceCatalog {
  internal const string Url=VoiceCatalog.RawRoot+"main/qwen-voice-catalog.json";
  internal const int MaxCatalog=65536, MaxPackage=128*1024;
  static readonly Regex NamePattern=new Regex(@"\A[\p{L}\p{Nd}](?:[\p{L}\p{Nd} _-]{0,62}[\p{L}\p{Nd}])?\z",RegexOptions.CultureInvariant);
  static bool Hex(string value,int length){return value!=null&&value.Length==length&&value.All(c=>(c>='0'&&c<='9')||(c>='a'&&c<='f'));}
  static InvalidDataException Bad(){return new InvalidDataException("Каталог Qwen: неподдерживаемые или повреждённые данные.");}
  static void Validate(QwenCatalogVoice e){
   if(e==null||e.Name==null||e.Name.Length>64||!NamePattern.IsMatch(e.Name)||e.Name=="Не выбран"||!Hex(e.Commit,40)||!Hex(e.Sha256,64)||e.Size<1||e.Size>MaxPackage)throw Bad();
  }
  internal static QwenCatalogVoice[] Parse(byte[] data){
   if(data==null||data.Length<2||data.Length>MaxCatalog)throw Bad();
   var doc=J.Read<QwenCatalogDocument>(new UTF8Encoding(false,true).GetString(data));
   if(doc==null||doc.Schema!=1||doc.Format!=QwenProfileFormat.TensorFormat||doc.ModelRevision!=QwenPack.ModelRevision||doc.Voices==null||doc.Voices.Count>128)throw Bad();
   var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(var e in doc.Voices){Validate(e);if(!names.Add(e.Name))throw Bad();}
   return doc.Voices.ToArray();
  }
  internal static Uri AssetUri(QwenCatalogVoice e){Validate(e);return new Uri(VoiceCatalog.RawRoot+e.Commit+"/voice-profiles/qwen/"+Uri.EscapeDataString(e.Name)+".cvqvoice");}
  // Only for the encrypted local store; a catalogue entry cannot choose a path or a user profile ID.
  internal static string LocalId(string name){return VoiceCatalog.Hash(Encoding.UTF8.GetBytes("ChatVoice Studio.public-qwen.v1:"+name)).Substring(0,32);}
  internal static async Task<QwenCatalogVoice[]> Fetch(VoiceCatalogClient client,CancellationToken ct){
   return Parse(await client.Download(new Uri(Url),MaxCatalog,false,ct).ConfigureAwait(false));
  }
  internal static QwenLocalProfile Verify(QwenCatalogVoice e,byte[] bytes){
   Validate(e);if(bytes==null||bytes.Length!=e.Size||VoiceCatalog.Hash(bytes)!=e.Sha256)throw Bad();
   var p=QwenProfileFormat.ParsePackageBytes(bytes);if(p.Info.Name!=e.Name)throw Bad();
   p.Info.Id=LocalId(e.Name);return p;
  }
  internal static async Task<string> Install(VoiceCatalogClient client,QwenCatalogVoice e,CancellationToken ct){
   byte[] b=await client.Download(AssetUri(e),e.Size,true,ct).ConfigureAwait(false);
   QwenLocalProfile p=null;
   try{p=Verify(e,b);ct.ThrowIfCancellationRequested();
    if(QwenProfiles.Info(p.Info.Id)==null){QwenProfiles.Install(p);return p.Info.Id;}
    // Existing immutable entry: verify the encrypted payload and metadata; never replace another voice silently.
    var existing=QwenProfiles.Read(p.Info.Id);
    try{if(existing.Info.Format!=p.Info.Format||existing.Info.Name!=p.Info.Name||existing.Info.Sha256!=p.Info.Sha256||existing.Info.Language!=p.Info.Language||existing.Info.RefText!=p.Info.RefText||existing.Info.Source!=p.Info.Source||existing.Info.Attribution!=p.Info.Attribution)throw Bad();return p.Info.Id;}
    finally{Array.Clear(existing.Data,0,existing.Data.Length);}
   }finally{Array.Clear(b,0,b.Length);if(p!=null)Array.Clear(p.Data,0,p.Data.Length);}
  }
 }
}
