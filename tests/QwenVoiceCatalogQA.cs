using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace ChatVoice {
 class QwenVoiceCatalogQA {
  static int checks;
  static void Check(bool v,string label){if(!v)throw new Exception(label);Console.WriteLine("PASS "+label);checks++;}
  static bool Denied(Action f){try{f();return false;}catch(InvalidDataException){return true;}catch(IOException){return true;}catch(OperationCanceledException){return true;}}
  sealed class Transport:HttpMessageHandler {
   public string Source;public int Calls;public HttpStatusCode Status=HttpStatusCode.OK;public bool Truncate;
   protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
    Calls++;ct.ThrowIfCancellationRequested();if(req.Headers.Authorization!=null||req.Headers.Contains("Cookie"))throw new Exception("unexpected credentials");
    string catalog=Path.Combine(Source,"qwen-voice-catalog.json");byte[] data;
    if(req.RequestUri.AbsoluteUri==QwenVoiceCatalog.Url)data=File.ReadAllBytes(catalog);
    else{var item=QwenVoiceCatalog.Parse(File.ReadAllBytes(catalog)).Single(x=>QwenVoiceCatalog.AssetUri(x)==req.RequestUri);data=File.ReadAllBytes(Path.Combine(Source,"voice-profiles","qwen",item.Name+".cvqvoice"));}
    if(Truncate)data= data.Take(data.Length-1).ToArray();
    return Task.FromResult(new HttpResponseMessage(Status){Content=new ByteArrayContent(data)});
   }
  }
  static int Main(){var root=Path.Combine(Path.GetTempPath(),"ChatVoice-QwenCatalogQA-"+Guid.NewGuid().ToString("N"));try{
   Paths.Root=root;Directory.CreateDirectory(root);
   using(var t=new Transport{Source=Directory.GetCurrentDirectory()})using(var client=new VoiceCatalogClient(t)){
    var entries=QwenVoiceCatalog.Fetch(client,CancellationToken.None).GetAwaiter().GetResult();
    Check(entries.Length>=2&&t.Calls==1&&QwenProfiles.List().Length==0,"catalog fetch alone installs nothing");
    foreach(var item in entries){
     var data=File.ReadAllBytes(Path.Combine(t.Source,"voice-profiles","qwen",item.Name+".cvqvoice"));var p=QwenVoiceCatalog.Verify(item,data);
     var latent=QwenProfileFormat.NativeLatents(p.Data);
     Check(latent.Item1.Length==1024&&latent.Item2.Length==latent.Item3*16&&p.Info.Name==item.Name,"actual profile compatible with native latent ABI: "+item.Name);
     string id=QwenVoiceCatalog.Install(client,item,CancellationToken.None).GetAwaiter().GetResult();var stored=QwenProfiles.Read(id);
     Check(stored.Info.Name==item.Name&&stored.Data.SequenceEqual(p.Data)&&id==QwenVoiceCatalog.LocalId(item.Name),"DPAPI readback of approved profile: "+item.Name);
     Check(id==QwenVoiceCatalog.Install(client,item,CancellationToken.None).GetAwaiter().GetResult(),"duplicate install reuses exact receipt");
     data[0]^=1;Check(Denied(()=>QwenVoiceCatalog.Verify(item,data)),"changed bytes rejected");
    }
    int calls=t.Calls;var old=entries[0];var success=QwenProfiles.List().Select(x=>x.Id).ToArray();foreach(var id in success)QwenProfiles.Read(id);
    Check(t.Calls==calls&&success.Length==entries.Length,"installed voices open offline, no network/duplicates");
    t.Truncate=true;Check(Denied(()=>QwenVoiceCatalog.Install(client,old,CancellationToken.None).GetAwaiter().GetResult()),"wrong transport size rejected");t.Truncate=false;
    t.Status=HttpStatusCode.Redirect;Check(Denied(()=>QwenVoiceCatalog.Fetch(client,CancellationToken.None).GetAwaiter().GetResult()),"redirect refused");t.Status=HttpStatusCode.OK;
    Check(Denied(()=>QwenVoiceCatalog.Fetch(client,new CancellationToken(true)).GetAwaiter().GetResult()),"cancel honored");
    Check(success.SequenceEqual(QwenProfiles.List().Select(x=>x.Id)),"previous installs survive failed/cancelled requests");
    string json=File.ReadAllText(Path.Combine(t.Source,"qwen-voice-catalog.json"));
    foreach(string field in new[]{old.Commit,old.Name,QwenPack.ModelRevision,old.Sha256})Check(Denied(()=>QwenVoiceCatalog.Parse(Encoding.UTF8.GetBytes(json.Replace(field,"../invalid")))),"invalid field rejected");
    Check(Denied(()=>QwenVoiceCatalog.Parse(new byte[QwenVoiceCatalog.MaxCatalog+1])),"catalog bounded");
   }
   Console.WriteLine("PASS "+checks+" Qwen catalog checks; no GPU or network");return 0;
  }catch(Exception e){Console.WriteLine(e);return 1;}finally{try{Directory.Delete(root,true);}catch{}}}
 }
}
