// Compile standalone only (do not include in production assembly).
using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Text;
namespace ChatVoice {
#if PACK_QA_STANDALONE
 internal sealed class Config {public string QwenPackParent,QwenQuant;}
 internal static class Paths {public static string Root=Path.GetTempPath();}
 internal static class QwenSandbox {internal static void DeleteProfile(string path){} internal static void NoLinks(string path){for(string p=Path.GetFullPath(path);p!=null;){try{if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("link");}catch(FileNotFoundException){}catch(DirectoryNotFoundException){}string next=Path.GetDirectoryName(p);if(next==p)break;p=next;}}}
#endif
 internal static class QwenAssetsQA {
  static int count;static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);Console.WriteLine("OK "+name);count++;}
  static void Fail(Action a,string name){try{a();}catch(IOException){Check(true,name);return;}throw new Exception("FAIL "+name);}
  static QwenAsset Fixture(string folder,string filePath,byte[] content,string extra=null,int attrs=0){
   string zip=Path.Combine(folder,"test.zip");using(var f=new FileStream(zip,FileMode.CreateNew))using(var z=new ZipArchive(f,ZipArchiveMode.Create)){var e=z.CreateEntry(filePath);e.ExternalAttributes=attrs;using(var w=e.Open())w.Write(content,0,content.Length);if(extra!=null){e=z.CreateEntry(extra);using(var w=e.Open())w.WriteByte(123);}}
   return new QwenAsset{filename="test.zip",bytes=new FileInfo(zip).Length,sha256=QwenPack.FileSha(zip,CancellationToken.None),members=new List<QwenMember>{new QwenMember{path=filePath,destination="bin/qwen.dll",bytes=content.Length,sha256=QwenPack.Sha(content)}}};
  }
  static void RunCase(string root,Action<string> work){string dir=Path.Combine(root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);work(dir);}
  public static int Main(){
   var m=QwenPack.ReadManifest();
   Check(m.assets.Count==8,"exact manifest schema");
   Check(m.download_bytes==2789375128L,"all asset sizes");
   Check(QwenPack.ModelRevision=="5d83992436eae1d760afd27aff78a71d676296fc","profile revision remains original");
   var c=new Config{QwenQuant="Q4_K_M"};long q4=QwenPack.DownloadBytesFor(c);c.QwenQuant="Q8_0";long q8=QwenPack.DownloadBytesFor(c);
   Check(q8-q4==399886304L,"selected quant difference only");c.QwenQuant="other";Check(QwenPack.Quant(c)=="Q4_K_M","unknown quant defaults to Q4");
   foreach(string s in new[]{"../x","a/../x","C:/win","a\\b","/root","con.txt","CoM1.dll","com¹.dll","lpt².bin","aux","x/","a. ","a:ads","a//b","a\0b","a|b","conin$","a/."})Check(!QwenPack.SafeRelative(s),"reject "+s.Replace("\0","NUL"));
   Check(QwenPack.SafeRelative("bin/qwen.dll"),"allow exact relative path");Check(QwenPack.SafeRelative("licenses/README.md"),"allow notices");
   string root=Path.Combine(Path.GetTempPath(),"chatvoice-assets-qa-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
   try{
    byte[] data=Encoding.ASCII.GetBytes("synthetic pack QA; no native execution");
    RunCase(root,p=>{var a=Fixture(p,"pkg/qwen.dll",data,"pkg/not-needed.py");string stage=Path.Combine(p,"stage");Directory.CreateDirectory(stage);QwenPack.ExtractArchive(Path.Combine(p,"test.zip"),stage,a,CancellationToken.None);Check(File.ReadAllBytes(Path.Combine(stage,"bin","qwen.dll")).SequenceEqual(data),"exact allowlisted extraction");Check(!File.Exists(Path.Combine(stage,"pkg","not-needed.py")),"no Python extraction");});
    RunCase(root,p=>{var a=Fixture(p,"pkg/qwen.dll",data,"../escaped");Fail(()=>QwenPack.ExtractArchive(Path.Combine(p,"test.zip"),p,a,CancellationToken.None),"traversal rejected");});
    RunCase(root,p=>{var a=Fixture(p,"pkg/qwen.dll",data,"PKG/QWEN.DLL");Fail(()=>QwenPack.ExtractArchive(Path.Combine(p,"test.zip"),p,a,CancellationToken.None),"case-insensitive collision");});
    RunCase(root,p=>{var a=Fixture(p,"pkg/qwen.dll",data,null,unchecked((int)0xa0000000));Fail(()=>QwenPack.ExtractArchive(Path.Combine(p,"test.zip"),p,a,CancellationToken.None),"ZIP symlink rejected");});
    RunCase(root,p=>{var a=Fixture(p,"pkg/qwen.dll",data);a.sha256=new string('0',64);Fail(()=>QwenPack.ExtractArchive(Path.Combine(p,"test.zip"),p,a,CancellationToken.None),"archive digest rejected");});
    RunCase(root,p=>{var a=Fixture(p,"pkg/qwen.dll",data);a.members[0].sha256=new string('0',64);Fail(()=>QwenPack.ExtractArchive(Path.Combine(p,"test.zip"),p,a,CancellationToken.None),"member digest rejected");});
    RunCase(root,p=>{var a=Fixture(p,"pkg/qwen.dll",data);a.members[0].bytes++;Fail(()=>QwenPack.ExtractArchive(Path.Combine(p,"test.zip"),p,a,CancellationToken.None),"member size rejected");});
    RunCase(root,p=>{var a=Fixture(p,"pkg/qwen.dll",data);a.members[0].path="pkg/absent.dll";Fail(()=>QwenPack.ExtractArchive(Path.Combine(p,"test.zip"),p,a,CancellationToken.None),"missing exact member rejected");});
    RunCase(root,p=>{var a=Fixture(p,"pkg/qwen.dll",data);try{QwenPack.ExtractArchive(Path.Combine(p,"test.zip"),p,a,new CancellationToken(true));}catch(OperationCanceledException){Check(true,"cancelled extraction");return;}throw new Exception("not cancelled");});
   }finally{Directory.Delete(root,true);}
   Console.WriteLine("QwenAssetsQA "+count+"/"+count);return 0;
  }
 }
}
