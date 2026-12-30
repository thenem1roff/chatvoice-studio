using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace ChatVoice {
 // No elevation, shell scripts, installer code from archives, or dependency fetching.
 // Automatic replacement is intentionally limited to an exact, dedicated portable layout.
 // File.Replace on the same volume keeps the original executable path intact even on interruption.
 internal sealed class InstallPlan {
  public string Id {get;set;} public string InstallLeaf {get;set;} public string InstallDir {get;set;} public string Tag {get;set;}
  public string Hash {get;set;} public long Size {get;set;} public string OldManifest {get;set;} public string NewManifest {get;set;} public Dictionary<string,string> NewHashes {get;set;}
  public int ParentPid {get;set;} public long ParentStart {get;set;} public string Phase {get;set;}
 }
 internal sealed class BundleTree {
  public readonly Dictionary<string,string> Hashes=new Dictionary<string,string>(StringComparer.Ordinal);
  public string ManifestHash;public long Bytes;
 }
 internal static class Installer {
  public static string AppMutex{get{return "Local\\ChatVoiceStudio-v1"+QaSuffix();}}
  internal static string UpdateMutex{get{return "Local\\ChatVoiceStudio-Update-v1"+QaSuffix();}}
  internal const string Marker=".chatvoice-update.pending";
  const string WorkPrefix=".ChatVoice-update-",Manifest="SHA256SUMS.txt",Exe="ChatVoiceStudio.exe";
  static readonly Regex Hex=new Regex(@"\A[a-f0-9]{64}\z",RegexOptions.CultureInvariant);
  static readonly Regex IdPattern=new Regex(@"\A[a-f0-9]{32}\z",RegexOptions.CultureInvariant);
  static string QaSuffix(){
#if QA
   string id=Environment.GetEnvironmentVariable("CHATVOICE_INSTALLER_QA_ID");if(IdPattern.IsMatch(id??""))return "-QA-"+id;
#endif
   return "";
  }
#if QA
  internal static bool QaActive{get{return QaSuffix()!="";}}
  internal static void QaProfile(){if(QaActive)Paths.Root=Path.Combine(Environment.GetEnvironmentVariable("CHATVOICE_INSTALLER_QA_ROOT"),"profile");}
  internal static void QaReport(string value){if(QaActive)File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("CHATVOICE_INSTALLER_QA_ROOT"),"result.txt"),value+Environment.NewLine);}
  internal static UpdateRelease QaRelease(string path){var ver=ReleaseVersion.Parse("v1.0.0-rc.14");string name=ReleaseUpdater.AssetName(ver);return new UpdateRelease(ver,name,FileHash(path,CancellationToken.None),ReleaseUpdater.ReleasePage+"/download/"+ver.Tag+"/"+name,new FileInfo(path).Length,true);}
  internal static Action<string> QaAfterSwap;
