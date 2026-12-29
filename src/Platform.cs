using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;
using System.Speech.Synthesis;
using System.Speech.AudioFormat;
using System.Xml;
using System.Globalization;
using Microsoft.Win32;

namespace ChatVoice {
public static class Paths {
 public static string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ChatVoiceStudio");
 public static string FileOf(string n){return Path.Combine(Root,n);}
 public static void Log(string safe){try{lock(typeof(Paths)){Directory.CreateDirectory(Root);var p=FileOf("diagnostics.log");if(File.Exists(p)&&new FileInfo(p).Length>=131072){var old=p+".1";if(File.Exists(old))File.Delete(old);File.Move(p,old);}File.AppendAllText(p,DateTimeOffset.Now.ToString("o")+" "+safe+Environment.NewLine);}}catch{}}
}
public static class Vault {
 static readonly object gate=new object(); static string path{get{return Paths.FileOf("vault.dat");}}
 public static string Get(string k){lock(gate){var all=Load();string v;return all.TryGetValue(k,out v)?v:"";}}
 static Dictionary<string,string> Load(){if(!File.Exists(path))return new Dictionary<string,string>();try{return J.Read<Dictionary<string,string>>(Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(File.ReadAllText(path)),null,DataProtectionScope.CurrentUser)));}catch{throw new InvalidDataException("Защищённое хранилище не читается. Повторите настройку.");}}
 public static void Set(string k,string v){Put(new Dictionary<string,string>{{k,v}});}
 public static void Put(Dictionary<string,string> x){lock(gate){var all=Load();foreach(var kv in x)if(string.IsNullOrEmpty(kv.Value))all.Remove(kv.Key);else all[kv.Key]=kv.Value;
 J.Atomic(path,Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(J.Write(all)),null,DataProtectionScope.CurrentUser)));if(File.Exists(path+".bak"))File.Delete(path+".bak");}}
}
public static class Sys {
 public static void Autostart(bool yes){using(var k=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")){if(yes)k.SetValue("ChatVoiceStudio","\""+System.Windows.Forms.Application.ExecutablePath+"\" --tray");else k.DeleteValue("ChatVoiceStudio",false);}}
 public static bool Auto(){using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))return k!=null&&k.GetValue("ChatVoiceStudio")!=null;}
 public static string[] Voices(){using(var s=new SpeechSynthesizer())return s.GetInstalledVoices().Where(x=>x.Enabled).Select(x=>x.VoiceInfo.Name).ToArray();}
}
public class AudioFailure:IOException {public AudioFailure(string msg):base(msg){}}
public static class Wave {
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Caps{public ushort mid,pid;public uint version;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string name;public uint formats;public ushort channels,reserved;public uint support;}
 [StructLayout(LayoutKind.Sequential,Pack=2)]struct Format{public ushort tag,channels;public uint samples,bytes;public ushort align,bits,extra;}
 [StructLayout(LayoutKind.Sequential)]struct Header{public IntPtr data;public uint bytes,recorded;public UIntPtr user;public uint flags,loops;public IntPtr next;public UIntPtr reserved;}
 [DllImport("winmm.dll")]static extern uint waveOutGetNumDevs();
 [DllImport("winmm.dll",CharSet=CharSet.Unicode)]static extern int waveOutGetDevCapsW(UIntPtr id,out Caps caps,uint size);
 [DllImport("winmm.dll")]static extern int waveOutOpen(out IntPtr h,uint device,ref Format fmt,IntPtr evt,IntPtr instance,uint flags);
 [DllImport("winmm.dll")]static extern int waveOutPrepareHeader(IntPtr h,IntPtr head,uint size);
 [DllImport("winmm.dll")]static extern int waveOutUnprepareHeader(IntPtr h,IntPtr head,uint size);
 [DllImport("winmm.dll")]static extern int waveOutWrite(IntPtr h,IntPtr head,uint size);
 [DllImport("winmm.dll")]static extern int waveOutPause(IntPtr h);
 [DllImport("winmm.dll")]static extern int waveOutRestart(IntPtr h);
 [DllImport("winmm.dll")]static extern int waveOutReset(IntPtr h);
 [DllImport("winmm.dll")]static extern int waveOutClose(IntPtr h);
 static volatile bool recovering; public static void CheckDevice(string dev){if(recovering)throw new AudioFailure("Устройство вывода восстанавливается");Id(dev);}
 public static string[] Devices(){var d=new List<string>();uint n=waveOutGetNumDevs();for(uint i=0;i<n;i++){Caps c;if(waveOutGetDevCapsW(new UIntPtr(i),out c,(uint)Marshal.SizeOf(typeof(Caps)))==0)d.Add(i.ToString()+": "+c.name);}return d.ToArray();}
 static uint Id(string dev){if(string.IsNullOrWhiteSpace(dev))return uint.MaxValue;uint id;var exact=Devices().FirstOrDefault(x=>x==dev);if(exact==null){string name=dev.Substring(Math.Max(0,dev.IndexOf(':')+1)).Trim();exact=Devices().FirstOrDefault(x=>x.Substring(x.IndexOf(':')+1).Trim()==name);}if(exact==null||!uint.TryParse(exact.Split(':')[0],out id))throw new AudioFailure("Выбранное устройство недоступно");return id;}
 sealed class Block:IDisposable{public IntPtr P,H;public bool Prepared;public Block(){P=Marshal.AllocHGlobal(4096);H=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Header)));}public void Dispose(){Marshal.FreeHGlobal(H);Marshal.FreeHGlobal(P);}}
 public static Task<long> Play(Stream src,string dev,Func<int> gain,CancellationToken ct,Action first,Func<bool> paused){return PlayRate(src,dev,gain,ct,first,paused,24000);}
 public static async Task<long> PlayRate(Stream src,string dev,Func<int> gain,CancellationToken ct,Action first,Func<bool> paused,int rate){
 if(recovering)throw new AudioFailure("Устройство вывода восстанавливается");uint hs=(uint)Marshal.SizeOf(typeof(Header));if(rate!=24000&&rate!=44100)throw new AudioFailure("Недопустимая частота звука");Format fmt=new Format{tag=1,channels=1,samples=(uint)rate,bytes=(uint)(rate*2),align=2,bits=16};IntPtr h;using(var ev=new AutoResetEvent(false)){
 int r=waveOutOpen(out h,Id(dev),ref fmt,ev.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,0x50000);if(r!=0)throw new AudioFailure("Не удалось открыть выбранное устройство вывода");var blocks=new[]{new Block(),new Block(),new Block()};var queue=new Queue<Block>();byte[] chunk=new byte[4096];int odd=-1;long total=0;
 try{using(ct.Register(()=>waveOutReset(h))){foreach(var b in blocks)queue.Enqueue(b);int submitted=0;bool end=false;
 while(!end){ct.ThrowIfCancellationRequested();await Hold(h,paused,ct).ConfigureAwait(false);var b=queue.Dequeue();if(b.Prepared){await WaitDone(b,ev,ct,h,paused).ConfigureAwait(false);if(waveOutUnprepareHeader(h,b.H,hs)!=0)throw new AudioFailure("Ошибка устройства");b.Prepared=false;}
 int at=odd<0?0:1;if(at!=0)chunk[0]=(byte)odd;odd=-1;
 int n=await src.ReadAsync(chunk,at,chunk.Length-at,ct).ConfigureAwait(false);if(n==0){if(at!=0)throw new InvalidDataException("Неполный PCM-сэмпл");end=true;break;}n+=at;if(n%2!=0){odd=chunk[--n];}if(n==0){queue.Enqueue(b);continue;}
 int vol=Config.Bound(gain(),0,100);for(int i=0;i<n;i+=2){int sample=(short)(chunk[i]|(chunk[i+1]<<8));sample=sample*vol/100;chunk[i]=(byte)sample;chunk[i+1]=(byte)(sample>>8);}
 Marshal.Copy(chunk,0,b.P,n);Marshal.StructureToPtr(new Header{data=b.P,bytes=(uint)n},b.H,false);
 if(waveOutPrepareHeader(h,b.H,hs)!=0)throw new AudioFailure("Ошибка буфера");b.Prepared=true;if(waveOutWrite(h,b.H,hs)!=0)throw new AudioFailure("Ошибка звука");if(submitted++==0&&first!=null)first();total+=n;if(total>16*1024*1024)throw new IOException("Слишком большой аудиоответ");queue.Enqueue(b);}
 foreach(var b in blocks)if(b.Prepared)await WaitDone(b,ev,ct,h,paused).ConfigureAwait(false);return total;}
 }finally{Release(h,blocks,hs,ev);}}}
 static void Release(IntPtr h,Block[] blocks,uint hs,AutoResetEvent ev){waveOutReset(h);if(TryRelease(h,blocks,hs))return;
 recovering=true;bool pin=false;ev.SafeWaitHandle.DangerousAddRef(ref pin);var handle=ev.SafeWaitHandle;Task.Run(()=>{try{while(true){Thread.Sleep(250);waveOutReset(h);if(TryRelease(h,blocks,hs))break;}}finally{if(pin)handle.DangerousRelease();recovering=false;}});}
 static bool TryRelease(IntPtr h,Block[] blocks,uint hs){bool busy=false;foreach(var b in blocks){if(!b.Prepared)continue;int err=waveOutUnprepareHeader(h,b.H,hs);if(err==0)b.Prepared=false;else busy=true;}if(busy||waveOutClose(h)!=0)return false;foreach(var b in blocks)b.Dispose();return true;}
 static async Task Hold(IntPtr h,Func<bool> paused,CancellationToken ct){if(paused==null||!paused())return;waveOutPause(h);try{while(paused())await Task.Delay(20,ct).ConfigureAwait(false);}finally{waveOutRestart(h);}}
 static async Task WaitDone(Block b,AutoResetEvent ev,CancellationToken ct,IntPtr h,Func<bool> paused){var deadline=DateTime.UtcNow.AddSeconds(3);while((((Header)Marshal.PtrToStructure(b.H,typeof(Header))).flags&1)==0){ct.ThrowIfCancellationRequested();if(paused!=null&&paused()){await Hold(h,paused,ct).ConfigureAwait(false);deadline=DateTime.UtcNow.AddSeconds(3);}if(DateTime.UtcNow>deadline)throw new AudioFailure("Устройство вывода перестало отвечать");await Task.Delay(6,ct).ConfigureAwait(false);}}
}
public static class Speech {
 public delegate Task<long> Sink(Stream src,string dev,Func<int> gain,CancellationToken ct,Action first,Func<bool> paused);static Sink sink=Wave.Play;public delegate Task<long> RateSink(Stream src,string dev,Func<int> gain,CancellationToken ct,Action first,Func<bool> paused,int rate);static RateSink neuralSink=Wave.PlayRate;static Action<string> checkDevice=Wave.CheckDevice;static Func<string,string> getSecret=Vault.Get;
#if QA
 internal static void TestTransport(HttpClient h,Sink dst,Action<string> device,Func<string,string> secret){client=h;sink=dst;checkDevice=device;getSecret=secret;}
 internal static void TestNeuralSink(RateSink dst){neuralSink=dst;}
#endif
 static async Task Local(Config c,Msg m,string text,Func<int> gain,CancellationToken ct,Action first,Func<bool> paused){using(var synth=new SpeechSynthesizer())using(var pcm=new MemoryStream()){
 string choice=string.IsNullOrWhiteSpace(m.Voice)?c.SystemVoice:m.Voice;if(!string.IsNullOrWhiteSpace(choice))synth.SelectVoice(choice);
 synth.Rate=Config.Bound((int)Math.Round((c.Speed-100)/10.0),-10,10);synth.SetOutputToAudioStream(pcm,new SpeechAudioFormatInfo(24000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
 var done=new TaskCompletionSource<bool>();synth.SpeakCompleted+=(o,e)=>{if(e.Cancelled)done.TrySetCanceled();else if(e.Error!=null)done.TrySetException(e.Error);else done.TrySetResult(true);};
 synth.SpeakAsync(text);using(ct.Register(()=>{try{synth.SpeakAsyncCancelAll();}catch{}}))await done.Task.ConfigureAwait(false);ct.ThrowIfCancellationRequested();pcm.Position=0;await sink(pcm,c.Device,gain,ct,first,paused).ConfigureAwait(false);return;}}
 static async Task PlayNeural(Config c,Msg m,string text,Func<int> gain,CancellationToken ct,Action first,Func<bool> paused,Func<Config> current){
 if(!c.NeuralTermsAccepted)throw new InvalidOperationException("Supertonic: сначала примите условия использования на странице «Голоса».");
 checkDevice(c.Device);bool spoken=false;foreach(var part in NeuralPack.Parts(text)){
  ct.ThrowIfCancellationRequested();var policy=current();if(!policy.Enabled||!policy.NeuralTermsAccepted||(policy.Provider!="Supertonic"&&policy.Backup!="Supertonic"))throw new OperationCanceledException("Local voice disabled");
  while(paused!=null&&paused())await Task.Delay(20,ct).ConfigureAwait(false);
  long gen=MemoryAudio.Generation;string key=J.Write(new object[]{"Supertonic",NeuralPack.Id,NeuralPack.Steps,NeuralPack.VoiceId(c,m.Voice),NeuralPack.Language(c,part),c.Speed,part});
  byte[] pcm=null;if(c.Cache)pcm=MemoryAudio.Get(key);
  if(pcm==null){var result=await NeuralTts.Generate(c,m.Voice,part,ct).ConfigureAwait(false);pcm=result.Bytes;if(result.Rate!=NeuralPack.SampleRate)throw new IOException("Supertonic: несовместимый формат аудио.");if(current().Cache)MemoryAudio.Set(key,pcm,c.CacheMiB,c.CacheMin,gen);}
  policy=current();ct.ThrowIfCancellationRequested();if(!policy.Enabled||!policy.NeuralTermsAccepted||(policy.Provider!="Supertonic"&&policy.Backup!="Supertonic"))throw new OperationCanceledException("Local voice disabled");
  using(var src=new MemoryStream(pcm,false)){long count=await neuralSink(src,c.Device,gain,ct,spoken?null:first,paused,NeuralPack.SampleRate).ConfigureAwait(false);if(count==0)throw new IOException("Supertonic: пустой звук.");}spoken=true;
 }if(!spoken)throw new IOException("Supertonic: пустой текст.");
 }
 static HttpClient client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(25),MaxResponseContentBufferSize=4*1024*1024};
 static readonly object catalogGate=new object();static Dictionary<string,string[]> styles=new Dictionary<string,string[]>();static Dictionary<string,string> labels=new Dictionary<string,string>();
 public static string[] AzureNames(){lock(catalogGate)return styles.Keys.ToArray();}
 public static string[] Styles(string id){lock(catalogGate){string[] ss;return styles.TryGetValue(id??"",out ss)?ss:new string[0];}}
 public static string VoiceLabel(string id){lock(catalogGate){string lab;return labels.TryGetValue(id??"",out lab)?lab:"Для характеристик и стилей нажмите «Обновить список из Azure».";}}
 public static string[] YStyles(string name){switch(name){case "marina":return new[]{"neutral","whisper","friendly"};case "jane":return new[]{"neutral","good","evil"};case "omazh":return new[]{"neutral","evil"};case "ermil":case "zahar":return new[]{"neutral","good"};default:return new string[0];}}
 public static string Region(Config c){string v=(c.AzureRegion??"").Trim().ToLowerInvariant();if(v.Length>30||!System.Text.RegularExpressions.Regex.IsMatch(v,@"^[a-z][a-z0-9]{1,28}$"))throw new InvalidOperationException("Некорректный регион Azure");return v;}
 public static string SSML(string voice,string style,int speed,string text,int degree=100){var s=new StringBuilder();using(var w=XmlWriter.Create(s,new XmlWriterSettings{OmitXmlDeclaration=true})){string ns="http://www.w3.org/2001/10/synthesis";w.WriteStartElement("speak",ns);w.WriteAttributeString("version","1.0");var locale=System.Text.RegularExpressions.Regex.Match(voice??"",@"^[a-z]{2,3}-[A-Z]{2}");w.WriteAttributeString("xml","lang",null,locale.Success?locale.Value:"ru-RU");w.WriteStartElement("voice",ns);w.WriteAttributeString("name",voice);bool st=!string.IsNullOrWhiteSpace(style);if(st){w.WriteStartElement("mstts","express-as","http://www.w3.org/2001/mstts");w.WriteAttributeString("style",style);w.WriteAttributeString("styledegree",(Config.Bound(degree,1,200)/100.0).ToString("0.00",CultureInfo.InvariantCulture));}w.WriteStartElement("prosody",ns);w.WriteAttributeString("rate",(speed-100).ToString("+0;-0;0",CultureInfo.InvariantCulture)+"%");w.WriteString(text);w.WriteEndElement();if(st)w.WriteEndElement();w.WriteEndElement();w.WriteEndElement();}return s.ToString();}
 public static async Task<string[]> ListAzure(Config c,CancellationToken ct){string key=Vault.Get("Azure");if(key=="")throw new InvalidOperationException("Сначала укажите ключ Azure");using(var rq=new HttpRequestMessage(HttpMethod.Get,"https://"+Region(c)+".tts.speech.microsoft.com/cognitiveservices/voices/list")){rq.Headers.Add("Ocp-Apim-Subscription-Key",key);using(var rs=await client.SendAsync(rq,ct).ConfigureAwait(false)){if(!rs.IsSuccessStatusCode)throw new IOException("Azure: HTTP "+(int)rs.StatusCode);var raw=await rs.Content.ReadAsStringAsync().ConfigureAwait(false);var items=J.Arr(J.Read<object>(raw)).Where(v=>J.S(v,"Locale").StartsWith("ru-")||J.S(v,"Locale").StartsWith("en-")).Take(2000).ToArray();lock(catalogGate){styles.Clear();labels.Clear();foreach(var v in items){var n=J.S(v,"ShortName");styles[n]=J.Arr(J.Get(v,"StyleList")).Select(Convert.ToString).ToArray();labels[n]=J.S(v,"Locale")+" · "+(J.S(v,"Gender")=="Female"?"женский":"мужской")+" · "+J.S(v,"DisplayName");}return styles.Keys.OrderBy(n=>n).ToArray();}}}}
 public static async Task Speak(string provider,Config c,Msg m,string text,Ledger ledger,Func<int> gain,Action first,CancellationToken ct,Func<bool> paused,Func<Config> current){
 ct.ThrowIfCancellationRequested();if(provider=="Windows"){await Local(c,m,text,gain,ct,first,paused).ConfigureAwait(false);return;}if(provider=="Supertonic"){await PlayNeural(c,m,text,gain,ct,first,paused,current).ConfigureAwait(false);return;}
 long generation=MemoryAudio.Generation;string cacheKey=J.Write(new object[]{provider,c.AzureRegion,c.AzureVoice,c.AzureStyle,c.StyleDegree,c.YandexVoice,c.YandexLang,c.YandexEmotion,m.Voice,c.Speed,text});byte[] hit;if(c.Cache&&(hit=MemoryAudio.Get(cacheKey))!=null){using(var buffered=new MemoryStream(hit,false))await sink(buffered,c.Device,gain,ct,first,paused).ConfigureAwait(false);return;}
 string k=getSecret(provider);if(string.IsNullOrWhiteSpace(k))throw new InvalidOperationException("Нет ключа "+provider);
 using(var rq=new HttpRequestMessage(HttpMethod.Post,provider=="Azure"?"https://"+Region(c)+".tts.speech.microsoft.com/cognitiveservices/v1":"https://tts.api.cloud.yandex.net/speech/v1/tts:synthesize")){
 string counted=text;if(provider=="Azure"){rq.Headers.Add("Ocp-Apim-Subscription-Key",k);rq.Headers.Add("X-Microsoft-OutputFormat","raw-24khz-16bit-mono-pcm");rq.Headers.Add("User-Agent","ChatVoiceStudio/1.0");string s=SSML(string.IsNullOrEmpty(m.Voice)?c.AzureVoice:m.Voice,c.AzureStyle,c.Speed,text,c.StyleDegree);
 // Reserve the entire SSML envelope, intentionally conservative; local limits are not a provider invoice.
 counted=s;rq.Content=new StringContent(s,Encoding.UTF8,"application/ssml+xml");}
 else if(provider=="Yandex"){rq.Headers.Add("Authorization","Api-Key "+k);var body=new Dictionary<string,string>{{"text",text},{"lang",c.YandexLang},{"voice",string.IsNullOrEmpty(m.Voice)?c.YandexVoice:m.Voice},{"speed",(c.Speed/100.0).ToString("0.00",CultureInfo.InvariantCulture)},{"format","lpcm"},{"sampleRateHertz","24000"}};var yvoice=body["voice"];if(yvoice=="john")body["lang"]="en-US";else if(new[]{"marina","jane","filipp","zahar","ermil","omazh"}.Contains(yvoice))body["lang"]="ru-RU";if(YStyles(yvoice).Contains(c.YandexEmotion))body.Add("emotion",c.YandexEmotion);rq.Content=new FormUrlEncodedContent(body);}else throw new InvalidOperationException("Неизвестный провайдер");
 checkDevice(c.Device);var policy=current();ct.ThrowIfCancellationRequested();if(!policy.Enabled||(policy.Provider!=provider&&policy.Backup!=provider))throw new InvalidOperationException("Провайдер отключён до отправки");ledger.Reserve(policy,provider,counted.Length,DateTime.UtcNow);ct.ThrowIfCancellationRequested();using(var timed=CancellationTokenSource.CreateLinkedTokenSource(ct)){timed.CancelAfter(TimeSpan.FromSeconds(50));using(var rs=await client.SendAsync(rq,HttpCompletionOption.ResponseHeadersRead,timed.Token).ConfigureAwait(false)){timed.CancelAfter(Timeout.Infinite);if(!rs.IsSuccessStatusCode)throw new IOException(provider+": HTTP "+(int)rs.StatusCode);if(rs.Content.Headers.ContentLength>16*1024*1024)throw new IOException("Слишком большой ответ");using(var s=await rs.Content.ReadAsStreamAsync().ConfigureAwait(false))using(timed.Token.Register(()=>s.Dispose())){using(var sample=new Tee(s,c.Cache)){var count=await sink(sample,c.Device,gain,timed.Token,first,paused).ConfigureAwait(false);if(count==0)throw new IOException("Провайдер вернул пустой звук");if(current().Cache&&sample.Valid)MemoryAudio.Set(cacheKey,sample.Buffer.ToArray(),c.CacheMiB,c.CacheMin,generation);}}}}}
 }
}
}