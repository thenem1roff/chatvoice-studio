using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
namespace ChatVoice {
public delegate Task Speaker(string provider,Config cfg,Msg message,string text,Ledger ledger,Func<int> gain,Action first,CancellationToken cancel,Func<bool> paused,Func<Config> current);
public class Engine:IDisposable {
 readonly Speaker speaker;public int ActiveRank; public long Attempts,Failures,LastDuration,LastQueueWait,SumLatency,FirstCount;public volatile string ActiveVoice="";long lastEndTicks;
 public volatile Config C;public readonly Pending Queue=new Pending();public readonly Ledger Budget;readonly AutoResetEvent signal=new AutoResetEvent(false);readonly object l=new object();CancellationTokenSource root=new CancellationTokenSource(),active;Task work;
 public volatile bool Paused; public volatile string Now="",LastState="Готово",LastReason="",LastNet="Twitch отключён"; public long FirstMs,Played;bool catchUp,playingFifo;string lastName="";Msg repeat;
 public Engine(Config c,string ledger,Speaker testSpeaker=null){speaker=testSpeaker??Speech.Speak;C=c;Budget=new Ledger(ledger);work=Task.Run((Func<Task>)Run);}
 // UI owns a mutable editing model. The live engine sees a separate deep snapshot from
 // its first message, not only after the first settings save. Publish by one volatile
 // reference swap, so in-flight matcher/queue work can finish using the previous snapshot.
 static Config UiSnapshot(Config edited){return J.ReadProfile<Config>(J.WriteProfile(edited));}
 internal static Engine ForUi(Config edited,string ledger,Speaker testSpeaker=null){return new Engine(UiSnapshot(edited),ledger,testSpeaker);}
 internal void PublishUiConfig(Config edited,Action persist=null){var snapshot=UiSnapshot(edited);if(persist!=null)persist();C=snapshot;}