#endif
  static int BootTimeout(){
#if QA
   if(QaActive)return 10000;
#endif
   return 60000;
  }
  internal static UpdateFailure Fail(string message){return new UpdateFailure(message);}
  static UpdateFailure Manual(){return Fail("Для этой папки безопасная замена недоступна. Скачайте полный ZIP и распакуйте в новую папку.");}
  internal static string CurrentInstall{get{return Path.GetDirectoryName(Application.ExecutablePath);}}
  internal static string Work(string install,string id){if(!IdPattern.IsMatch(id??""))throw Manual();return Path.Combine(Path.GetDirectoryName(install),WorkPrefix+id);}
  internal static string MarkerPath(string install){return Path.Combine(install,Marker);}
  static string P(string root,string relative){return Path.Combine(root,relative.Replace('/',Path.DirectorySeparatorChar));}
  static bool Within(string root,string child){return child.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);}
  static string Full(string path){return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);}
  static void AssertNoLinks(string path){
   var p=Path.GetFullPath(path);while(!string.IsNullOrEmpty(p)){
    if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw Manual();
    var next=Path.GetDirectoryName(p.TrimEnd(Path.DirectorySeparatorChar));if(next==null||next.Length>=p.Length)break;p=next;
   }
  }
  static void CheckInstall(string install,bool requireEntry=true){
   if(Environment.OSVersion.Platform!=PlatformID.Win32NT)throw Manual();
   string full=Full(install),root=Path.GetPathRoot(full);
   if(full!=install.TrimEnd(Path.DirectorySeparatorChar)||root==null||root.Length!=3||root[1]!=':'||full.Length>150||root.TrimEnd('\\')==full||!Directory.Exists(full))throw Manual();
   if(new DriveInfo(root).DriveType!=DriveType.Fixed)throw Manual();
   foreach(string special in new[]{Environment.GetFolderPath(Environment.SpecialFolder.Windows),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),Paths.Root}){
    if(!string.IsNullOrWhiteSpace(special)&&(string.Equals(full,Full(special),StringComparison.OrdinalIgnoreCase)||Within(Full(special),full)))throw Manual();
   }
   if(string.Equals(full,Full(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),StringComparison.OrdinalIgnoreCase))throw Manual();
   AssertNoLinks(full);if(requireEntry&&(!File.Exists(P(full,Exe))||!File.Exists(P(full,Manifest))))throw Manual();
  }
  internal static string CandidateIssue(string install){try{CheckInstall(install);if(File.Exists(MarkerPath(install)))return "В этой папке уже есть незавершённое обновление.";ExactLayout(install,ReadManifest(install).Keys,false,false,true);return "";}catch(UpdateFailure e){return e.Message;}catch{return "Не удалось проверить папку приложения. Распакуйте полный архив в отдельную папку.";}}
  internal static bool Candidate(){return CandidateIssue(CurrentInstall)=="";}
  // Never open, hash, back up, copy, rename or delete private voice files. Package and staging stay strict.
  static bool LooseVoice(string name){return name.StartsWith("voices/",StringComparison.Ordinal)&&name.IndexOf('/',7)<0&&name.Length>7+".cvqvoice".Length&&name.EndsWith(".cvqvoice",StringComparison.OrdinalIgnoreCase);}
  internal static BundleTree VerifyInstalled(string root,string expectedManifest,bool pending,CancellationToken ct){return VerifyTree(root,expectedManifest,pending,ct,true);}
  internal static string FileHash(string path,CancellationToken ct){
   AssertNoLinks(path);using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))using(var sha=SHA256.Create()){
    var b=new byte[131072];int n;while((n=f.Read(b,0,b.Length))>0){ct.ThrowIfCancellationRequested();sha.TransformBlock(b,0,n,b,0);}sha.TransformFinalBlock(new byte[0],0,0);
    return BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
   }
  }
  static string TextLimited(string path,int max){AssertNoLinks(path);if(new FileInfo(path).Length>max)throw Manual();return File.ReadAllText(path,new UTF8Encoding(false,true));}
  static void WriteNewText(string path,string content){using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){var bytes=new UTF8Encoding(false,true).GetBytes(content);f.Write(bytes,0,bytes.Length);f.Flush(true);}}
  static Dictionary<string,string> ReadManifest(string root){
   var text=TextLimited(P(root,Manifest),128*1024);var map=new Dictionary<string,string>(StringComparer.Ordinal);var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   using(var reader=new StringReader(text)){string line;while((line=reader.ReadLine())!=null){
    if(line.Length<67||line.Substring(64,2)!="  "||!Hex.IsMatch(line.Substring(0,64)))throw Manual();
    string name=line.Substring(66);
    if(name==Manifest||!ReleaseUpdater.SafeName(name)||!unique.Add(name)||map.Count>=199)throw Manual();
    map.Add(name,line.Substring(0,64));
   }}
   if(!ReleaseUpdater.Required.All(name=>map.ContainsKey(name)))throw Manual();return map;
  }
  static void Enumerate(string root,string here,List<string> files,List<string> dirs){
   AssertNoLinks(here);foreach(var file in Directory.EnumerateFiles(here)){AssertNoLinks(file);files.Add(file.Substring(root.Length+1).Replace('\\','/'));if(files.Count>1000)throw Manual();}
   foreach(var dir in Directory.EnumerateDirectories(here)){AssertNoLinks(dir);dirs.Add(dir.Substring(root.Length+1).Replace('\\','/'));if(dirs.Count>1000)throw Manual();Enumerate(root,dir,files,dirs);}
  }
  static void ExactLayout(string root,IEnumerable<string> names,bool pending,bool allowMissing=false,bool installed=false){
   var files=new List<string>();var dirs=new List<string>();Enumerate(root,root,files,dirs);
   var wanted=new HashSet<string>(names,StringComparer.Ordinal);wanted.Add(Manifest);if(pending)wanted.Add(Marker);
   if(installed){files.RemoveAll(n=>!wanted.Contains(n)&&LooseVoice(n));if(files.Any(n=>!wanted.Contains(n)))throw Fail("В папке программы есть посторонние файлы. Автозамена недоступна: распакуйте весь ZIP в новую пустую папку. Исходная папка останется без изменений.");}
   if(allowMissing?files.Any(n=>!wanted.Contains(n))||pending&&!files.Contains(Marker):!wanted.SetEquals(files))throw Manual();var expectedDirs=new HashSet<string>(StringComparer.Ordinal);
   foreach(string name in wanted){int i=name.LastIndexOf('/');while(i>0){string d=name.Substring(0,i);expectedDirs.Add(d);i=d.LastIndexOf('/');}}
   if(allowMissing?dirs.Any(n=>!expectedDirs.Contains(n)):!expectedDirs.SetEquals(dirs))throw Manual();
  }
  internal static BundleTree VerifyTree(string root,string expectedManifest,bool pending,CancellationToken ct,bool installed=false){
   AssertNoLinks(root);var outp=new BundleTree{ManifestHash=FileHash(P(root,Manifest),ct)};
   if(expectedManifest!=null&&outp.ManifestHash!=expectedManifest)throw Manual();var files=ReadManifest(root);
   ExactLayout(root,files.Keys,pending,false,installed);foreach(var item in files){ct.ThrowIfCancellationRequested();string path=P(root,item.Key);var len=new FileInfo(path).Length;
    if(len<0||len>ReleaseUpdater.MaxExpanded-outp.Bytes||FileHash(path,ct)!=item.Value)throw Manual();
    outp.Bytes+=len;outp.Hashes.Add(item.Key,item.Value);
   }
   outp.Hashes.Add(Manifest,outp.ManifestHash);return outp;
  }
  static void CopyFileChecked(string source,string destination){AssertNoLinks(source);AssertNoLinks(Path.GetDirectoryName(destination));File.Copy(source,destination,false);AssertNoLinks(destination);}
  static BundleTree CopyTree(string from,string destination,BundleTree tree,CancellationToken ct){
   Directory.CreateDirectory(destination);AssertNoLinks(destination);foreach(var name in tree.Hashes.Keys){ct.ThrowIfCancellationRequested();string to=P(destination,name);Directory.CreateDirectory(Path.GetDirectoryName(to));CopyFileChecked(P(from,name),to);}
   return VerifyTree(destination,tree.ManifestHash,false,ct);
  }
  static string ZipManifest(string zipPath){using(var zip=new ZipArchive(new FileStream(zipPath,FileMode.Open,FileAccess.Read,FileShare.Read),ZipArchiveMode.Read,false))using(var input=zip.GetEntry(Manifest).Open())using(var sha=SHA256.Create()){return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();}}
  static void SameNames(BundleTree old,BundleTree next){if(!new HashSet<string>(old.Hashes.Keys,StringComparer.Ordinal).SetEquals(next.Hashes.Keys))throw Manual();}
  static void VerifyPayload(string path,InstallPlan plan,CancellationToken ct){
   AssertNoLinks(path);if(new FileInfo(path).Length!=plan.Size||FileHash(path,ct)!=plan.Hash)throw Fail("Размер или SHA-256 скачанного ZIP не совпадает. Замена отменена.");
   ReleaseUpdater.ValidateArchive(path,ct);
  }
  static void ValidatePlan(InstallPlan p,string install,string work){
   if(p==null||!IdPattern.IsMatch(p.Id??"")||p.InstallLeaf!=Path.GetFileName(install)||!string.Equals(p.InstallDir,install,StringComparison.OrdinalIgnoreCase)||!string.Equals(Work(install,p.Id),work,StringComparison.OrdinalIgnoreCase)||!Hex.IsMatch(p.Hash??"")||!Hex.IsMatch(p.OldManifest??"")||!Hex.IsMatch(p.NewManifest??"")||p.Size<1||p.Size>ReleaseUpdater.MaxArchive||ReleaseVersion.Parse(p.Tag)==null||p.ParentPid<=0||p.ParentStart<=0||!new[]{"Prepared","Ready","Mutating","Booting","Committed","RollingBack"}.Contains(p.Phase))throw Manual();
   CheckInstall(install,false);AssertNoLinks(work);PlanNewTree(p);
  }
  static void StorePlan(string work,InstallPlan plan){AssertNoLinks(work);foreach(string n in new[]{"plan.json","plan.json.bak"}){var candidate=P(work,n);if(File.Exists(candidate)||Directory.Exists(candidate))AssertNoLinks(candidate);}var data=Encoding.UTF8.GetBytes(J.Write(plan));var protectedData=ProtectedData.Protect(data,Encoding.ASCII.GetBytes("ChatVoice.Update.v1"),DataProtectionScope.CurrentUser);J.Atomic(P(work,"plan.json"),Convert.ToBase64String(protectedData));}
  static InstallPlan ReadProtectedPlan(string work){foreach(string n in new[]{"plan.json","plan.json.bak"}){string path=P(work,n);if(!File.Exists(path))continue;AssertNoLinks(path);try{var boxed=Convert.FromBase64String(TextLimited(path,256*1024));var data=ProtectedData.Unprotect(boxed,Encoding.ASCII.GetBytes("ChatVoice.Update.v1"),DataProtectionScope.CurrentUser);return J.Read<InstallPlan>(new UTF8Encoding(false,true).GetString(data));}catch{}}throw Manual();}
  static BundleTree PlanNewTree(InstallPlan p){if(p.NewHashes==null||p.NewHashes.Count>200)throw Manual();var tree=new BundleTree{ManifestHash=p.NewManifest};var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(var kv in p.NewHashes){if(!ReleaseUpdater.SafeName(kv.Key)||!unique.Add(kv.Key)||!Hex.IsMatch(kv.Value??""))throw Manual();tree.Hashes.Add(kv.Key,kv.Value);}
   if(!tree.Hashes.ContainsKey(Manifest)||tree.Hashes[Manifest]!=p.NewManifest||!ReleaseUpdater.Required.All(name=>tree.Hashes.ContainsKey(name)))throw Manual();return tree;
  }
  internal static InstallPlan ReadPlan(string install,string work){var p=ReadProtectedPlan(work);ValidatePlan(p,install,work);return p;}
  static bool Marked(string install,string id){return File.Exists(MarkerPath(install))&&TextLimited(MarkerPath(install),64)==id;}
  static void RemoveMarker(string install,string id){if(!Marked(install,id))throw Manual();File.Delete(MarkerPath(install));}
  static string MarkerId(string install){var s=TextLimited(MarkerPath(install),64);if(!IdPattern.IsMatch(s))throw Manual();return s;}
  static void SafeCleanup(string install,string work,string id){
   if(!string.Equals(Work(install,id),work,StringComparison.OrdinalIgnoreCase))throw Manual();
   if(!Directory.Exists(work))return;var files=new List<string>();var dirs=new List<string>();Enumerate(work,work,files,dirs);Directory.Delete(work,true);
  }
  internal static InstallPlan Prepare(UpdateRelease release,string archive,string install,CancellationToken ct){
   if(release==null||!release.Immutable||release.Version.CompareTo(ReleaseVersion.Parse(ReleaseUpdater.CurrentTag))<=0||release.Name!=ReleaseUpdater.AssetName(release.Version)||release.Url!=ReleaseUpdater.ReleasePage+"/download/"+release.Version.Tag+"/"+release.Name||!Hex.IsMatch(release.Hash??"")||release.Size<1||release.Size>ReleaseUpdater.MaxArchive)throw Fail("Для автоматической замены необходим новый неизменяемый релиз GitHub.");
   CheckInstall(install);if(File.Exists(MarkerPath(install)))throw Manual();
   var old=VerifyInstalled(install,null,false,ct);
   if(new DriveInfo(Path.GetPathRoot(install)).AvailableFreeSpace<old.Bytes+release.Size*2+128L*1024*1024)throw Fail("Недостаточно места для резервной копии и новой версии.");
   var id=Guid.NewGuid().ToString("N");var work=Work(install,id);if(Directory.Exists(work)||File.Exists(work))throw Manual();
   Directory.CreateDirectory(work);AssertNoLinks(work);try{
    var self=Process.GetCurrentProcess();var plan=new InstallPlan{Id=id,InstallLeaf=Path.GetFileName(install),InstallDir=install,Tag=release.Version.Tag,Hash=release.Hash,Size=release.Size,OldManifest=old.ManifestHash,ParentPid=self.Id,ParentStart=self.StartTime.ToUniversalTime().Ticks,Phase="Prepared"};
    var copy=P(work,"payload.zip");CopyFileChecked(archive,copy);
    using(var pin=new FileStream(copy,FileMode.Open,FileAccess.Read,FileShare.Read)){
     VerifyPayload(copy,plan,ct);
     var next=P(work,"new");Directory.CreateDirectory(next);
     using(var zip=new ZipArchive(new FileStream(copy,FileMode.Open,FileAccess.Read,FileShare.Read),ZipArchiveMode.Read,false)){long need=old.Bytes+zip.Entries.Sum(e=>e.Length)+zip.Entries.Max(e=>e.Length)+64L*1024*1024;if(new DriveInfo(Path.GetPathRoot(install)).AvailableFreeSpace<need)throw Fail("Недостаточно места для резервной копии и распакованного обновления.");foreach(var entry in zip.Entries){ct.ThrowIfCancellationRequested();if(!ReleaseUpdater.SafeName(entry.FullName))throw Manual();var destination=P(next,entry.FullName);Directory.CreateDirectory(Path.GetDirectoryName(destination));AssertNoLinks(Path.GetDirectoryName(destination));
      using(var src=entry.Open())using(var f=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None)){var buffer=new byte[131072];int n;long sum=0;while((n=src.Read(buffer,0,buffer.Length))>0){ct.ThrowIfCancellationRequested();sum+=n;if(sum>entry.Length)throw Manual();f.Write(buffer,0,n);}if(sum!=entry.Length)throw Manual();f.Flush(true);}
     }}
     plan.NewManifest=ZipManifest(copy);var incoming=VerifyTree(next,plan.NewManifest,false,ct);SameNames(old,incoming);plan.NewHashes=new Dictionary<string,string>(incoming.Hashes,StringComparer.Ordinal);
     CopyTree(install,P(work,"old"),old,ct);
    }
    foreach(string file in new[]{Exe,"sherpa-onnx.dll","sherpa-onnx-c-api.dll","onnxruntime.dll"})CopyFileChecked(P(install,file),P(work,file==Exe?"helper.exe":file));
    StorePlan(work,plan);return plan;
   }catch{try{SafeCleanup(install,work,id);}catch{}throw;}
  }
  internal static void VerifyStaging(string install,string work,InstallPlan plan,CancellationToken ct){
   ValidatePlan(plan,install,work);var payload=P(work,"payload.zip");using(var pin=new FileStream(payload,FileMode.Open,FileAccess.Read,FileShare.Read)){
    VerifyPayload(payload,plan,ct);if(ZipManifest(payload)!=plan.NewManifest)throw Manual();
    var old=VerifyOldBackup(install,work,plan,ct);var incoming=VerifyTree(P(work,"new"),plan.NewManifest,false,ct);SameNames(old,incoming);if(incoming.Hashes.Any(kv=>plan.NewHashes[kv.Key]!=kv.Value))throw Manual();
   }
  }
  internal static BundleTree VerifyOldBackup(string install,string work,InstallPlan plan,CancellationToken ct){
   ValidatePlan(plan,install,work);var old=VerifyTree(P(work,"old"),plan.OldManifest,false,ct);SameNames(old,PlanNewTree(plan));return old;
  }
  // Old and new match the same approved layout. Never overwrite unexpected or user-created content.
  // SHA256SUMS and EXE are replaced last; a crash leaves the entry point present for recovery.
  internal static void SwapFiles(string install,string work,InstallPlan plan,bool rollback,CancellationToken ct){
   var old=VerifyOldBackup(install,work,plan,ct);var next=rollback?PlanNewTree(plan):VerifyTree(P(work,"new"),plan.NewManifest,false,ct);SameNames(old,next);if(next.Hashes.Any(kv=>plan.NewHashes[kv.Key]!=kv.Value))throw Manual();ExactLayout(install,old.Hashes.Keys,true,rollback,true);
   var source=rollback?old:next;foreach(string name in old.Hashes.Keys.OrderBy(n=>n==Exe?2:n==Manifest?1:0).ThenBy(n=>n,StringComparer.Ordinal)){
    ct.ThrowIfCancellationRequested();string current=P(install,name);bool missing=!File.Exists(current);var installed=missing?null:FileHash(current,ct);
    if((!missing||!rollback)&&installed!=old.Hashes[name]&&installed!=next.Hashes[name])throw Fail("Файлы программы изменились вне обновления. Резервная копия сохранена.");
    if(installed==source.Hashes[name])continue;
    var src=P(P(work,rollback?"old":"new"),name);string temp=P(work,"swap-"+Guid.NewGuid().ToString("N")+".tmp"),oldPart=P(work,"replace-backup-"+Guid.NewGuid().ToString("N")+".bak");bool mark=!rollback&&(name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||name==Exe);
    try{CopyFileChecked(src,temp);if(FileHash(temp,ct)!=source.Hashes[name])throw Manual();if(mark&&!ReleaseUpdater.HasInternetMark(temp))ReleaseUpdater.WriteInternetMark(temp);if(mark&&!ReleaseUpdater.HasInternetMark(temp))throw Fail("Не удалось сохранить Internet Zone. Замена отменена.");
     if(missing){Directory.CreateDirectory(Path.GetDirectoryName(current));AssertNoLinks(Path.GetDirectoryName(current));File.Move(temp,current);}else{AssertNoLinks(current);File.Replace(temp,current,oldPart,false);}
     if(mark&&!ReleaseUpdater.HasInternetMark(current))ReleaseUpdater.WriteInternetMark(current);if(mark&&!ReleaseUpdater.HasInternetMark(current))throw Fail("Не удалось сохранить Internet Zone. Замена отменена.");
     if(FileHash(current,ct)!=source.Hashes[name])throw Manual();if(File.Exists(oldPart)){AssertNoLinks(oldPart);File.Delete(oldPart);}
#if QA
     if(QaAfterSwap!=null)QaAfterSwap(name);
#endif
    }finally{if(File.Exists(temp))File.Delete(temp);}
   }
   VerifyInstalled(install,source.ManifestHash,true,ct);
  }
  internal static void PreflightExisting(string install,CancellationToken ct){CheckInstall(install);VerifyInstalled(install,null,false,ct);if(File.Exists(MarkerPath(install)))throw Manual();}
 internal static bool Busy(){
  using(var mutex=new Mutex(false,UpdateMutex)){bool held=false;try{try{held=mutex.WaitOne(0);}catch(AbandonedMutexException){held=true;}return !held;}finally{if(held)mutex.ReleaseMutex();}}
 }
 static bool Acquire(Mutex mutex,int timeout){try{return mutex.WaitOne(timeout);}catch(AbandonedMutexException){return true;}}
 static string ReadyName(string id){return "Local\\ChatVoice.Update.Ready."+id;}
 static string StartedName(string id){return "Local\\ChatVoice.Update.Started."+id;}
 static string CommitName(string id){return "Local\\ChatVoice.Update.Commit."+id;}
 static void ErrorNote(string work,string text){try{WriteNewText(P(work,"failure.txt"),text);}catch{}}
 static string LaunchError(string work){try{return TextLimited(P(work,"failure.txt"),4096);}catch{return "Не удалось запустить безопасное обновление. Программа не заменена.";} }
 static Process StartHelperProcess(string helper,string work,string verb,string id){
  AssertNoLinks(helper);return Process.Start(new ProcessStartInfo(helper,verb+" "+id){UseShellExecute=false,WorkingDirectory=work,CreateNoWindow=true});
 }
 static bool WaitReady(Process p,EventWaitHandle ready,int timeout){
  var timer=Stopwatch.StartNew();while(timer.ElapsedMilliseconds<timeout){if(ready.WaitOne(50))return !p.HasExited;if(p.HasExited)return false;}return false;
 }
 internal static void HandOff(string install,InstallPlan plan,bool recover){
  string work=Work(install,plan.Id),helper=P(work,"helper.exe");
  if(recover){helper=P(work,"recover-"+Guid.NewGuid().ToString("N")+".exe");CopyFileChecked(P(install,Exe),helper);}
  using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,ReadyName(plan.Id))){
   ready.Reset();using(var p=StartHelperProcess(helper,work,recover?"--recover-update":"--apply-update",plan.Id)){
    if(p==null)throw Fail("Не удалось запустить помощник обновления.");
    if(!WaitReady(p,ready,150000)){if(!p.HasExited){try{p.Kill();p.WaitForExit(5000);}catch{}}throw Fail(LaunchError(work));}
    if(!Marked(install,plan.Id))throw Manual();
   }
  }
 }
 static Process CheckParent(string install,InstallPlan plan,string helper){
  Process parent=Process.GetProcessById(plan.ParentPid);try{
   string path=parent.MainModule.FileName;if(parent.StartTime.ToUniversalTime().Ticks!=plan.ParentStart||!string.Equals(Path.GetFullPath(path),P(install,Exe),StringComparison.OrdinalIgnoreCase)||parent.HasExited||FileHash(path,CancellationToken.None)!=FileHash(helper,CancellationToken.None))throw Manual();
   return parent;
  }catch{parent.Dispose();throw;}
 }
 static void SamePublicRelease(InstallPlan plan){
#if QA
   if(QaActive){var r=QaRelease(Path.Combine(Paths.Root,"updates",ReleaseUpdater.AssetName(ReleaseVersion.Parse(plan.Tag))));if(r.Hash!=plan.Hash||r.Size!=plan.Size||r.Version.Tag!=plan.Tag)throw Manual();return;}
#endif
  using(var client=new ReleaseUpdater()){
   var r=client.Check(CancellationToken.None).GetAwaiter().GetResult();
   if(r==null||!r.Immutable||r.Version.Tag!=plan.Tag||r.Size!=plan.Size||r.Hash!=plan.Hash)throw Fail("Релиз GitHub изменился или больше не доступен для автоматического обновления.");
  }
 }
 static Process Restart(string install,string args){
  string path=P(install,Exe);AssertNoLinks(path);
  var info=new ProcessStartInfo(path,args){UseShellExecute=true,WorkingDirectory=install};
#if QA
   if(QaActive)info.UseShellExecute=false;
#endif
   return Process.Start(info);
 }
 static void ShowError(string text){
#if QA
   if(QaActive){QaReport("ERROR "+text);return;}
#endif
   MessageBox.Show(text,"ChatVoice Studio · обновление",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
 internal static int RunHelper(string verb,string id){
  string work=Path.GetDirectoryName(Application.ExecutablePath),install=null;InstallPlan plan=null;bool applying=false,parentClosed=false,oldRestored=false,committed=false,readySet=false,validatedWork=false;
  bool recovery=verb=="--recover-update";string failure=null;bool restartOld=false;Process child=null;
  using(var update=new Mutex(false,UpdateMutex))using(var single=new Mutex(false,AppMutex)){
   bool held=false,appHeld=false;
   try{
    if(!IdPattern.IsMatch(id??"")||!Path.GetFileName(work).Equals(WorkPrefix+id,StringComparison.Ordinal)||!new Regex(@"\A(?:helper|recover-[a-f0-9]{32})\.exe\z").IsMatch(Path.GetFileName(Application.ExecutablePath)))throw Manual();
    AssertNoLinks(work);var data=ReadProtectedPlan(work);
    if(data==null||string.IsNullOrWhiteSpace(data.InstallLeaf)||data.InstallLeaf=="."||data.InstallLeaf==".."||data.InstallLeaf.IndexOfAny(Path.GetInvalidFileNameChars())>=0||data.InstallLeaf.EndsWith(".")||data.InstallLeaf.EndsWith(" "))throw Manual();
    install=P(Path.GetDirectoryName(work),data.InstallLeaf);plan=ReadPlan(install,work);validatedWork=true;
    if(plan.Id!=id||(recovery&&!Marked(install,id))||(!recovery&&plan.Phase!="Prepared"))throw Manual();
    held=Acquire(update,0);if(!held)throw Fail("Другое обновление уже выполняется.");
    using(var parent=CheckParent(install,plan,Application.ExecutablePath)){
     if(recovery)VerifyOldBackup(install,work,plan,CancellationToken.None);else VerifyStaging(install,work,plan,CancellationToken.None);
     if(!recovery){SamePublicRelease(plan);VerifyInstalled(install,plan.OldManifest,false,CancellationToken.None);
      WriteNewText(MarkerPath(install),id);plan.Phase="Ready";StorePlan(work,plan);
     }
     using(var ready=EventWaitHandle.OpenExisting(ReadyName(id))){ready.Set();readySet=true;}
     if(!parent.WaitForExit(60000))throw Fail("Приложение не завершилось за 60 секунд. Замена отменена.");
     parentClosed=true;
    }
    appHeld=Acquire(single,5000);if(!appHeld)throw Fail("Приложение ещё работает. Замена отменена.");
    if(recovery){
     if(plan.Phase=="Committed"){VerifyInstalled(install,plan.NewManifest,true,CancellationToken.None);RemoveMarker(install,id);committed=true;}
     else {plan.Phase="RollingBack";StorePlan(work,plan);SwapFiles(install,work,plan,true,CancellationToken.None);RemoveMarker(install,id);oldRestored=true;}
    }else{
     // Recheck local staged bytes and old install only after ALL parent handles have closed.
     VerifyStaging(install,work,plan,CancellationToken.None);VerifyInstalled(install,plan.OldManifest,true,CancellationToken.None);
     plan.Phase="Mutating";StorePlan(work,plan);applying=true;
     SwapFiles(install,work,plan,false,CancellationToken.None);
     plan.Phase="Booting";StorePlan(work,plan);
     using(var started=new EventWaitHandle(false,EventResetMode.ManualReset,StartedName(id)))
     using(var commit=new EventWaitHandle(false,EventResetMode.ManualReset,CommitName(id))){
      started.Reset();commit.Reset();
      single.ReleaseMutex();appHeld=false;single.Dispose(); // The update marker and update lock guard the child startup.
      child=Restart(install,"--update-start "+id);
      if(child==null||!WaitReady(child,started,BootTimeout())||child.HasExited)throw Fail("Новая версия не запустилась. Возвращаем прежнюю.");
      plan.Phase="Committed";StorePlan(work,plan);
      RemoveMarker(install,id);committed=true;commit.Set();
#if QA
      QaReport("HELPER_COMMITTED");
#endif
     }
    }
   }catch(Exception e){
    failure=e is UpdateFailure?e.Message:"Безопасная замена остановилась: "+e.GetType().Name;
    if(child!=null&&!committed&&!child.HasExited){try{child.Kill();child.WaitForExit(10000);}catch{}}
    if(plan!=null&&held&&install!=null&&!committed&&File.Exists(MarkerPath(install))){
     try{
      if(!Marked(install,id))throw Manual();if(applying||recovery){if(!parentClosed)throw Manual();if(child!=null&&!child.HasExited)throw Manual();using(var rollbackGuard=new Mutex(false,AppMutex)){bool got=Acquire(rollbackGuard,5000);if(!got)throw Fail("Другая копия программы запущена.");try{plan.Phase="RollingBack";StorePlan(work,plan);SwapFiles(install,work,plan,true,CancellationToken.None);oldRestored=true;}finally{rollbackGuard.ReleaseMutex();}}}
      RemoveMarker(install,id);
      restartOld=parentClosed;failure+=" Прежняя версия сохранена.";
     }catch{failure+=" Не удаляйте резервную папку: "+work+". Восстановление можно повторить при следующем запуске.";}
    }else if(parentClosed&&!committed)restartOld=true;
   }finally{
    if(child!=null)child.Dispose();if(appHeld)single.ReleaseMutex();if(held)update.ReleaseMutex();
   }
  }
  if(failure!=null&&validatedWork)ErrorNote(work,failure);
  if(parentClosed&&(recovery&&(oldRestored||committed)||restartOld)){
#if QA
   QaReport("HELPER_RESTORED "+(oldRestored||restartOld));
#endif
   try{using(var old=Restart(install,"")){} }catch{ShowError("Запустите ChatVoice Studio вручную. Резервная папка: "+work);} }
  if(failure!=null&&readySet)ShowError(failure);
  return failure==null?0:1;
 }
 internal sealed class Boot:IDisposable{
  readonly string install,work,id;readonly EventWaitHandle started,commit;public volatile bool Committed;
  public Boot(string dir,string token){install=dir;id=token;work=Work(install,id);var p=ReadPlan(install,work);
   if(p.Phase!="Booting"||p.Tag!=ReleaseUpdater.CurrentTag||!Marked(install,id)||!Busy())throw Manual();
   VerifyInstalled(install,p.NewManifest,true,CancellationToken.None);started=EventWaitHandle.OpenExisting(StartedName(id));commit=EventWaitHandle.OpenExisting(CommitName(id));
  }
  public async Task<bool> Shown(){
   started.Set();bool ok=await Task.Run(()=>commit.WaitOne(65000));if(!ok){try{var p=ReadPlan(install,work);ok=p.Phase=="Committed"&&!Busy();if(ok){bool pending=File.Exists(MarkerPath(install));VerifyInstalled(install,p.NewManifest,pending,CancellationToken.None);if(pending)RemoveMarker(install,id);}}catch{ok=false;}}
   if(ok){Committed=true;var cleanup=Task.Run(()=>{for(int i=0;i<20;i++){Thread.Sleep(500);try{if(!Busy()){SafeCleanup(install,work,id);break;}}catch{}}});}return ok;
  }
  public void Dispose(){started.Dispose();commit.Dispose();}
 }
 // Normal startup never reaches the runtime while a partially applied bundle is present.
 // Crash recovery starts an exact self-copy, exits, then restores complete verified old files.
 internal static void CleanupAborted(string install,InstallPlan plan){if(!Busy())try{string work=Work(install,plan.Id);if(File.Exists(MarkerPath(install))){var record=ReadPlan(install,work);if((record.Phase!="Prepared"&&record.Phase!="Ready")||!Marked(install,plan.Id))return;VerifyInstalled(install,record.OldManifest,true,CancellationToken.None);RemoveMarker(install,plan.Id);}SafeCleanup(install,work,plan.Id);}catch{}}
 internal static bool StartRecoveryIfNeeded(string install){
  if(Busy()){ShowError("Обновление ChatVoice уже выполняется. Дождитесь перезапуска.");return true;}
  if(!File.Exists(MarkerPath(install)))return false;
  var id=MarkerId(install);var work=Work(install,id);var plan=ReadPlan(install,work);
  if(plan.Phase=="Committed"){VerifyInstalled(install,plan.NewManifest,true,CancellationToken.None);RemoveMarker(install,id);try{SafeCleanup(install,work,id);}catch{}return false;}
  using(var parent=Process.GetCurrentProcess()){plan.ParentPid=parent.Id;plan.ParentStart=parent.StartTime.ToUniversalTime().Ticks;}StorePlan(work,plan);HandOff(install,plan,true);return true;
 }
 }
}
