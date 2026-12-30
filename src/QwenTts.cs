using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace ChatVoice {
 internal sealed class QwenGpu {
  internal string Uuid,Name,Capability,Driver;internal int TotalMiB,FreeMiB;
  internal static QwenGpu Probe(int reserve,string quant){
   string exe=Path.Combine(Environment.SystemDirectory,"nvidia-smi.exe");if(!File.Exists(exe))exe=@"C:\Program Files\NVIDIA Corporation\NVSMI\nvidia-smi.exe";
   if(!File.Exists(exe))throw new IOException("Qwen3: драйвер NVIDIA или nvidia-smi не найден.");
   string output;
   using(var p=new Process{StartInfo=new ProcessStartInfo(exe,"--query-gpu=uuid,name,compute_cap,memory.total,memory.free,driver_version --format=csv,noheader,nounits"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}}){
    if(!p.Start())throw new IOException("Qwen3: проверка NVIDIA недоступна.");var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
    if(!p.WaitForExit(5000)){try{p.Kill();}catch{}throw new IOException("Qwen3: истекло время проверки NVIDIA.");}if(p.ExitCode!=0)throw new IOException("Qwen3: драйвер не предоставляет сведения CUDA.");output=stdout.GetAwaiter().GetResult();
   }
   var all=new List<QwenGpu>();foreach(string row in output.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){var p=row.Split(',').Select(x=>x.Trim()).ToArray();int total,free;if(p.Length==6&&Int32.TryParse(p[3],out total)&&Int32.TryParse(p[4],out free)&&new[]{"8.6","8.9","12.0"}.Contains(p[2])&&p[0].StartsWith("GPU-",StringComparison.Ordinal)&&free>=0&&total>=free)all.Add(new QwenGpu{Uuid=p[0],Name=Filter.Clip(p[1],80),Capability=p[2],TotalMiB=total,FreeMiB=free,Driver=Filter.Clip(p[5],40)});}
   if(all.Count==0)throw new IOException("Qwen3: нужна совместимая NVIDIA GPU (Ampere 8.6, Ada 8.9 или Blackwell 12.0).");
   int needed=(quant=="Q8_0"?3584:3072)+reserve;var best=all.OrderByDescending(g=>g.FreeMiB).First();if(best.FreeMiB<needed)throw new IOException("Qwen3: свободно "+best.FreeMiB+" МБ видеопамяти, требуется около "+needed+" МБ с выбранным запасом. Освободите VRAM или выберите другой движок.");
   return best;
  }
 }
 internal sealed class QwenNativeSession:IDisposable {
  readonly QwenSandbox worker;readonly IDisposable pins;readonly BinaryReader reader;readonly BinaryWriter writer;readonly object sendGate=new object();readonly Task stderr;
  int disposed,request;string profileKey="";internal readonly string Key,Quant;internal readonly QwenGpu Gpu;
  internal bool Alive{get{return Volatile.Read(ref disposed)==0&&worker.Alive;}}
  internal string ProfileKey{get{return profileKey;}}
  internal long ColdMs,ProfileMs;
  QwenNativeSession(QwenSandbox p,IDisposable lease,string key,string quant,QwenGpu gpu){worker=p;pins=lease;Key=key;Quant=quant;Gpu=gpu;reader=new BinaryReader(worker.Output,System.Text.Encoding.UTF8,true);writer=new BinaryWriter(worker.Input,System.Text.Encoding.UTF8,true);stderr=Task.Run(()=>{try{worker.Error.CopyTo(Stream.Null);}catch{}});}
  static IOException Fail(string code){switch(code){case "CANCELLED":return new IOException("Qwen3: подготовка отменена.");case "NO_REFERENCE":return new IOException("Qwen3: выберите приватный голос.");case "PROFILE_INVALID":return new IOException("Qwen3: голосовой профиль не совместим с моделью.");case "FRAME_CAP":return new IOException("Qwen3: фраза достигла предела генерации без подтверждённого окончания.");case "SYNTHESIS_FAILED":return new IOException("Qwen3: сбой синтеза.");default:return new IOException("Qwen3: ошибка CUDA или локального изолированного движка. Проверьте драйвер, видеопамять и комплект.");}}
  static string MakeKey(Config c){return QwenPack.Installed(c)+"|"+QwenPack.Quant(c)+"|"+c.QwenReserveMiB.ToString(CultureInfo.InvariantCulture);}
  internal static string ConfigKey(Config c){return MakeKey(c);}
  internal static QwenNativeSession Start(Config c,CancellationToken ct){
   ct.ThrowIfCancellationRequested();var gpu=QwenGpu.Probe(c.QwenReserveMiB,QwenPack.Quant(c));IDisposable pins=null;QwenSandbox worker=null;QwenNativeSession session=null;
   try{pins=QwenPack.VerifyAndPin(c,ct);ct.ThrowIfCancellationRequested();worker=QwenSandbox.Launch(QwenPack.Installed(c),QwenPack.Worker(c),new[]{"--qwen-worker",QwenPack.Quant(c)},true,false,gpu.Uuid);
    session=new QwenNativeSession(worker,pins,MakeKey(c),QwenPack.Quant(c),gpu);pins=null;worker=null;
    using(ct.Register(session.Terminate))using(var timer=new Timer(_=>session.Terminate(),null,TimeSpan.FromSeconds(180),Timeout.InfiniteTimeSpan)){
     session.Send(w=>{w.Write(QwenPipe.Magic);w.Write(QwenPipe.Protocol);});
     int kind=session.reader.ReadInt32();if(kind==QwenPipe.Error){session.reader.ReadInt32();throw Fail(QwenPipe.Text(session.reader,120));}if(kind!=QwenPipe.Hello||session.reader.ReadInt32()!=QwenPipe.Protocol)throw new IOException("Qwen3: несовместимый локальный протокол.");
     kind=session.reader.ReadInt32();if(kind==QwenPipe.Error){session.reader.ReadInt32();throw Fail(QwenPipe.Text(session.reader,120));}if(kind!=QwenPipe.Ready)throw new IOException("Qwen3: модель не готова.");session.ColdMs=session.reader.ReadInt64();if(session.ColdMs<0||session.ColdMs>180000)throw new IOException("Qwen3: некорректный статус загрузки.");
    }ct.ThrowIfCancellationRequested();return session;
   }catch{if(session!=null)session.Dispose();if(worker!=null)try{worker.Dispose();}catch(Exception e){QwenTts.FailRelease(e);throw;}if(pins!=null)pins.Dispose();ct.ThrowIfCancellationRequested();throw;}
  }
  void Send(Action<BinaryWriter> message){lock(sendGate){if(!Alive)throw new IOException("Qwen3: локальный процесс завершён.");message(writer);writer.Flush();}}
  internal void Terminate(){worker.Terminate();}
  int Next(){int n=Interlocked.Increment(ref request);if(n<=0)throw new IOException("Qwen3: исчерпан идентификатор запросов.");return n;}
  internal void PrepareProfile(QwenLocalProfile p,CancellationToken ct){
   string key=p.Info.Id+"|"+p.Info.Sha256+"|"+Quant+"|"+QwenPack.ManifestSha;if(profileKey==key)return;
   Tuple<float[],int[],int> converted=null;float[] source=null;bool encoded=false;
   try{
    if(p.Info.Format==QwenProfileFormat.TensorFormat)converted=QwenProfileFormat.NativeLatents(p.Data);
    else if(p.Info.Format==QwenProfileFormat.WavFormat){converted=QwenProfiles.ReadLatents(p.Info,Quant);if(converted==null){source=QwenProfileFormat.NativeWav24k(p.Data);encoded=true;}}
    else throw new IOException("Qwen3: неизвестный профиль.");
    int id=Next();using(ct.Register(Terminate))using(var timeout=new Timer(_=>Terminate(),null,TimeSpan.FromSeconds(150),Timeout.InfiniteTimeSpan)){
     Send(w=>{w.Write(QwenPipe.Profile);w.Write(id);w.Write(encoded?2:1);QwenPipe.Text(w,p.Info.RefText,QwenPipe.MaxRefTextBytes);if(encoded)QwenPipe.Floats(w,source);else QwenPipe.Latents(w,converted);});
     int kind=reader.ReadInt32(),response=reader.ReadInt32();if(response!=id)throw new IOException("Qwen3: несоответствие запроса профиля.");
     if(kind==QwenPipe.Error)throw Fail(QwenPipe.Text(reader,120));if(kind!=QwenPipe.ProfileReady)throw new IOException("Qwen3: некорректный ответ профиля.");
     ProfileMs=reader.ReadInt64();bool returned=reader.ReadBoolean();if(returned!=encoded)throw new IOException("Qwen3: некорректный формат ответа профиля.");
     if(returned){var derived=QwenPipe.Latents(reader);try{ct.ThrowIfCancellationRequested();QwenProfiles.SaveLatents(p.Info,Quant,derived);}finally{QwenPipe.Clear(derived);}}
    }ct.ThrowIfCancellationRequested();profileKey=key;
   }finally{QwenPipe.Clear(converted);if(source!=null)Array.Clear(source,0,source.Length);if(p.Data!=null)Array.Clear(p.Data,0,p.Data.Length);}
  }
  internal sealed class Result {public long GenerationMs;public int RawSamples;public double Rtf{get{return RawSamples<=0?0:GenerationMs/1000.0/(RawSamples/24000.0);}}}
  internal Result Render(string text,string language,QwenPcmStream output,CancellationToken ct){
   int id=Next(),samples=0;bool sending=false,terminal=false;var linked=output.Token;int didCancel=0;
   using(var timeout=new Timer(_=>Terminate(),null,Timeout.Infinite,Timeout.Infinite))
   using(var cancelKill=new Timer(_=>Terminate(),null,Timeout.Infinite,Timeout.Infinite)){
    Action cancel=()=>{if(Interlocked.Exchange(ref didCancel,1)!=0)return;try{cancelKill.Change(5000,Timeout.Infinite);}catch{}Task.Run(()=>{try{Send(w=>{w.Write(QwenPipe.Cancel);w.Write(id);});}catch{}});};
    try{
     linked.ThrowIfCancellationRequested();using(linked.Register(cancel)){
      timeout.Change(120000,Timeout.Infinite);lock(sendGate){linked.ThrowIfCancellationRequested();Send(w=>{w.Write(QwenPipe.Synth);w.Write(id);QwenPipe.Text(w,text,QwenPipe.MaxTextBytes);QwenPipe.Text(w,language,30);w.Write(-1L);});sending=true;}
      while(true){
       timeout.Change(samples==0?120000:30000,Timeout.Infinite);
       int kind=reader.ReadInt32(),response=reader.ReadInt32();
       if(response!=id)throw new IOException("Qwen3: несоответствие запроса аудио.");
       if(kind==QwenPipe.Chunk){int n=reader.ReadInt32();if(n<1||n>QwenPipe.MaxChunkSamples||n>24*24000-samples)throw new IOException("Qwen3: некорректная длина аудиопотока.");
        byte[] pcm=reader.ReadBytes(n*2);if(pcm.Length!=n*2)throw new EndOfStreamException();samples+=n;timeout.Change(Timeout.Infinite,Timeout.Infinite);
        if(!linked.IsCancellationRequested)try{output.Append(pcm);}catch(OperationCanceledException){cancel();}continue;
       }
       timeout.Change(Timeout.Infinite,Timeout.Infinite);
       if(kind==QwenPipe.Error){terminal=true;throw Fail(QwenPipe.Text(reader,120));}
       if(kind!=QwenPipe.Done)throw new IOException("Qwen3: неожиданный тип ответа.");
       int status=reader.ReadInt32();long ms=reader.ReadInt64();int count=reader.ReadInt32();terminal=true;cancelKill.Change(Timeout.Infinite,Timeout.Infinite);
       if(count!=samples||ms<0||ms>600000)throw new IOException("Qwen3: повреждённый итог аудиопотока.");
       if(linked.IsCancellationRequested||status==-5){output.Complete(new OperationCanceledException(linked));throw new OperationCanceledException(linked);}
       if(status!=0||count<=0)throw new IOException("Qwen3: модель не смогла озвучить фразу.");
       output.Complete();return new Result{GenerationMs=ms,RawSamples=count};
      }
     }
    }catch(Exception e){if(sending&&(!terminal||!(e is OperationCanceledException)))Terminate();output.Complete(e);throw;}
   }
  }
  public void Dispose(){if(Interlocked.Exchange(ref disposed,1)!=0)return;worker.Terminate();try{worker.Dispose();}catch(Exception e){QwenTts.FailRelease(e);throw;}try{reader.Dispose();writer.Dispose();}catch{}pins.Dispose();}
 }
 internal static class QwenTts {
  static readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);static readonly object sessionGate=new object();static QwenNativeSession session;static Task pendingUnload=Task.FromResult(true);static volatile string status="Не загружена",gpuName="",releaseProblem="";static long firstMs,lastGen,rawSamples;static double rtf;static int generation;
  public static string Status{get{return status;}}public static string GpuName{get{return gpuName;}}public static long FirstMs{get{return Interlocked.Read(ref firstMs);}}public static long GenerationMs{get{return Interlocked.Read(ref lastGen);}}public static double Rtf{get{return rtf;}}
  internal static void FailRelease(Exception e){releaseProblem=e.Message;status="Завершение GPU не подтверждено";}
  internal static bool Selected(Config c){return c.Provider=="Qwen3 GPU";}
  internal static string VoiceId(Config c,string mapped){if(QwenProfileFormat.Id(mapped)&&QwenProfiles.Info(mapped)!=null)return mapped;return c.QwenProfileId;}
  internal static string VoiceName(Config c,string mapped=null){var v=QwenProfiles.Info(VoiceId(c,mapped));return v==null?"Приватный голос не выбран":v.Name;}
  internal static IEnumerable<string> Parts(string text){text=(text??"").Trim();while(text.Length>100){int cut=100;for(int i=99;i>=50;i--)if(".!?;".IndexOf(text[i])>=0){cut=i+1;break;}if(cut==100){int i=text.LastIndexOf(' ',99);if(i>50)cut=i+1;}if(Char.IsHighSurrogate(text[cut-1]))cut--;yield return text.Substring(0,cut).Trim();text=text.Substring(cut).TrimStart();}if(text.Length>0)yield return text;}
  internal static string Language(Config c,string text){if(c.QwenLanguage=="ru")return "russian";if(c.QwenLanguage=="en")return "english";return text.Any(ch=>ch>='А'&&ch<='я'||ch=='ё'||ch=='Ё')?"russian":"english";}
  internal static void RequestUnload(){lock(sessionGate){Interlocked.Increment(ref generation);var old=session;session=null;if(old!=null){old.Terminate();var prior=pendingUnload;pendingUnload=Task.Run(async()=>{try{await prior.ConfigureAwait(false);}finally{old.Dispose();}});}status=releaseProblem==""?"Не загружена":"Завершение GPU не подтверждено";gpuName="";}}
  static async Task WaitUnload(CancellationToken ct){Task task;lock(sessionGate){task=pendingUnload;}if(!task.IsCompleted)await Task.WhenAny(task,Task.Delay(Timeout.Infinite,ct)).ConfigureAwait(false);ct.ThrowIfCancellationRequested();await task.ConfigureAwait(false);if(releaseProblem!="")throw new IOException(releaseProblem);}
  internal static async Task UnloadAndWait(CancellationToken ct){RequestUnload();await gate.WaitAsync(ct).ConfigureAwait(false);try{await WaitUnload(ct).ConfigureAwait(false);}finally{gate.Release();}}
  static void Drop(QwenNativeSession value){lock(sessionGate){if(session==value){session=null;status="Не загружена";gpuName="";}}if(value!=null)value.Dispose();}
  static async Task<QwenNativeSession> Ensure(Config c,string id,CancellationToken ct){
   ct.ThrowIfCancellationRequested();if(releaseProblem!="")throw new IOException(releaseProblem);string key=QwenNativeSession.ConfigKey(c);QwenNativeSession s;lock(sessionGate){s=session;}var profile=QwenProfiles.Info(id);if(profile==null)throw new IOException("Qwen3: сначала выберите приватный голос.");
   if(s==null||!s.Alive||s.Key!=key){
    if(s!=null)Drop(s);await WaitUnload(ct).ConfigureAwait(false);int g=Volatile.Read(ref generation);status="Проверяет CUDA и загружает модель";await NeuralTts.UnloadAndWait(ct).ConfigureAwait(false);
    s=await Task.Run(()=>QwenNativeSession.Start(c,ct),ct).ConfigureAwait(false);
    lock(sessionGate){if(g!=Volatile.Read(ref generation)||ct.IsCancellationRequested){s.Dispose();throw new OperationCanceledException(ct);}session=s;}
    gpuName=s.Gpu.Name;
   }
   string pk=profile.Id+"|"+profile.Sha256+"|"+s.Quant+"|"+QwenPack.ManifestSha;
   if(s.ProfileKey!=pk){status="Готовит приватный голос";var taskSession=s;await Task.Run(()=>taskSession.PrepareProfile(QwenProfiles.Read(id),ct),ct).ConfigureAwait(false);}
   status="Готова (модель в GPU)";return s;
  }
  internal static Task Maintain(Func<Task> action,CancellationToken ct){return Speech.Exclusive(()=>MaintainCore(action,ct),ct);}
  static async Task MaintainCore(Func<Task> action,CancellationToken ct){await gate.WaitAsync(ct).ConfigureAwait(false);try{RequestUnload();await WaitUnload(ct).ConfigureAwait(false);await action().ConfigureAwait(false);}finally{gate.Release();}}
  internal static Task Prepare(Config c,CancellationToken ct){return Speech.Exclusive(()=>PrepareCore(c,ct),ct);}
  static async Task PrepareCore(Config c,CancellationToken ct){
   await gate.WaitAsync(ct).ConfigureAwait(false);QwenNativeSession s=null;
   try{s=await Ensure(c,c.QwenProfileId,ct).ConfigureAwait(false);status="Прогревает GPU (без звука)";
    using(var output=new QwenPcmStream(100,ct)){Task<QwenNativeSession.Result> producer=Task.Run(()=>s.Render("Проверка голоса.","russian",output,ct));try{var buffer=new byte[4096];while(await output.ReadAsync(buffer,0,buffer.Length,ct).ConfigureAwait(false)>0){}await producer.ConfigureAwait(false);}finally{output.Abort();try{producer.GetAwaiter().GetResult();}catch{}output.Release();}}
    status="Готова (модель в GPU)";
   }catch{if(s!=null&&!s.Alive)Drop(s);else if(s==null)RequestUnload();throw;}finally{gate.Release();}
  }
  internal static async Task Play(Config c,Msg m,string part,Func<int> gain,CancellationToken ct,Action first,Func<bool> paused,Speech.RateSink sink){
   await gate.WaitAsync(ct).ConfigureAwait(false);QwenNativeSession s=null;QwenPcmStream output=null;Task<QwenNativeSession.Result> producer=null;bool began=false;
   try{
    s=await Ensure(c,VoiceId(c,m.Voice),ct).ConfigureAwait(false);output=new QwenPcmStream(c.Speed,ct);var clock=Stopwatch.StartNew();status="Озвучивает";
    producer=Task.Run(()=>s.Render(part,Language(c,part),output,ct));var count=await sink(output,c.Device,gain,ct,()=>{began=true;Interlocked.Exchange(ref firstMs,clock.ElapsedMilliseconds);if(first!=null)first();},paused,24000).ConfigureAwait(false);
    var result=await producer.ConfigureAwait(false);if(count<=0||!began)throw new IOException("Qwen3: пустой звук.");
    Interlocked.Exchange(ref lastGen,result.GenerationMs);Interlocked.Exchange(ref rawSamples,result.RawSamples);rtf=result.Rtf;status="Готова (модель в GPU)";
   }catch{if(s!=null&&!s.Alive)Drop(s);else if(s==null)RequestUnload();throw;}
   finally{try{
    if(output!=null){output.Abort();if(producer!=null)try{producer.GetAwaiter().GetResult();}catch{}output.Release();output.Dispose();}
    if(s!=null&&!s.Alive)Drop(s);else if(s!=null)status="Готова (модель в GPU)";
   }finally{gate.Release();}}
  }
 }
}