 public string Enqueue(Msg m){lock(l){var cfg=C;string no=Queue.Add(cfg,m,DateTime.UtcNow);if(no!=null)LastReason=no;else {if(cfg.Preempt&&!playingFifo&&!m.Fifo&&active!=null&&m.Priority>ActiveRank)active.Cancel();signal.Set();}return no;}}
 public static Msg Copy(Msg m){return new Msg{Name=m.Name,Text=m.Text,Kind=m.Kind,Amount=m.Amount,Role=m.Role,Roles=m.Roles,Voice=m.Voice,Volume=m.Volume,Priority=m.Priority,Reward=m.Reward};}
 public void Replay(){lock(l){if(repeat!=null){var m=Copy(repeat);m.Kind="test";m.Priority=4;Enqueue(m);}}}
 public void Notify(){if(C.Provider!="Supertonic"&&C.Backup!="Supertonic")NeuralTts.RequestUnload();if(C.Provider!="Qwen3 GPU"||!C.Enabled)QwenTts.RequestUnload();signal.Set();}
 public void Skip(){lock(l){if(active!=null)active.Cancel();}signal.Set();}
 public void Stop(bool disable){lock(l){if(disable)C.Enabled=false;Queue.Clear();if(active!=null)active.Cancel();}signal.Set();}
 public void PauseAfterStop(){lock(l){Paused=true;if(active!=null)active.Cancel();}signal.Set();}
 public void Pause(){lock(l){Paused=!Paused;}signal.Set();}
 async Task Run(){var stop=root.Token;while(!stop.IsCancellationRequested){Msg m=null;Config cfg;CancellationTokenSource a=null;lock(l){cfg=C;if(!stop.IsCancellationRequested&&cfg.Enabled&&!Paused){m=Queue.Next(cfg,DateTime.UtcNow);if(m!=null){a=active=CancellationTokenSource.CreateLinkedTokenSource(stop);ActiveRank=m.Priority;playingFifo=m.Fifo;if(m.Fifo&&Config.AllChat(cfg.Mode)){int waiting=Queue.Count;if(waiting>=5)catchUp=true;else if(waiting<=1)catchUp=false;if(catchUp)cfg=cfg.AtSpeed(Math.Min(175,(int)Math.Round(cfg.Speed*1.10,MidpointRounding.AwayFromZero)));}else catchUp=false;ActiveVoice=cfg.Provider=="Qwen3 GPU"?QwenTts.VoiceName(cfg,m.Voice):string.IsNullOrEmpty(m.Voice)?(cfg.Provider=="Yandex"?cfg.YandexVoice:cfg.Provider=="Supertonic"?NeuralPack.SelectedVoiceName(cfg):cfg.SystemVoice):m.Voice;Now=m.Name+" · "+m.Text;}}}if(m==null){await Task.Run(()=>WaitHandle.WaitAny(new[]{signal,stop.WaitHandle})).ConfigureAwait(false);continue;}
 var itemClock=Stopwatch.StartNew();try{long end=Interlocked.Read(ref lastEndTicks);if(end!=0&&cfg.GapMs>0){int gap=cfg.GapMs-(int)Math.Min(int.MaxValue,(DateTime.UtcNow.Ticks-end)/TimeSpan.TicksPerMillisecond);if(gap>0)await Task.Delay(gap,a.Token).ConfigureAwait(false);}Interlocked.Exchange(ref LastQueueWait,(long)(DateTime.UtcNow-m.At).TotalMilliseconds);LastState="Синтез речи";Interlocked.Increment(ref Attempts);var text=m.Text;if(m.Kind=="chat"&&(cfg.NickMode=="Всегда"||(cfg.NickMode=="При смене"&&m.Name!=lastName)))text=Filter.Fill(cfg.NickTemplate,m);if(Filter.ContainsBlocked(cfg,text)){LastReason="стоп-слово";LastState="Пропущено фильтром";Interlocked.Increment(ref Queue.Dropped);continue;}text=Filter.Clip(text,Math.Min(1800,cfg.MaxChars+100));var sw=Stopwatch.StartNew();int began=0;Action first=()=>{System.Threading.Interlocked.Exchange(ref FirstMs,sw.ElapsedMilliseconds);System.Threading.Interlocked.Exchange(ref began,1);Interlocked.Add(ref SumLatency,sw.ElapsedMilliseconds);Interlocked.Increment(ref FirstCount);LastState="Воспроизведение";};Func<int> gain=()=>C.Muted?0:C.Volume*m.Volume/100;
 bool backupNeeded=false;try{await speaker(cfg.Provider,cfg,m,text,Budget,gain,first,a.Token,()=>Paused,()=>C).ConfigureAwait(false);}catch(Exception ex){if((cfg.Provider=="Supertonic"&&!C.NeuralTermsAccepted)||a.IsCancellationRequested||ex is AudioFailure||began!=0||cfg.Backup=="Нет"||cfg.Backup==cfg.Provider||C.Backup!=cfg.Backup||C.Provider!=cfg.Provider||!C.Enabled)throw;Paths.Log("fallback "+cfg.Provider+" -> "+cfg.Backup+" "+ex.GetType().Name);backupNeeded=true;}if(backupNeeded){if(cfg.Provider=="Qwen3 GPU"&&cfg.Backup=="Yandex")throw new IOException("Qwen3: облачный резервный движок отключён.");ActiveVoice=cfg.Backup+" · по умолчанию";var cp=Copy(m);cp.Voice="";await speaker(cfg.Backup,cfg,cp,text,Budget,gain,first,a.Token,()=>Paused,()=>C).ConfigureAwait(false);}
 if(!a.IsCancellationRequested){lock(l){lastName=m.Name;repeat=Copy(m);}Interlocked.Increment(ref Played);LastState="Озвучено";}}
 catch(Exception ex){LastState=a.IsCancellationRequested?"Остановлено":Safe(ex);if(!a.IsCancellationRequested){Interlocked.Increment(ref Failures);Paths.Log("synthesis "+cfg.Provider+" "+ex.GetType().Name);}}
 finally{lock(l){if(active==a)active=null;Now="";ActiveVoice="";Interlocked.Exchange(ref LastDuration,itemClock.ElapsedMilliseconds);Interlocked.Exchange(ref lastEndTicks,DateTime.UtcNow.Ticks);}a.Dispose();}
 }}
 public static string Safe(Exception ex){switch(ex.GetType().Name){case "ApiError":return ex.Message;case "HttpRequestException":return "Нет связи с сервисом";case "TaskCanceledException":case "OperationCanceledException":return "Запрос отменён или истекло время";case "ArgumentException":return "Проверьте выбранный голос и параметры";case "CryptographicException":return "Ошибка защищённого хранилища";default:if((ex is IOException||ex is InvalidOperationException)&&System.Text.RegularExpressions.Regex.IsMatch(ex.Message??"",@"^(Qwen3:|Supertonic:|Лимит облачной|Нет ключа |Yandex: HTTP |Twitch: HTTP |Сначала |Нет соединения|Выбранное устройство|Не удалось открыть выбранное|Устройство вывода|Время входа|Канал Twitch|Client ID не |Защищённое хранилище)"))return ex.Message;return "Ошибка: "+ex.GetType().Name;}}
 public void Dispose(){root.Cancel();Stop(false);signal.Set();NeuralTts.RequestUnload();QwenTts.RequestUnload();if(work.Wait(1500)){signal.Dispose();root.Dispose();}else work.ContinueWith(_=>{signal.Dispose();root.Dispose();},TaskScheduler.Default);}
}
}