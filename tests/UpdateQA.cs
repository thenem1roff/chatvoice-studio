using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
namespace ChatVoice {
 class UpdateQA {
  static int count;static void OK(string name,bool v){if(!v)throw new Exception(name);Console.WriteLine("PASS "+name);count++;}
  static bool Denied(Action f){try{f();return false;}catch(UpdateFailure){return true;}catch(InvalidDataException){return true;}}
  static async Task<bool> Refused(Func<Task> f){try{await f();return false;}catch(UpdateFailure){return true;}catch(IOException){return true;}catch(OperationCanceledException){return true;}}
  static string Hash(byte[] b){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
  static readonly byte[] Data=Encoding.ASCII.GetBytes("synthetic QA - not an executable");
  static readonly string[] Files={"ChatVoiceStudio.exe","sherpa-onnx.dll","sherpa-onnx-c-api.dll","onnxruntime.dll","README.md","START-HERE.txt","LICENSE","licenses/SUPERTONIC-OpenRAIL-M.txt","licenses/TERMS-SUPERTONIC-RU.md","licenses/SHERPA-APACHE-2.0.txt","licenses/ONNXRUNTIME-MIT.txt","licenses/ONNXRUNTIME-ThirdPartyNotices.txt","licenses/SUPERTONE-Code-MIT.txt","voices/Supertonic3/duration_predictor.int8.onnx","voices/Supertonic3/text_encoder.int8.onnx","voices/Supertonic3/vector_estimator.int8.onnx","voices/Supertonic3/vocoder.int8.onnx","voices/Supertonic3/tts.json","voices/Supertonic3/unicode_indexer.bin","voices/Supertonic3/cpu.conf","voices/Supertonic3/profiles/voice.bin"};
  static byte[] Zip(string added=null,bool incorrect=false,bool missing=false,bool symlink=false){
   using(var mem=new MemoryStream()){
    using(var z=new ZipArchive(mem,ZipArchiveMode.Create,true)){
     var names=Files.ToList();if(missing)names.RemoveAt(0);if(added!=null)names.Add(added);var manifest=new StringBuilder();foreach(var name in names){var e=z.CreateEntry(name,CompressionLevel.Optimal);if(symlink&&name==added)e.ExternalAttributes=unchecked((int)0xa1ff0000);using(var stream=e.Open())stream.Write(Data,0,Data.Length);manifest.Append((incorrect?new string('a',64):Hash(Data))+"  "+name+"\n");}
     using(var s=z.CreateEntry("SHA256SUMS.txt").Open()){byte[] text=Encoding.ASCII.GetBytes(manifest.ToString());s.Write(text,0,text.Length);}
    }return mem.ToArray();
   }
  }
  static string Tag="v1.0.0-rc.15";static string AssetName=ReleaseUpdater.AssetName(ReleaseVersion.Parse(Tag));
  static string Record(string tag,byte[] content,bool draft=false,bool pre=true,string hash=null,string url=null,long? size=null,bool duplicate=false){
   string name=ReleaseUpdater.AssetName(ReleaseVersion.Parse(tag));string expected=ReleaseUpdater.ReleasePage+"/download/"+tag+"/"+name;
   var asset=new{state="uploaded",name=name,browser_download_url=url??expected,digest="sha256:"+(hash??Hash(content)),size=size??content.Length};
   return J.Write(new{draft=draft,prerelease=pre,tag_name=tag,html_url=ReleaseUpdater.ReleasePage+"/tag/"+tag,immutable=true,assets=duplicate?new[]{asset,asset}:new[]{asset}});
  }
  static string List(params string[] data){return "["+string.Join(",",data)+"]";}
  static ReleaseVersion Current=ReleaseVersion.Parse(ReleaseUpdater.CurrentTag);
  static HttpResponseMessage Reply(byte[] data){return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(data)};}
  class Handler:HttpMessageHandler{
   readonly Func<HttpRequestMessage,CancellationToken,HttpResponseMessage> f;public int Calls;
   public Handler(Func<HttpRequestMessage,CancellationToken,HttpResponseMessage> a){f=a;}
   protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){Calls++;if(req.Headers.Authorization!=null||req.Headers.Contains("Cookie"))throw new Exception("unexpected credentials");return Task.FromResult(f(req,ct));}
  }
  static HttpResponseMessage Redirect(string loc){var r=new HttpResponseMessage(HttpStatusCode.Redirect);r.Headers.Location=new Uri(loc);return r;}
  static async Task<int> Run(string[] args){
   string root=Path.Combine(Path.GetTempPath(),"ChatVoice-UpdateQA-"+Guid.NewGuid().ToString("N"));Paths.Root=root;Directory.CreateDirectory(root);
   try{
    byte[] bundle=Zip();
    OK("strict semver, rc15 after rc14, final after rc",ReleaseVersion.Parse("v1.0.0-rc.15").CompareTo(ReleaseVersion.Parse("v1.0.0-rc.14"))>0&&ReleaseVersion.Parse("v1.0.0").CompareTo(Current)>0&&ReleaseVersion.Parse("v1.0.1").CompareTo(Current)>0);
    OK("malformed tags rejected",new[]{"v1.00.0","v1.0.0-rc.0","v1.0.0+build","v1.0.0/../x","v9999999.1.1","v1.0.0\n"}.All(x=>ReleaseVersion.Parse(x)==null));
    var chosen=ReleaseUpdater.Select(List(Record("v1.0.0-rc.14",bundle),Record("v1.0.0-rc.15",bundle),Record("v1.0.0-rc.16",bundle,true)),Current);
    OK("latest numeric RC, draft ignored",chosen.Version.Tag=="v1.0.0-rc.15");
    OK("stable release preferred",ReleaseUpdater.Select(List(Record("v1.0.0-rc.15",bundle),Record("v1.0.0",bundle,false,false)),Current).Version.Tag=="v1.0.0");
    OK("stable channel ignores prereleases",ReleaseUpdater.Select(List(Record("v1.1.0-rc.1",bundle)),ReleaseVersion.Parse("v1.0.0"))==null);
    OK("equal/rollback not offered",ReleaseUpdater.Select(List(Record("v1.0.0-rc.13",bundle),Record("v1.0.0-rc.12",bundle)),Current)==null);
    OK("missing/bad digest fail closed",Denied(()=>ReleaseUpdater.Select(List(Record(Tag,bundle,hash:"")),Current))&&Denied(()=>ReleaseUpdater.Select(List(Record(Tag,bundle).Replace("sha256:","md5:")),Current)));
    OK("pin repo/asset URL",Denied(()=>ReleaseUpdater.Select(List(Record(Tag,bundle,url:"https://github.com/wrong/wrong/releases/download/"+Tag+"/"+AssetName)),Current)));
    OK("reject ambiguous latest/missing assets",Denied(()=>ReleaseUpdater.Select(List(Record(Tag,bundle,duplicate:true)),Current))&&Denied(()=>ReleaseUpdater.Select(List(Record(Tag,bundle),Record(Tag,bundle)),Current)));
    OK("reject invalid/oversize metadata",Denied(()=>ReleaseUpdater.Select("{",Current))&&Denied(()=>ReleaseUpdater.Select(List(Record(Tag,bundle,size:ReleaseUpdater.MaxArchive+1)),Current)));
    OK("reject mismatched prerelease flag",Denied(()=>ReleaseUpdater.Select(List(Record(Tag,bundle,pre:false)),Current)));
    OK("strict redirects",ReleaseUpdater.AllowedRedirect(new Uri("https://release-assets.githubusercontent.com/file?signature=synthetic"))&&new[]{"http://release-assets.githubusercontent.com/x","https://release-assets.githubusercontent.com.evil.example/a","https://github.com/elsewhere","https://release-assets.githubusercontent.com:444/x","https://u@release-assets.githubusercontent.com/x"}.All(u=>!ReleaseUpdater.AllowedRedirect(new Uri(u))));
    string input=Path.Combine(root,"synthetic.zip");File.WriteAllBytes(input,bundle);ReleaseUpdater.ValidateArchive(input,CancellationToken.None);OK("strict ZIP accepted",true);
    foreach(var item in new[]{"../bad.exe","docs/../../bad.exe","docs/CON.txt","docs/foo.txt.","/absolute","docs/x:evil.txt","docs/x\\evil.txt","Readme.md","README.md","docs/script.exe","docs/a/a.txt/../b.txt"}){
     File.WriteAllBytes(input,Zip(item));OK("reject unsafe ZIP "+item,Denied(()=>ReleaseUpdater.ValidateArchive(input,CancellationToken.None)));
    }
    File.WriteAllBytes(input,Zip("docs/evil.txt",symlink:true));OK("reject symlink entry",Denied(()=>ReleaseUpdater.ValidateArchive(input,CancellationToken.None)));
    File.WriteAllBytes(input,Zip(incorrect:true));OK("reject internal manifest mismatch",Denied(()=>ReleaseUpdater.ValidateArchive(input,CancellationToken.None)));
    File.WriteAllBytes(input,Zip(missing:true));OK("reject missing full bundle component",Denied(()=>ReleaseUpdater.ValidateArchive(input,CancellationToken.None)));
    var diff=(byte[])bundle.Clone();diff[30]=(byte)'X';File.WriteAllBytes(input,diff);OK("reject local vs central path divergence",Denied(()=>ReleaseUpdater.ValidateArchive(input,CancellationToken.None)));
    File.WriteAllBytes(input,bundle.Concat(new byte[]{1,2,3}).ToArray());OK("reject hidden suffix",Denied(()=>ReleaseUpdater.ValidateArchive(input,CancellationToken.None)));
    if(args.Length>0){ReleaseUpdater.ValidateArchive(args[0],CancellationToken.None);OK("actual release ZIP verified",true);}
    var release=ReleaseUpdater.Select(List(Record(Tag,bundle)),Current);
    foreach(string file in new[]{"settings.json","vault.dat","usage.json"})File.WriteAllText(Path.Combine(root,file),"synthetic "+file);
    var handler=new Handler((req,ct)=>{
     if(req.RequestUri.AbsoluteUri==ReleaseUpdater.ListUrl)return Reply(Encoding.UTF8.GetBytes(List(Record(Tag,bundle))));
     if(req.RequestUri.AbsoluteUri==release.Url)return Redirect("https://release-assets.githubusercontent.com/synthetic?temporary=1");
     if(req.RequestUri.Host=="release-assets.githubusercontent.com")return Reply(bundle);
     throw new Exception("unexpected destination");
    });
    using(var client=new ReleaseUpdater(handler)){
     var found=await client.Check(CancellationToken.None);int progress=-1;var saved=await client.Download(found,CancellationToken.None,p=>progress=p);
     OK("mock API -> redirect -> checked ZIP, explicit display progress",handler.Calls==3&&File.ReadAllBytes(saved).SequenceEqual(bundle)&&progress==100);
     if(Environment.OSVersion.Platform==PlatformID.Win32NT)OK("Windows Internet Zone preserved",ReleaseUpdater.HasInternetMark(saved));
     OK("existing ZIP never overwritten",await Refused(()=>client.Download(found,CancellationToken.None,null))&&handler.Calls==3&&File.ReadAllBytes(saved).SequenceEqual(bundle));File.Delete(saved);
    }
    using(var client=new ReleaseUpdater(new Handler((req,ct)=>Redirect("https://evil.example/x")))){OK("untrusted redirect blocked",await Refused(()=>client.Download(release,CancellationToken.None,null)));}
    using(var client=new ReleaseUpdater(new Handler((req,ct)=>Redirect("https://release-assets.githubusercontent.com/x")))){OK("API redirects blocked",await Refused(()=>client.Check(CancellationToken.None)));}
    using(var client=new ReleaseUpdater(new Handler((req,ct)=>Reply(bundle.Take(bundle.Length-1).ToArray())))){OK("wrong size rejected",await Refused(()=>client.Download(release,CancellationToken.None,null)));}
    using(var client=new ReleaseUpdater(new Handler((req,ct)=>{var b=(byte[])bundle.Clone();b[10]^=1;return Reply(b);})))OK("outer digest mismatch rejected",await Refused(()=>client.Download(release,CancellationToken.None,null)));
    var invalid=Zip("../escape");var bad=ReleaseUpdater.Select(List(Record(Tag,invalid)),Current);
    using(var client=new ReleaseUpdater(new Handler((req,ct)=>Reply(invalid))))OK("correct outer digest cannot permit zip slip",await Refused(()=>client.Download(bad,CancellationToken.None,null)));
    using(var cancel=new CancellationTokenSource())using(var client=new ReleaseUpdater(new Handler((req,ct)=>Reply(bundle))))OK("cancel during download deletes partial",await Refused(()=>client.Download(release,cancel.Token,p=>cancel.Cancel())));
    OK("no leftover ZIP, partial, settings/DPAPI/ledger touched",Directory.GetFiles(ReleaseUpdater.DownloadFolder).Length==0&&new[]{"settings.json","vault.dat","usage.json"}.All(file=>File.ReadAllText(Path.Combine(root,file))=="synthetic "+file));
    Console.WriteLine("UpdateQA "+count+"/"+count+" (mock transport; never extracted/launched an EXE)");return 0;
   }finally{Directory.Delete(root,true);}
  }
  public static int Main(string[] args){try{return Run(args).GetAwaiter().GetResult();}catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}}
 }
}
