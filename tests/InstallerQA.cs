using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Threading;
namespace ChatVoice {
 class InstallerQA {
  static int count;static void OK(string msg,bool condition){if(!condition)throw new Exception("FAIL "+msg);Console.WriteLine("OK "+msg);count++;}
  static bool Denied(Action f){try{f();return false;}catch(IOException){return true;}catch(UnauthorizedAccessException){return true;}catch(OperationCanceledException){return true;}}
  static string Hash(byte[] b){using(var Sha=SHA256.Create())return BitConverter.ToString(Sha.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
  internal static void Package(string path,int version,string exe=null,string extra=null,bool link=false){
   using(var stream=File.Create(path))using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,false)){
    var names=ReleaseUpdater.Required.Concat(new[]{"docs/SETUP.md"}).Distinct().ToList();if(extra!=null)names.Add(extra);var manifest=new StringBuilder();
    foreach(string name in names){byte[] bytes=Encoding.UTF8.GetBytes("Installer QA "+version+" "+name);if(exe!=null&&name=="ChatVoiceStudio.exe")bytes=File.ReadAllBytes(exe);
     if(exe!=null&&name.EndsWith(".dll"))bytes=File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name));
     var entry=zip.CreateEntry(name,CompressionLevel.Optimal);if(link&&name==extra)entry.ExternalAttributes=unchecked((int)0xa1ff0000);using(var dst=entry.Open())dst.Write(bytes,0,bytes.Length);manifest.Append(Hash(bytes)+"  "+name+"\n");}
    var m=zip.CreateEntry("SHA256SUMS.txt",CompressionLevel.Optimal);using(var dst=m.Open()){var bytes=Encoding.UTF8.GetBytes(manifest.ToString());dst.Write(bytes,0,bytes.Length);}
   }
  }
  internal static UpdateRelease Release(string path,bool immutable=true,string wrong=null){
   var ver=ReleaseVersion.Parse("v1.0.0-rc.14");string name=ReleaseUpdater.AssetName(ver);return new UpdateRelease(ver,name,wrong??Installer.FileHash(path,CancellationToken.None),ReleaseUpdater.ReleasePage+"/download/"+ver.Tag+"/"+name,new FileInfo(path).Length,immutable);
  }
  internal static void ExtractTest(string zip,string install){
   Directory.CreateDirectory(install);using(var z=new ZipArchive(File.OpenRead(zip),ZipArchiveMode.Read,false)){foreach(var e in z.Entries){if(!ReleaseUpdater.SafeName(e.FullName))throw new Exception("fixture path");string target=Path.Combine(install,e.FullName.Replace('/',Path.DirectorySeparatorChar));Directory.CreateDirectory(Path.GetDirectoryName(target));using(var from=e.Open())using(var to=File.Create(target))from.CopyTo(to);}}
  }
  static void Mark(string root,InstallPlan plan){File.WriteAllText(Installer.MarkerPath(root),plan.Id,new UTF8Encoding(false));}
  static int Run(string root){
   Paths.Root=Path.Combine(root,"profile");Directory.CreateDirectory(Paths.Root);foreach(var name in new[]{"settings.json","vault.dat","usage.json"})File.WriteAllText(Path.Combine(Paths.Root,name),"synthetic "+name);
   string install=Path.Combine(root,"app"),a=Path.Combine(root,"old.zip"),b=Path.Combine(root,"new.zip");Package(a,1);Package(b,2);ExtractTest(a,install);
   var ct=CancellationToken.None;var before=Installer.VerifyTree(install,null,false,ct);
   OK("exact portable layout recognized",before.Hashes.Count==ReleaseUpdater.Required.Length+2);
   string v1=Path.Combine(install,"voices","Тест один.cvqvoice"),v2=Path.Combine(install,"voices","PRIVATE.CVQVOICE");File.WriteAllText(v1,"one private synthetic fixture");File.WriteAllText(v2,"another private synthetic fixture");
   OK("direct loose private voices allowed only in installed tree",Installer.CandidateIssue(install)==""&&Installer.VerifyInstalled(install,null,false,ct).Hashes.Count==before.Hashes.Count&&Denied(()=>Installer.VerifyTree(install,null,false,ct)));
   using(var hold=new FileStream(v1,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){Installer.PreflightExisting(install,ct);OK("private voice not opened, hashed or copied",true);}
   foreach(string foreign in new[]{"voices/extension.cvqvoice.exe","voices/Supertonic3/nested.cvqvoice","docs/nested.cvqvoice","unknown.dll"}){var outside=Path.Combine(install,foreign);File.WriteAllText(outside,"not included");OK("unexpected file rejected "+foreign,Installer.CandidateIssue(install)!=""&&Denied(()=>Installer.PreflightExisting(install,ct)));File.Delete(outside);}
   string evilProfile=Path.Combine(root,"pack-voice.zip");Package(evilProfile,2,null,"voices/voice.cvqvoice");OK("private voice never accepted as a package entry",Denied(()=>Installer.Prepare(Release(evilProfile),evilProfile,install,ct)));
   var extra=Path.Combine(install,"unrelated.txt");File.WriteAllText(extra,"untouched");
   OK("extra unrelated file => manual fallback, untouched",Denied(()=>Installer.PreflightExisting(install,ct))&&File.ReadAllText(extra)=="untouched");File.Delete(extra);
   OK("mutable release denied",Denied(()=>Installer.Prepare(Release(b,false),b,install,ct)));
   OK("digest mismatch denied",Denied(()=>Installer.Prepare(Release(b,true,new string('0',64)),b,install,ct)));
   string bad=Path.Combine(root,"bad.zip");Package(bad,2,null,"../evil.exe");OK("zip slip denied before touching old files",Denied(()=>Installer.Prepare(Release(bad),bad,install,ct))&&!File.Exists(Path.Combine(root,"evil.exe")));
   string sym=Path.Combine(root,"sym.zip");Package(sym,2,null,"docs/link.md",true);OK("archive symlink denied",Denied(()=>Installer.Prepare(Release(sym),sym,install,ct)));
   string changed=Path.Combine(root,"changed-layout.zip");Package(changed,2,null,"docs/new.md");OK("different layout => manual fallback",Denied(()=>Installer.Prepare(Release(changed),changed,install,ct)));
   using(var canceled=new CancellationTokenSource()){canceled.Cancel();OK("cancellation before preparation leaves exact old tree",Denied(()=>Installer.Prepare(Release(b),b,install,canceled.Token))&&Installer.VerifyInstalled(install,before.ManifestHash,false,ct).Hashes.Count==before.Hashes.Count);}
   InstallPlan plan=Installer.Prepare(Release(b),b,install,ct);string work=Installer.Work(install,plan.Id);
   foreach(string part in new[]{"old","new"}){string injected=Path.Combine(work,part,"voices","injected.cvqvoice");OK("private source never included in "+part,!File.Exists(Path.Combine(work,part,"voices",Path.GetFileName(v1))));File.WriteAllText(injected,"synthetic");OK("private file not allowed in "+part,Denied(()=>Installer.VerifyStaging(install,work,plan,ct)));File.Delete(injected);}
   Installer.VerifyStaging(install,work,plan,ct);string journal=Path.Combine(work,"plan.json"),protectedJournal=File.ReadAllText(journal);File.WriteAllText(journal,"fake unauthenticated journal");OK("forged recovery journal rejected",Denied(()=>Installer.ReadPlan(install,work)));File.WriteAllText(journal+".bak",protectedJournal);OK("authenticated previous journal accepted if primary damaged",Installer.ReadPlan(install,work).Id==plan.Id);File.WriteAllText(journal,protectedJournal);File.Delete(journal+".bak");OK("staged old/new/payload and no install marker before handoff",!File.Exists(Installer.MarkerPath(install))&&Installer.VerifyInstalled(install,before.ManifestHash,false,ct).Hashes.Count==before.Hashes.Count);
   Mark(install,plan);
   string dll=Path.Combine(install,"sherpa-onnx.dll");
   using(var locked=new FileStream(dll,FileMode.Open,FileAccess.Read,FileShare.Read)){OK("locked DLL prevents unsafe replacement",Denied(()=>Installer.SwapFiles(install,work,plan,false,ct)));}Installer.SwapFiles(install,work,plan,true,ct);OK("rollback restores all files after lock",Installer.VerifyInstalled(install,before.ManifestHash,true,ct).Hashes.Count==before.Hashes.Count);
   var readonlyFile=Path.Combine(install,"README.md");File.SetAttributes(readonlyFile,File.GetAttributes(readonlyFile)|FileAttributes.ReadOnly);
   bool denied=Denied(()=>Installer.SwapFiles(install,work,plan,false,ct));File.SetAttributes(readonlyFile,File.GetAttributes(readonlyFile)&~FileAttributes.ReadOnly);Installer.SwapFiles(install,work,plan,true,ct);OK("read-only target denied / rollback",denied);
   int replacements=0;Installer.QaAfterSwap=name=>{if(++replacements==2)throw new IOException("synthetic interruption");};
   OK("simulated crash partway after reserve, EXE remains intact",Denied(()=>Installer.SwapFiles(install,work,plan,false,ct))&&Installer.FileHash(Path.Combine(install,"ChatVoiceStudio.exe"),ct)==before.Hashes["ChatVoiceStudio.exe"]);
   Installer.QaAfterSwap=null;Installer.SwapFiles(install,work,plan,true,ct);OK("recovery idempotent and old bytes verified",Installer.VerifyInstalled(install,before.ManifestHash,true,ct).Hashes.Count==before.Hashes.Count);
   Installer.SwapFiles(install,work,plan,false,ct);OK("transaction installs exact new tree",Installer.VerifyInstalled(install,plan.NewManifest,true,ct).Hashes.Count==before.Hashes.Count);
   OK("MOTW preserved on new EXE and DLL",ReleaseUpdater.HasInternetMark(Path.Combine(install,"ChatVoiceStudio.exe"))&&ReleaseUpdater.HasInternetMark(dll));
   File.Delete(Path.Combine(work,"new","README.md"));File.Delete(Path.Combine(work,"payload.zip"));File.Delete(Path.Combine(install,"README.md"));File.Delete(Path.Combine(install,"SHA256SUMS.txt"));File.Delete(Path.Combine(install,"ChatVoiceStudio.exe"));
   Installer.SwapFiles(install,work,plan,true,ct);OK("rollback restores missing expected files and old EXE even with new staging/payload gone",Installer.VerifyInstalled(install,before.ManifestHash,true,ct).Hashes.Count==before.Hashes.Count);
   File.Delete(Installer.MarkerPath(install));Installer.CleanupAborted(install,plan);OK("aborted stage cleared, originals untouched",!Directory.Exists(work)&&Installer.VerifyInstalled(install,before.ManifestHash,false,ct).Hashes.Count==before.Hashes.Count);
   OK("profile/DPAPI/ledger fixture untouched",new[]{"settings.json","vault.dat","usage.json"}.All(n=>File.ReadAllText(Path.Combine(Paths.Root,n))=="synthetic "+n));
   OK("both user voices untouched through replace / rollback",File.ReadAllText(v1)=="one private synthetic fixture"&&File.ReadAllText(v2)=="another private synthetic fixture");
   return 0;
  }
  public static int Main(string[] args){
   try{
    if(args.Length==3&&args[0]=="--prepare-crash"){Installer.QaProfile();var plan=Installer.Prepare(Release(args[1]),args[1],args[2],CancellationToken.None);Mark(args[2],plan);int mutations=0;Installer.QaAfterSwap=name=>{if(++mutations==2)throw new IOException("simulated crash");};if(!Denied(()=>Installer.SwapFiles(args[2],Installer.Work(args[2],plan.Id),plan,false,CancellationToken.None)))throw new Exception("did not interrupt");string work=Installer.Work(args[2],plan.Id);File.Delete(Path.Combine(work,"new","README.md"));File.Delete(Path.Combine(work,"payload.zip"));File.Delete(Path.Combine(args[2],"README.md"));File.Delete(Path.Combine(args[2],"SHA256SUMS.txt"));Console.WriteLine("PARTIAL UPDATE CREATED; incoming payload/staging and installed expected files missing; marker persists, entrypoint intact");return 0;}
    if(args.Length==4&&args[0]=="--package"){Package(args[1],int.Parse(args[2]),args[3]);return 0;}
    if(args.Length==3&&args[0]=="--extract"){ExtractTest(args[1],args[2]);return 0;}
    if(args.Length==2&&args[0]=="--reject-link"){OK("real filesystem reparse point rejected",Denied(()=>Installer.VerifyTree(args[1],null,false,CancellationToken.None)));return 0;}
    string root=Path.Combine(Path.GetTempPath(),"cv-install-qa-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
    try{Run(root);Console.WriteLine("PASS INSTALLER "+count);return 0;}finally{if(Directory.Exists(root))Directory.Delete(root,true);}
   }catch(Exception ex){Console.WriteLine(ex.ToString());return 1;}
  }
 }
}
