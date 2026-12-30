// Native Windows test: pass the exact public RC11 EXE, the candidate EXE, and a
// fully seeded dedicated QA pack. Do not pass an installed user's active pack.
// Reflection exercises the production Pack implementation in each exact binary.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
class QwenUpgradeQA {
 static readonly string[] resources={"QwenWorker.exe","QwenLicense.txt","QwenNativeLicense.txt","QwenGgmlLicense.txt","QwenNativeLock.json"};
 static readonly string[] paths={"bin/QwenWorker.exe","licenses/model-LICENSE.txt","licenses/qwentts-cpp-LICENSE.txt","licenses/ggml-LICENSE.txt","licenses/upstream-lock.json"};
 static string Hex(byte[] b){return BitConverter.ToString(b).Replace("-","").ToLowerInvariant();}
 static string Hash(string p){using(var f=File.OpenRead(p))using(var h=SHA256.Create())return Hex(h.ComputeHash(f));}
 static byte[] Resource(Assembly app,string r){using(var input=app.GetManifestResourceStream("ChatVoice.Assets."+r))using(var data=new MemoryStream()){if(input==null)throw new IOException("Missing embedded resource "+r);input.CopyTo(data);return data.ToArray();}}
 static void Check(bool value,string label){if(!value)throw new Exception("FAIL "+label);Console.WriteLine("PASS "+label);}
 static Type Pack(Assembly a){return a.GetType("ChatVoice.QwenPack",true);}
 static object Cfg(Assembly a,string parent,string quant){var t=a.GetType("ChatVoice.Config",true);var obj=Activator.CreateInstance(t);t.GetProperty("QwenPackParent").SetValue(obj,parent,null);t.GetProperty("QwenQuant").SetValue(obj,quant,null);return obj;}
 static object Call(Assembly a,string name,params object[] args){return Pack(a).GetMethod(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);}
 static Dictionary<string,string> Snapshot(string root){return Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).ToDictionary(p=>p.Substring(root.Length+1),Hash);}
 static void NoDownload(object progress){long total=(long)progress.GetType().GetField("Total").GetValue(progress);if(total!=0)throw new IOException("Unexpected model/runtime download requested, blocked before network: "+total);}
 static void SetupNoDownload(Assembly a,object config){
  var fn=typeof(QwenUpgradeQA).GetMethod("NoDownload",BindingFlags.NonPublic|BindingFlags.Static);
  var progress=Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(a.GetType("ChatVoice.QwenProgress",true)),fn);
  ((Task)Call(a,"Setup",config,progress,CancellationToken.None)).GetAwaiter().GetResult();
 }
 static int Main(string[] args){try{
  if(args.Length!=3)throw new ArgumentException("public-RC11.exe candidate-RC12.exe isolated-pack-parent");
  var old=Assembly.LoadFile(Path.GetFullPath(args[0]));var next=Assembly.LoadFile(Path.GetFullPath(args[1]));
  Check(Hash(args[0])=="91e86fce6853a0ea784182feebb15b80786597311b0943e315667568476c2e3c","exact published RC11 EXE");
  Check(old.GetName().Version.ToString()=="1.0.0.11"&&next.GetName().Version.ToString()=="1.0.0.12","version transition 11 to 12");
  string parent=Path.GetFullPath(args[2]);if(!Path.GetFileName(parent).StartsWith("ChatVoice-Qwen-RC12-upgrade-QA-",StringComparison.Ordinal))throw new IOException("Not a dedicated QA parent");
  string root=Path.Combine(parent,"ChatVoice-Qwen-GPU");
  Check(Directory.Exists(root),"seeded dedicated QA pack");
  for(int i=0;i<resources.Length;i++){
   byte[] original=Resource(old,resources[i]),replacement=Resource(next,resources[i]);Check(original.SequenceEqual(replacement),"unchanged embedded "+resources[i]);
   string path=Path.Combine(root,paths[i]);File.WriteAllBytes(path,original);
  }
  var before=Snapshot(root);
  foreach(string quant in new[]{"Q4_K_M","Q8_0"}){
   object a=Cfg(old,parent,quant),b=Cfg(next,parent,quant);
   Check((bool)Call(old,"LooksInstalled",a),"RC11 old pack visibly installed "+quant);
   Call(old,"VerifyInstalled",a,CancellationToken.None);Check(true,"RC11 verifies every selected SHA "+quant);
   Check((bool)Call(next,"LooksInstalled",b),"RC12 existing pack visibly installed "+quant);
   Call(next,"VerifyInstalled",b,CancellationToken.None);Check(true,"RC12 verifies every selected SHA "+quant);
   // No update/setup is needed for an unchanged pack. Setup method is still a valid
   // safe explicit verification path; with all required hashes valid no download runs.
   SetupNoDownload(next,b);
   Check(true,"RC12 explicit setup reuses verified pack "+quant);
  }
  var after=Snapshot(root);Check(before.Count==after.Count&&before.All(p=>after.ContainsKey(p.Key)&&after[p.Key]==p.Value),"every old pack byte and filename preserved; two modes");
  // Same-size changed embedded worker must no longer appear ready. The strong
  // production verifier must reject it; only explicit setup may restore it.
  var worker=Path.Combine(root,paths[0]);byte[] bad=File.ReadAllBytes(worker);bad[128]^=1;File.WriteAllBytes(worker,bad);
  var c=Cfg(next,parent,"Q4_K_M");Check(!(bool)Call(next,"LooksInstalled",c),"same-size corrupt worker shown as requiring repair");
  bool refused=false;try{Call(next,"VerifyInstalled",c,CancellationToken.None);}catch(TargetInvocationException ex){refused=ex.InnerException is IOException;}
  Check(refused,"unchanged strong verifier rejects same-size tampered worker");
  SetupNoDownload(next,c);var repaired=Snapshot(root);
  Check(before.Count==repaired.Count&&before.All(p=>repaired.ContainsKey(p.Key)&&repaired[p.Key]==p.Value),"explicit local repair changes no other file and restores exact worker");
  return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
