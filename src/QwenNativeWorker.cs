// Private native GPU worker protocol. No network APIs, file/profile keys or UI.
// Compiled as separate embedded x64 console executable; only QwenSandbox can launch it.
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
namespace ChatVoice {
 internal static class QwenPipe {
  internal const int Magic=0x31564E51,Protocol=1,Hello=1,Ready=2,Profile=10,Synth=11,Cancel=12,Shutdown=13,ProfileReady=20,Chunk=21,Done=22,Error=99;
  internal const int MaxTextBytes=1024,MaxRefTextBytes=6400,MaxChunkSamples=30720,MaxFrames=384;
  static readonly UTF8Encoding U8=new UTF8Encoding(false,true);
  internal static void Require(bool good,string reason){if(!good)throw new InvalidDataException(reason);}
  internal static void Text(BinaryWriter w,string s,int max){byte[] b=U8.GetBytes(s??"");Require(b.Length<=max,"Text frame too large.");w.Write(b.Length);w.Write(b);}
  internal static string Text(BinaryReader r,int max){int n=r.ReadInt32();Require(n>=0&&n<=max,"Invalid text frame.");byte[] b=r.ReadBytes(n);Require(b.Length==n,"Truncated text frame.");return U8.GetString(b);}
  internal static void Floats(BinaryWriter w,float[] values){w.Write(values.Length);foreach(float x in values)w.Write(x);}
  internal static float[] Floats(BinaryReader r,int min,int max){int n=r.ReadInt32();Require(n>=min&&n<=max,"Float buffer bound.");var a=new float[n];for(int i=0;i<n;i++){a[i]=r.ReadSingle();Require(!Single.IsNaN(a[i])&&!Single.IsInfinity(a[i]),"Invalid float.");}return a;}
  internal static void Latents(BinaryWriter w,Tuple<float[],int[],int> p){QwenNativeAbi.CheckLatents(p.Item1,p.Item2,p.Item3);w.Write(p.Item3);Floats(w,p.Item1);w.Write(p.Item2.Length);foreach(int i in p.Item2)w.Write(i);}
  internal static Tuple<float[],int[],int> Latents(BinaryReader r){int t=r.ReadInt32();Require(t>=1&&t<=MaxFrames,"Invalid latent frames.");float[] speaker=Floats(r,1024,1024);int n=r.ReadInt32();Require(n==16*t,"Invalid latent shape.");var codes=new int[n];for(int i=0;i<n;i++)codes[i]=r.ReadInt32();QwenNativeAbi.CheckLatents(speaker,codes,t);return Tuple.Create(speaker,codes,t);}
  internal static void Clear(Tuple<float[],int[],int> p){if(p!=null){Array.Clear(p.Item1,0,p.Item1.Length);Array.Clear(p.Item2,0,p.Item2.Length);}}
 }
 internal sealed class QwenNativeWorker {
  sealed class Request {public int Kind,Id,Mode;public string Text,Language;public long Seed;public float[] Pcm;public Tuple<float[],int[],int> Latents;}
  readonly BlockingCollection<Request> queue=new BlockingCollection<Request>(1);
  BinaryReader reader;BinaryWriter writer;int jobId,cancelId,lastId,stopping;
  Tuple<float[],int[],int> profile;string transcript;
  void Reader(){
   try{while(Volatile.Read(ref stopping)==0){int kind=reader.ReadInt32();if(kind==QwenPipe.Shutdown){Interlocked.Exchange(ref stopping,1);queue.CompleteAdding();return;}
    int id=reader.ReadInt32();QwenPipe.Require(id>=1,"Invalid request ID.");
    if(kind==QwenPipe.Cancel){if(Volatile.Read(ref jobId)==id)Interlocked.Exchange(ref cancelId,id);continue;}
    QwenPipe.Require((kind==QwenPipe.Profile||kind==QwenPipe.Synth)&&id>lastId&&Interlocked.CompareExchange(ref jobId,id,0)==0,"Invalid/concurrent request.");
    lastId=id;Interlocked.Exchange(ref cancelId,0);var q=new Request{Kind=kind,Id=id};
    if(kind==QwenPipe.Profile){q.Mode=reader.ReadInt32();QwenPipe.Require(q.Mode==1||q.Mode==2,"Invalid reference format.");q.Text=QwenPipe.Text(reader,QwenPipe.MaxRefTextBytes);QwenPipe.Require(!String.IsNullOrWhiteSpace(q.Text),"Missing ICL text.");
     if(q.Mode==1)q.Latents=QwenPipe.Latents(reader);else q.Pcm=QwenPipe.Floats(reader,72000,720000);
    }else{q.Text=QwenPipe.Text(reader,QwenPipe.MaxTextBytes);q.Language=QwenPipe.Text(reader,30);q.Seed=reader.ReadInt64();}
    if(!queue.TryAdd(q))throw new IOException("Worker input overflow.");
   }}catch{Interlocked.Exchange(ref stopping,1);try{queue.CompleteAdding();}catch{}}
  }
  bool Cancelled(int id){return Volatile.Read(ref stopping)!=0||Volatile.Read(ref cancelId)==id;}
  void Fail(int id,string reason){Interlocked.Exchange(ref jobId,0);writer.Write(QwenPipe.Error);writer.Write(id);QwenPipe.Text(writer,reason,120);writer.Flush();}
  void Profile(QwenNativeAbi q,Request cmd){
   bool returned=false;var watch=Stopwatch.StartNew();Tuple<float[],int[],int> next=null;
   try{if(Cancelled(cmd.Id))throw new OperationCanceledException();next=cmd.Mode==1?cmd.Latents:q.Extract(cmd.Pcm);QwenNativeAbi.CheckLatents(next.Item1,next.Item2,next.Item3);
    if(Cancelled(cmd.Id))throw new OperationCanceledException();
    q.ResetPrefix();QwenPipe.Clear(profile);profile=next;next=null;transcript=cmd.Text;Interlocked.Exchange(ref jobId,0);
    writer.Write(QwenPipe.ProfileReady);writer.Write(cmd.Id);writer.Write((long)watch.ElapsedMilliseconds);writer.Write(cmd.Mode==2);
    if(cmd.Mode==2)QwenPipe.Latents(writer,profile);writer.Flush();returned=true;
   }catch(OperationCanceledException){Fail(cmd.Id,"CANCELLED");}
    catch{Fail(cmd.Id,"PROFILE_INVALID");}
   finally{if(cmd.Pcm!=null)Array.Clear(cmd.Pcm,0,cmd.Pcm.Length);if(!returned&&next!=null)QwenPipe.Clear(next);}
  }
  void Synth(QwenNativeAbi q,Request cmd){
   if(profile==null){Fail(cmd.Id,"NO_REFERENCE");return;}
   int count=0;var sw=Stopwatch.StartNew();
   try{
    int status=q.Stream(cmd.Text,cmd.Language,profile,transcript,cmd.Seed,pcm=>{
     if(Cancelled(cmd.Id))return false;
     // Only saturated finite PCM16 leaves the isolated worker. Parent never receives
     // native pointers, unbounded allocations, diagnostic text or filesystem paths.
     writer.Write(QwenPipe.Chunk);writer.Write(cmd.Id);writer.Write(pcm.Length);
     var output=new byte[pcm.Length*2];for(int i=0;i<pcm.Length;i++){short value=(short)Math.Round(Math.Max(-1,Math.Min(1,pcm[i]))*32767);output[2*i]=(byte)value;output[2*i+1]=(byte)(value>>8);}
     writer.Write(output);writer.Flush();count+=pcm.Length;return !Cancelled(cmd.Id);
    },()=>Cancelled(cmd.Id));
    Interlocked.Exchange(ref jobId,0);writer.Write(QwenPipe.Done);writer.Write(cmd.Id);writer.Write(status);writer.Write((long)sw.ElapsedMilliseconds);writer.Write(count);writer.Flush();
   }catch(QwenFrameCapException){Fail(cmd.Id,"FRAME_CAP");}catch{Fail(cmd.Id,"SYNTHESIS_FAILED");}
  }
  internal int Run(string quant){
   QwenNativeAbi.RequireContained();QwenPipe.Require(quant=="Q4_K_M"||quant=="Q8_0","Invalid quantization.");
   using(reader=new BinaryReader(Console.OpenStandardInput(),Encoding.UTF8,true))using(writer=new BinaryWriter(Console.OpenStandardOutput(),Encoding.UTF8,true)){
    try{
     if(reader.ReadInt32()!=QwenPipe.Magic||reader.ReadInt32()!=QwenPipe.Protocol)return 2;
     writer.Write(QwenPipe.Hello);writer.Write(QwenPipe.Protocol);writer.Flush();
     string bin=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);var sw=Stopwatch.StartNew();
     using(var q=QwenNativeAbi.OpenVerified(bin,Path.Combine(Path.GetDirectoryName(bin),"downloads"),quant)){
      writer.Write(QwenPipe.Ready);writer.Write((long)sw.ElapsedMilliseconds);writer.Flush();
      var thread=new Thread(Reader){IsBackground=true,Name="Qwen pipe control"};thread.Start();
      foreach(var request in queue.GetConsumingEnumerable()){if(Volatile.Read(ref stopping)!=0)break;if(request.Kind==QwenPipe.Profile)Profile(q,request);else Synth(q,request);}
      return 0;
     }
    }catch{try{Fail(0,"GPU_INITIALIZATION_FAILED");}catch{}return 1;}
    finally{QwenPipe.Clear(profile);profile=null;transcript=null;}
   }
  }
  // This method is an entry point only in the independently compiled worker.
  static int Main(string[] args){try{if(args.Length!=2||args[0]!="--qwen-worker")return 2;return new QwenNativeWorker().Run(args[1]);}catch{return 2;}}
 }
}
