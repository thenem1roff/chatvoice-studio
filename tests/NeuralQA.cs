using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;
namespace ChatVoice {
public class NeuralQA{
 static int pass;
 static void OK(string name,bool value){if(!value)throw new Exception("FAIL "+name);pass++;Console.WriteLine("OK "+name);}
 static void WaveFile(string path,NeuralPcm p){using(var w=new BinaryWriter(File.Create(path))){w.Write(new[]{'R','I','F','F'});w.Write(p.Bytes.Length+36);w.Write(new[]{'W','A','V','E','f','m','t',' '});w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(p.Rate);w.Write(p.Rate*2);w.Write((short)2);w.Write((short)16);w.Write(new[]{'d','a','t','a'});w.Write(p.Bytes.Length);w.Write(p.Bytes);}}
 static double Rss(){using(var p=Process.GetCurrentProcess()){p.Refresh();return p.WorkingSet64/1048576.0;}}
 static double Cpu(){using(var p=Process.GetCurrentProcess()){return p.TotalProcessorTime.TotalSeconds;}}
 static double Percentile(List<double>x,double q){var a=x.OrderBy(v=>v).ToArray();double i=(a.Length-1)*q;int j=(int)i;return j==a.Length-1?a[j]:a[j]*(1-i+j)+a[j+1]*(i-j);}
 class NoNetwork:HttpMessageHandler{public int Calls;protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){Calls++;throw new Exception("Network called");}}
 static async Task Until(Func<bool>x){var until=DateTime.UtcNow.AddSeconds(25);while(!x()&&DateTime.UtcNow<until)await Task.Delay(20);if(!x())throw new TimeoutException("engine wait");}
 static async Task Run(string[] args){
  string tmp=Paths.Root=Path.Combine(Path.GetTempPath(),"ChatVoice-NeuralQA-"+Guid.NewGuid());Directory.CreateDirectory(tmp);
  bool shortRun=args.Contains("--short");var c=new Config{Provider=NeuralPack.Provider,NeuralThreads=2,Volume=0,AutoConnect=false,Dedupe=false,UserInterval=0};
  OK("quality always 8 steps/default ID7",NeuralPack.Steps==8&&c.NeuralVoice==7);
  OK("auto language Cyrillic and EN",NeuralPack.Language(c,"Привет GG")=="ru"&&NeuralPack.Language(c,"Hello GG")=="en");
  OK("role voice names bounded/does not load arbitrary profile",NeuralPack.VoiceId(c,"Supertonic-2")==2&&NeuralPack.VoiceId(c,"../../secret")==7&&NeuralPack.VoiceId(c,"Supertonic-10")==7);
  var text=new string('a',319)+"😀 "+new string('b',430);var pieces=NeuralPack.Parts(text).ToArray();OK("long input bounded without splitting surrogate",pieces.All(p=>p.Length<=320&&!char.IsLowSurrogate(p[0])&&!char.IsHighSurrogate(p[p.Length-1])));
  OK("plain text does not invoke model expression tags",!NeuralPack.Clean("<laugh> test").Contains("<"));
  bool denied=false;try{await NeuralTts.Generate(c,"","Привет",CancellationToken.None);}catch(InvalidOperationException){denied=true;}OK("terms required before inference",denied&&!NeuralTts.Loaded);
  c.NeuralTermsAccepted=true;
  // Do not touch the packaged model; use a separate bad directory.
  var bad=Path.Combine(tmp,"bad");Directory.CreateDirectory(bad);File.WriteAllText(Path.Combine(bad,"duration_predictor.int8.onnx"),"bad");NeuralPack.TestRoot=bad;
  bool badDenied=false;try{await NeuralTts.Generate(c,"","test",CancellationToken.None);}catch(IOException ex){badDenied=ex.Message.Contains("целостности");}
  OK("corrupt weights rejected before native load",badDenied&&!NeuralTts.Loaded);NeuralPack.TestRoot=Path.Combine(tmp,"missing");
  bool missing=false;try{await NeuralTts.Generate(c,"","test",CancellationToken.None);}catch(IOException ex){missing=ex.Message.Contains("отсутствует");}OK("missing weights friendly error",missing&&!NeuralTts.Loaded);NeuralPack.TestRoot=null;
  var corpus=new[]{"Привет, чат! Всем отличного вечера.","Я уже думал, что это победа, а потом меня снова поймали на контратаке.","Он тридцать раз менял персонажей, но всё равно не нашёл своего мейна.","Nice comeback, chat! That was a perfect round.","Сегодня играем Tekken 8, потом смотрим replay. GG, nice combo!","Привет, nem1roff! Я выиграл со счётом три — два. Кто следующий?","А вот это замок! Поставь замок на дверь и не забудь про атаку.","Здорово! Как настроение? Слышно меня или опять что-то не так?"};
  var clock=Stopwatch.StartNew();var firstPcm=await NeuralTts.Generate(c,"",corpus[0],CancellationToken.None);if(firstPcm.Rate!=44100||firstPcm.Bytes.Length==0)throw new Exception("PCM");Console.WriteLine("Cold first PCM ms="+clock.ElapsedMilliseconds+" RSS="+Rss().ToString("F1"));
  OK("real local neural PCM at original sample rate",firstPcm.Rate==44100&&firstPcm.Bytes.Any(b=>b!=0)&&NeuralTts.Loaded);
  if(args.Contains("--waves"))WaveFile(Path.Combine(Environment.CurrentDirectory,"Supertonic3-ID7-RU.wav"),firstPcm);
  foreach(var nt in new[]{1,2,3,4}){
   c.NeuralThreads=nt;await NeuralTts.Generate(c,"",corpus[0],CancellationToken.None);
   var times=new List<double>();double cpu=0,seconds=0,peak=0;int count=shortRun?3:16;
   for(int i=0;i<count;i++){var watch=Stopwatch.StartNew();double cpu0=Cpu();var a=await NeuralTts.Generate(c,"",corpus[i%corpus.Length],CancellationToken.None);
    double wall=watch.Elapsed.TotalMilliseconds, dur=a.Bytes.Length/(2.0*a.Rate);cpu+=Cpu()-cpu0;seconds+=dur;peak=Math.Max(peak,Rss());times.Add(wall);
    if(a.Bytes.Length<=10000||!a.Bytes.Any(b=>b!=0)||a.Rate!=44100)throw new Exception("invalid audio");if(args.Contains("--waves")&&i==3&&nt==2)WaveFile(Path.Combine(Environment.CurrentDirectory,"Supertonic3-ID7-EN.wav"),a);
    Console.WriteLine("SYNTH threads="+nt+" index="+i+" first_ms="+wall.ToString("F1")+" audio_sec="+dur.ToString("F2")+" RSS="+Rss().ToString("F1"));
   }
   Console.WriteLine("BENCH threads="+nt+" n="+count+" p50_ms="+Percentile(times,.5).ToString("F1")+" p95_ms="+Percentile(times,.95).ToString("F1")+" peak_rss_mib="+peak.ToString("F1")+" cpu_per_audio_sec="+(cpu/seconds).ToString("F3"));
  }
  c.NeuralThreads=2;var ownStop=new CancellationTokenSource();var running=NeuralTts.Generate(c,"",corpus[1],ownStop.Token);await Task.Delay(20);ownStop.Cancel();bool cancelled=false;try{await running;}catch(OperationCanceledException){cancelled=true;}ownStop.Dispose();OK("native callback cancellation produces no stale PCM",cancelled);
  var h=new NoNetwork();int sinks=0,keys=0;long read=0;var led=Path.Combine(tmp,"usage.json");Speech.TestTransport(new HttpClient(h),async(s,dev,gain,ct,first,p)=>{await Task.Delay(1);return 0;},d=>{},x=>{keys++;throw new Exception("secret touched");});
  Speech.TestNeuralSink(async(s,dev,gain,ct,first,p,rate)=>{if(rate!=44100)throw new Exception("resampled");int n;byte[] b=new byte[4096];long total=0;while((n=await s.ReadAsync(b,0,b.Length,ct))>0){if(total==0&&first!=null)first();total+=n;}Interlocked.Increment(ref sinks);Interlocked.Add(ref read,total);return total;});
  c.Cache=true;using(var e=new Engine(c,led)){e.Enqueue(new Msg{Kind="test",Text=corpus[3],Name="test"});await Until(()=>e.Played==1||e.Failures>0);OK("Engine -> Speech -> Supertonic -> 44.1k silent sink",e.Played==1&&sinks==1&&read>10000);OK("no network, secrets, or cloud charges",h.Calls==0&&keys==0&&e.Budget.SessionRequests==0&&e.Budget.Session==0);e.Enqueue(new Msg{Kind="test",Text=corpus[3],Name="test"});await Until(()=>e.Played==2||e.Failures>0);OK("repeated local cached message plays",e.Played==2&&sinks==2&&h.Calls==0&&e.Budget.SessionRequests==0);
   c.NeuralTermsAccepted=false;e.C=c;e.Enqueue(new Msg{Kind="test",Text=corpus[0]});await Until(()=>e.Failures>0);OK("revoked terms block next local speech, no network/charges",sinks==2&&h.Calls==0&&e.Budget.SessionRequests==0);}
  NeuralTts.RequestUnload();OK("explicit unload",!NeuralTts.Loaded);double before=Rss();
  c.NeuralTermsAccepted=true;await NeuralTts.Generate(c,"",corpus[0],CancellationToken.None);
  OK("unloaded model reloads",NeuralTts.Loaded);
  await Task.Delay(16500);OK("warm model survives former idle interval",NeuralTts.Loaded);NeuralTts.RequestUnload();OK("explicit release after idle",!NeuralTts.Loaded);Console.WriteLine("RSS after unload MiB="+Rss().ToString("F1")+" prior="+before.ToString("F1"));
  if(args.Contains("--device-silence")&&Environment.OSVersion.Platform==PlatformID.Win32NT){using(var silence=new MemoryStream(new byte[44100*2/4])){long n=await Wave.PlayRate(silence,"",()=>0,CancellationToken.None,()=>{},()=>false,44100);OK("actual WinMM 44.1k silent PCM route (no audible sound)",n==44100*2/4);}}Directory.Delete(tmp,true);Console.WriteLine("PASS NEURAL "+pass);
 }
 public static int Main(string[]args){try{Run(args).GetAwaiter().GetResult();return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{NeuralTts.RequestUnload();}}
}}

