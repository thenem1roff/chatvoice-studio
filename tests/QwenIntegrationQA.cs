
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Net.Http;
using System.Speech.Synthesis;
namespace ChatVoice {
internal static class QwenIntegrationQA {
 static int good;static void Check(bool ok,string label){if(!ok)throw new IOException("FAIL "+label);Console.WriteLine("OK "+label);good++;}
 static string PackParent,Isolated,Quant="Q4_K_M";
 static QwenLocalProfile Synthetic(){var path=Path.Combine(Isolated,"synthetic-reference.wav");string t="Добро пожаловать. Это тестовый синтетический голос. Сегодня мы проверяем скорость и качество озвучивания.";using(var synth=new SpeechSynthesizer()){var v=synth.GetInstalledVoices().FirstOrDefault(x=>x.Enabled&&x.VoiceInfo.Culture.TwoLetterISOLanguageName=="ru");if(v==null)throw new IOException("offline RU SAPI not available");synth.SelectVoice(v.VoiceInfo.Name);synth.SetOutputToWaveFile(path);synth.Speak(t);synth.SetOutputToNull();}var profile=QwenProfileFormat.ParseWav(path,"Synthetic system QA",t,"Russian",true);File.Delete(path);return profile;}
 static int callbacks;static volatile bool paced;
 static async Task<long> Sink(Stream stream,string device,Func<int> gain,CancellationToken ct,Action first,Func<bool> paused,int rate){
  if(rate!=24000)throw new IOException("Wrong sample rate");byte[] b=new byte[4096];long result=0;bool sound=false;while(true){ct.ThrowIfCancellationRequested();while(paused!=null&&paused())await Task.Delay(20,ct).ConfigureAwait(false);int n=await stream.ReadAsync(b,0,b.Length,ct).ConfigureAwait(false);if(n==0)break;if(n%2!=0)throw new IOException("Odd PCM");if(!sound){for(int i=1;i<n;i+=2)if(b[i]!=0){sound=true;break;}if(!sound)throw new IOException("First buffer remains silent");if(first!=null)first();Interlocked.Increment(ref callbacks);}result+=n;if(paced)await Task.Delay(n*1000/(rate*2),ct).ConfigureAwait(false);}
  if(result==0||!sound)throw new IOException("Empty audio");return result;
 }
 static async Task Run(){
  var c=new Config{QwenPackParent=PackParent,Provider="Qwen3 GPU",Backup="Нет",Enabled=true,QwenQuant=Quant,QwenLanguage="ru",QwenReserveMiB=512,GapMs=0,Speed=100};c.Validate();var none=CancellationToken.None;
  Check(QwenPack.LooksInstalled(c),"actual isolated pack exact layout");QwenPack.VerifyInstalled(c,none);Check(true,"every selected pack SHA");
  using(QwenPack.VerifyAndPin(c,none)){bool setupDenied=false,uninstallDenied=false;try{await QwenPack.Setup(c,null,none);}catch(IOException){setupDenied=true;}try{QwenPack.Uninstall(c);}catch(IOException){uninstallDenied=true;}Check(setupDenied&&uninstallDenied,"active verified lease prevents package mutation");}
  await QwenPack.Setup(c,p=>Console.WriteLine("SETUP "+p.Stage+" "+p.Completed+"/"+p.Total),none);Check(true,"fully seeded pack repair without network");
  var p0=Synthetic();QwenProfiles.Install(p0);c.QwenProfileId=p0.Info.Id;Array.Clear(p0.Data,0,p0.Data.Length);Check(QwenProfiles.Info(c.QwenProfileId)!=null,"DPAPI synthetic profile install");
  var preGpu=QwenGpu.Probe(512,c.QwenQuant);
  using(var time=new CancellationTokenSource(TimeSpan.FromMinutes(5))){var sw=Stopwatch.StartNew();await QwenTts.Prepare(c,time.Token);Console.WriteLine("COLD prepare+synthetic ref+warmup ms "+sw.ElapsedMilliseconds);Check(QwenTts.Status.Contains("Готова")&&QwenTts.GpuName==preGpu.Name,"actual isolated native GPU warmup");}
  var loadedGpu=QwenGpu.Probe(512,c.QwenQuant);Console.WriteLine("Resident-device-delta MiB "+(preGpu.Uuid==loadedGpu.Uuid?Math.Max(0,preGpu.FreeMiB-loadedGpu.FreeMiB).ToString():"not comparable")+" (desktop device-wide, no game)");
  Speech.TestTransport(new HttpClient(),null,x=>{},x=>{throw new IOException("Secret access forbidden in local QA");});Speech.TestNeuralSink(Sink);
  var ledger=new Ledger(Path.Combine(Isolated,"usage.json"));
  using(var time=new CancellationTokenSource(TimeSpan.FromSeconds(30))){
   await Speech.Speak(c.Provider,c,new Msg{Text="Привет, чат!",Kind="test"},"Привет, чат!",ledger,()=>100,()=>{},time.Token,()=>false,()=>c);
   Check(QwenTts.FirstMs<1000&&callbacks==1&&QwenTts.Rtf<1,"real warm streaming within one second, faster than spoken playback");Console.WriteLine("WARM first_ms "+QwenTts.FirstMs+" rawRTF "+QwenTts.Rtf);
  }
  if(Quant=="Q8_0"){using(var time=new CancellationTokenSource(TimeSpan.FromSeconds(30))){await Speech.Speak(c.Provider,c,new Msg{Kind="test"},"Проверка второго режима качества.",ledger,()=>100,()=>{},time.Token,()=>false,()=>c);Check(callbacks==2&&QwenTts.Rtf<1,"Q8 second warm phrase uses actual selected native pack");}await QwenTts.UnloadAndWait(none);Check(QwenTts.GpuName=="","Q8 GPU unloaded");QwenProfiles.Remove(c.QwenProfileId);return;}
  using(var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(8))){paced=true;bool stopped=false;try{await Speech.Speak(c.Provider,c,new Msg{Text="test",Kind="test"},"Проверяем отмену длинной речи, которая должна перестать звучать немедленно после команды. Следующие сообщения продолжатся.",ledger,()=>100,()=>cancel.Cancel(),cancel.Token,()=>false,()=>c);}catch(OperationCanceledException){stopped=true;}finally{paced=false;}Check(stopped,"cancellation during real playback");}
  using(var time=new CancellationTokenSource(TimeSpan.FromSeconds(25))){await Speech.Speak(c.Provider,c,new Msg{Kind="test",Text="Работа продолжается."},"Работа продолжается.",ledger,()=>100,()=>{},time.Token,()=>false,()=>c);Check(callbacks>=3&&QwenTts.Status.Contains("Готова"),"native worker reused after cancellation; no stale audio");}
  using(var longTime=new CancellationTokenSource(TimeSpan.FromSeconds(45))){string longText="Всем добрый вечер! Сегодня мы проверяем озвучку длинного сообщения, которое должно прозвучать полностью без обрыва. Затем читаем ещё одну фразу: двести пятьдесят семь, три тысячи восемьсот девяносто два. Спасибо всем зрителям.";int before=callbacks,parts=QwenTts.Parts(longText).Count();await Speech.Speak(c.Provider,c,new Msg{Kind="test"},longText,ledger,()=>100,()=>{},longTime.Token,()=>false,()=>c);Check(parts>=2&&callbacks-before==parts,"long RU message every bounded part streamed without token cap success");}
  using(var engine=Engine.ForUi(c,Path.Combine(Isolated,"usage-engine.json"))){for(int i=0;i<5;i++){var n=engine.Enqueue(new Msg{Kind="test",Text="Проверка очереди "+(i+1),Name="QA",Priority=4});Check(n==null,"queue input "+i);}var sw=Stopwatch.StartNew();while(engine.Played<5&&engine.Failures==0&&sw.ElapsedMilliseconds<60000)await Task.Delay(100);Check(engine.Played==5&&engine.Failures==0&&engine.Queue.Count==0,"actual Engine queue drains five messages");}
  await QwenTts.UnloadAndWait(none);Check(QwenTts.GpuName=="","GPU unloaded");
  // Exercise an in-flight unpublished worker startup and transition to Windows.
  using(var startup=new CancellationTokenSource(TimeSpan.FromSeconds(60))){
   var prep=QwenTts.Prepare(c,startup.Token);
   await Task.Delay(3500);
   var local=J.ReadProfile<Config>(J.WriteProfile(c));local.Provider="Windows";local.SystemVoice="Microsoft Irina Desktop";
   bool winStarted=false;Speech.TestTransport(new HttpClient(),async(stream,dev,gain,ct,first,pause)=>{Check(QwenTts.GpuName==""&&QwenTts.Status=="Не загружена","Windows sink starts only after GPU unload");winStarted=true;var b=new byte[4096];long total=0;int len;while((len=await stream.ReadAsync(b,0,b.Length,ct))>0){if(total==0)first();total+=len;}return total;},x=>{},x=>{throw new IOException("Unexpected key");});
   using(var delay=new CancellationTokenSource(TimeSpan.FromSeconds(35))){
    var localTask=Speech.Speak("Windows",local,new Msg{Kind="test"},"Проверка смены движка.",ledger,()=>100,()=>{},delay.Token,()=>false,()=>local);
    await Task.Delay(250);Check(!winStarted,"CPU synthesis waits during in-flight GPU startup");
    startup.Cancel();bool cancelled=false;try{await prep;}catch(OperationCanceledException){cancelled=true;}catch(IOException){cancelled=startup.IsCancellationRequested;}
    await localTask;Check(cancelled&&winStarted&&QwenTts.GpuName=="","cancel cold startup, exclusive CPU path, no overlap");
   }
  }
  var derived=QwenProfiles.ReadLatents(QwenProfiles.Info(c.QwenProfileId),c.QwenQuant);Check(derived!=null&&derived.Item1.Length==1024&&derived.Item3>0,"DPAPI derived reference cache saved");QwenPipe.Clear(derived);QwenProfiles.Remove(c.QwenProfileId);Check(QwenProfiles.Info(c.QwenProfileId)==null,"synthetic local profile removed");
 }
 static int Main(string[] args){try{if(args.Length<1||args.Length>2||args.Length==2&&args[1]!="Q8_0")throw new IOException("Need QA location; optional Q8_0.");if(args.Length==2)Quant=args[1];PackParent=Path.GetFullPath(args[0]);QwenSandbox.NoLinks(PackParent);if(!PackParent.EndsWith("ChatVoice-Qwen-AppQA",StringComparison.Ordinal))throw new IOException("Wrong isolated folder");Isolated=Path.Combine(PackParent,"profile-qa-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Isolated);Paths.Root=Isolated;Run().GetAwaiter().GetResult();Console.WriteLine("PASS "+good+" app-integration checks");return 0;}catch(Exception e){Console.WriteLine(e.ToString());return 1;}finally{try{QwenTts.UnloadAndWait(CancellationToken.None).GetAwaiter().GetResult();}catch{}if(Isolated!=null&&Directory.Exists(Isolated)){try{QwenSandbox.NoLinks(Isolated);Directory.Delete(Isolated,true);}catch{}}}}
}
}
