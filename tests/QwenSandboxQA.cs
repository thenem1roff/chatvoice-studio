using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
namespace ChatVoice {
 class QwenSandboxQA {
  static int Child(string[] args){
   try{bool read=File.ReadAllText(args[2])=="allowed synthetic";bool denied=false;try{File.ReadAllText(args[3]);}catch(UnauthorizedAccessException){denied=true;}catch(IOException){denied=true;}
    bool blocked=false;int code=0;try{using(var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)){
     IAsyncResult pending=socket.BeginConnect(IPAddress.Loopback,int.Parse(args[1]),null,null);if(!pending.AsyncWaitHandle.WaitOne(2500)){blocked=true;code=10060;}else socket.EndConnect(pending);pending.AsyncWaitHandle.Close();
    }}catch(SocketException e){code=e.ErrorCode;blocked=e.SocketErrorCode==SocketError.AccessDenied||e.SocketErrorCode==SocketError.TimedOut;}
    string ping=Console.ReadLine();Console.WriteLine("read="+read+" privateDenied="+denied+" socketBlocked="+blocked+" socketCode="+code+" pipe="+(ping=="synthetic ping"));Console.Out.Flush();return read&&denied&&blocked&&ping=="synthetic ping"?0:1;
   }catch(Exception e){Console.WriteLine("child failure "+e.GetType().Name);return 1;}
  }
  static async Task<int> Test(){
   string root=Path.Combine(Path.GetTempPath(),"ChatVoice-Qwen-SandboxQA-"+Guid.NewGuid().ToString("N")),pack=Path.Combine(root,"pack");Directory.CreateDirectory(pack);string exe=Path.Combine(pack,"SandboxProbe.exe"),allowed=Path.Combine(pack,"allowed.txt"),privateFile=Path.Combine(root,"private.txt");File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location,exe);File.WriteAllText(allowed,"allowed synthetic");File.WriteAllText(privateFile,"private synthetic");
   var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
   try{int port=((IPEndPoint)listener.LocalEndpoint).Port;Control(listener,port);using(var p=QwenSandbox.Launch(pack,exe,new[]{"--child",port.ToString(),allowed,privateFile})){
     using(var writer=new StreamWriter(p.Input,new System.Text.UTF8Encoding(false),1024,true)){writer.AutoFlush=true;await writer.WriteLineAsync("synthetic ping");}
     using(var reader=new StreamReader(p.Output,System.Text.Encoding.UTF8,true,1024,true)){var lineTask=Task.Run(()=>reader.ReadLine());if(await Task.WhenAny(lineTask,Task.Delay(10000))!=lineTask)throw new TimeoutException("isolated child pipe timeout");string result=await lineTask;Console.WriteLine(result);if(result==null||!result.Contains("read=True privateDenied=True socketBlocked=True socketCode=")||!result.Contains("pipe=True")||listener.Pending())throw new Exception("AppContainer boundary failed");}
     Control(listener,port);Console.WriteLine("PASS zero-capability AppContainer token, job, inherited isolated pipe, explicit pack read and blocked private sibling/loopback access; normal control connects before/after.");return 0;
    }
   }finally{listener.Stop();QwenSandbox.DeleteProfile(pack);string full=Path.GetFullPath(root),temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;if(full.StartsWith(temp,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(full).StartsWith("ChatVoice-Qwen-SandboxQA-",StringComparison.Ordinal)&&Directory.Exists(full))Directory.Delete(full,true);}
  }
  static void Control(TcpListener listener,int port){using(var client=new TcpClient()){client.Connect(IPAddress.Loopback,port);using(var accepted=listener.AcceptTcpClient()){}if(listener.Pending())throw new Exception("unexpected pending loopback");}}
  static int Main(string[] args){try{if(args.Length==4&&args[0]=="--child")return Child(args);return Test().GetAwaiter().GetResult();}catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}}
 }
}
