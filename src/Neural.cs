using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using SherpaOnnx;

namespace ChatVoice {
 // The only bundled model is the pinned official sherpa Supertonic 3 INT8 pack.
 // No network, external process, Python, user-provided model/code, or billing here.
 public static class NeuralPack {
  public const string Id="Supertonic3-INT8-2026-05-11", Provider="Supertonic";
  public const int SampleRate=44100, Steps=8, DefaultVoice=7;
  static readonly Dictionary<string,string> files=new Dictionary<string,string>{
   {"duration_predictor.int8.onnx","c3eb91414d5ff8a7a239b7fe9e34e7e2bf8a8140d8375ffb14718b1c639325db"},
   {"text_encoder.int8.onnx","c7befd5ea8c3119769e8a6c1486c4edc6a3bc8365c67621c881bbb774b9902ff"},
   {"vector_estimator.int8.onnx","20cd86fa5c6effedfda0e7cffe5b0569ca401c440a0c3a1d72bf39286c0db3fd"},
   {"vocoder.int8.onnx","e923d60f53f95eb1ce235f1dc33ec56d9c057823c96fa6f8acf98f32b0da6152"},
   {"unicode_indexer.bin","8402ca48e5189a8950138580b0fff64db6f072f24ac07cd54ba8b2fbb9883b30"},
   {"profiles/voice.bin","67d5209b0ee8ce6c74105ffbe12fe6a7628aea3b4ba2fcb308a4a67938a93ce8"},
   {"tts.json","42078d3aef1cd43ab43021f3c54f47d2d75ceb4e75f627f118890128b06a0d09"},
   {"cpu.conf","b6e0ebd4e6bc24fc8d27a9c3c12e375c11dd2080509fff1a0bc13c8e208e02ba"}
  };
#if QA
  internal static string TestRoot=null;
#endif
  public static string Root {get{
#if QA
    if(TestRoot!=null)return TestRoot;
#endif
    return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"voices","Supertonic3");
  }}
  public static bool Present(){try{return files.Keys.All(n=>File.Exists(Path.Combine(Root,n)));}catch{return false;}}
  public static string VoiceName(int sid){return "Supertonic-"+Config.Bound(sid,0,9);}
  public static int VoiceId(Config c,string custom){int sid;return !string.IsNullOrEmpty(custom)&&custom.StartsWith("Supertonic-",StringComparison.OrdinalIgnoreCase)&&int.TryParse(custom.Substring(11),out sid)&&sid>=0&&sid<10?sid:Config.Bound(c.NeuralVoice,0,9);}
  static bool BuiltinOverride(string custom){int sid;return !string.IsNullOrEmpty(custom)&&custom.StartsWith("Supertonic-",StringComparison.OrdinalIgnoreCase)&&int.TryParse(custom.Substring(11),out sid)&&sid>=0&&sid<10;}
  internal static string RequestedProfile(Config c,string custom){if(!string.IsNullOrEmpty(custom)&&custom.StartsWith(VoiceCatalog.TokenPrefix,StringComparison.OrdinalIgnoreCase)){var id=VoiceCatalog.DecodeToken(custom);if(id==null)throw new IOException("Supertonic: неверный ID дополнительного голоса.");return id;}return BuiltinOverride(custom)?null:Config.ValidNeuralProfileId(c.NeuralVoiceProfile)?c.NeuralVoiceProfile:null;}
  public static string SelectedVoiceName(Config c){string id=RequestedProfile(c,"");if(id==null)return VoiceName(c.NeuralVoice);var e=VoiceStore.Get(id);return e==null?VoiceCatalog.Token(id):VoiceCatalog.Label(e);}
  public static string VoiceCacheKey(Config c,string custom){string id=RequestedProfile(c,custom);if(id==null)return VoiceName(VoiceId(c,custom));var e=VoiceStore.Get(id);if(e==null)throw new IOException("Supertonic: выбранный дополнительный голос не установлен.");return VoiceCatalog.Token(id)+":"+e.Sha256;}
  internal static int ResolveVoice(Config c,string custom,string[] extras){string id=RequestedProfile(c,custom);if(id==null)return VoiceId(c,custom);int i=Array.IndexOf(extras,id);if(i<0)throw new IOException("Supertonic: выбранный дополнительный голос отсутствует или повреждён. Установите его заново или выберите встроенный.");return 10+i;}
  static readonly Dictionary<string,string> runtimeHashes=new Dictionary<string,string>{{"onnxruntime.dll","7f66f939a881baf4f46a2216496798edf4a1429878b646d12674aa62f27d8a25"},{"sherpa-onnx-c-api.dll","ed3560d8abd22766f97c873c00e51701fa92be2a2b9a20646e21a8cde681fb6a"},{"sherpa-onnx.dll","07d1ecb38c5fd1fe066f6070d3436007b2704167b766d1231bf7f52f6999946b"}};
  static string Fingerprint(IEnumerable<KeyValuePair<string,string>> hashes){return VoiceCatalog.Hash(new UTF8Encoding(false).GetBytes(string.Join("\n",hashes.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value))+"\n"));}
  internal static string ModelVoiceFingerprint(){return Fingerprint(files.Where(p=>p.Key!="profiles/voice.bin"));}
  internal static string RuntimeVoiceFingerprint(){return Fingerprint(runtimeHashes);}

  public static string Language(Config c,string text){if(c.NeuralLanguage=="ru"||c.NeuralLanguage=="en")return c.NeuralLanguage;int ru=0,en=0;foreach(char x in text??""){if(x>='\u0400'&&x<='\u052f')ru++;else if((x>='a'&&x<='z')||(x>='A'&&x<='Z'))en++;}return ru==0&&en>0?"en":"ru";}
  public static string Clean(string text){if(text==null)return "";return Regex.Replace(text,@"[<>]", " ").Trim();}
  // Preserve ordinary messages in one generation. Split only long messages,
  // preferably at a sentence boundary, to bound native allocation/stop delay.
  public static IEnumerable<string> Parts(string text) {
   text=Clean(text);
   while(text.Length>320){int pos=320;for(int i=319;i>=160;i--)if(".!?;".IndexOf(text[i])>=0){pos=i+1;break;}
    if(pos==320){int sp=text.LastIndexOf(' ',319);if(sp>160)pos=sp+1;}
    if(pos<text.Length&&char.IsHighSurrogate(text[pos-1])&&char.IsLowSurrogate(text[pos]))pos--;
    yield return text.Substring(0,pos).Trim();text=text.Substring(pos).TrimStart();
   }
   if(text.Length>0)yield return text;
  }
  static FileStream Pin(string path,string expected,CancellationToken ct){
   ct.ThrowIfCancellationRequested();FileStream f=null;
   try{f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);using(var sha=SHA256.Create()){
    var buffer=new byte[65536];int n;while((n=f.Read(buffer,0,buffer.Length))>0){ct.ThrowIfCancellationRequested();sha.TransformBlock(buffer,0,n,buffer,0);}sha.TransformFinalBlock(new byte[0],0,0);
    if(!string.Equals(BitConverter.ToString(sha.Hash).Replace("-",""),expected,StringComparison.OrdinalIgnoreCase))throw new IOException("Supertonic: файл не прошёл проверку целостности. Восстановите комплект.");
   }return f;}catch{if(f!=null)f.Dispose();throw;}
  }
  internal static List<FileStream> Verify(string dir,CancellationToken ct){
   var pins=new List<FileStream>();try{foreach(var p in files)pins.Add(Pin(Path.Combine(dir,p.Key),p.Value,ct));return pins;}
   catch(OperationCanceledException){foreach(var f in pins)f.Dispose();throw;}
   catch(IOException ex){foreach(var f in pins)f.Dispose();if(ex.Message.StartsWith("Supertonic:"))throw;throw new IOException("Supertonic: комплект голосов отсутствует или недоступен. Полностью распакуйте ZIP.");}
   catch{foreach(var f in pins)f.Dispose();throw new IOException("Supertonic: не удалось проверить комплект голосов.");}
  }
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr LoadLibraryExW(string path,IntPtr unused,uint flags);
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern uint GetShortPathNameW(string path,StringBuilder buf,uint len);
  static bool runtimeReady;static readonly List<FileStream> runtimePins=new List<FileStream>();
  internal static void PrepareRuntime(CancellationToken ct){
   if(runtimeReady||Environment.OSVersion.Platform!=PlatformID.Win32NT)return;
   var dir=AppDomain.CurrentDomain.BaseDirectory;
   var native=new[]{"onnxruntime.dll","sherpa-onnx-c-api.dll"};
   var hashes=native.Select(n=>runtimeHashes[n]).ToArray();
   var holds=new List<FileStream>();try{holds.Add(Pin(Path.Combine(dir,"sherpa-onnx.dll"),runtimeHashes["sherpa-onnx.dll"],ct));for(int i=0;i<native.Length;i++)holds.Add(Pin(Path.Combine(dir,native[i]),hashes[i],ct));
    foreach(var name in native)if(LoadLibraryExW(Path.Combine(dir,name),IntPtr.Zero,0x100|0x1000)==IntPtr.Zero)throw new IOException("Supertonic: библиотека Windows не загрузилась ("+Marshal.GetLastWin32Error()+").");
    runtimePins.AddRange(holds);holds.Clear();runtimeReady=true;
   }catch(OperationCanceledException){throw;}catch(IOException ex){if(ex.Message.StartsWith("Supertonic:"))throw;throw new IOException("Supertonic: библиотеки движка отсутствуют. Распакуйте приложение целиком.");}
   finally{foreach(var f in holds)f.Dispose();}
  }
  // Official .NET wrapper marshals paths as LPStr. Use a short path on Windows
  // if needed; explicitly fail rather than feeding an incorrect encoded path.
  internal static string NativePath(string p){
   if(Environment.OSVersion.Platform!=PlatformID.Win32NT||p.All(ch=>ch<128))return p;
   var b=new StringBuilder(32768);uint n=GetShortPathNameW(p,b,(uint)b.Capacity);string q=b.ToString();
   if(n>0&&n<b.Capacity&&q.All(ch=>ch<128))return q;
   throw new IOException("Supertonic: распакуйте приложение в папку с латинскими буквами (особенность библиотеки пути).");
  }
 }
 public sealed class NeuralPcm {public byte[] Bytes;public int Rate;public long GenerationMs;}
 public static class NeuralTts {
  static readonly object gate=new object();
  static object model;static List<FileStream> pins;static VoiceBundle voiceBundle;static int threads,releaseRequested;
  static volatile string status="Не загружена";
#if QA
  internal static int TestLoads;
  internal static int TestSpeakers{get{lock(gate)return model==null?0:((OfflineTts)model).NumSpeakers;}}
#endif
  public static string Status{get{return status;}}
  public static bool Loaded{get{return status=="Готова (модель в памяти)"||status=="Синтезирует";}}
  static void DropUnderLock(){
   var old=model;model=null;threads=0;if(old!=null)DisposeModel(old);
   if(voiceBundle!=null){voiceBundle.Dispose();voiceBundle=null;}
   if(pins!=null){foreach(var f in pins)f.Dispose();pins=null;}
   status="Не загружена";
  }
  [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] static void DisposeModel(object m){((OfflineTts)m).Dispose();}
  public static void RequestUnload(){
   Interlocked.Exchange(ref releaseRequested,1);if(!Monitor.TryEnter(gate))return;
   try{DropUnderLock();Interlocked.Exchange(ref releaseRequested,0);}finally{Monitor.Exit(gate);}
  }



  internal static Task UnloadAndWait(CancellationToken ct){return Task.Run(()=>{ct.ThrowIfCancellationRequested();lock(gate){ct.ThrowIfCancellationRequested();DropUnderLock();Interlocked.Exchange(ref releaseRequested,0);}},ct);}
  static void Load(int requested,CancellationToken ct){
   long revision=VoiceStore.Revision;
   if(model!=null&&threads==requested&&voiceBundle!=null&&voiceBundle.Revision==revision)return;
   DropUnderLock();status="Проверяет и загружает";
   try{
    NeuralPack.PrepareRuntime(ct);string dir=NeuralPack.Root;pins=NeuralPack.Verify(dir,ct);
    Func<string,string> p=n=>NeuralPack.NativePath(Path.Combine(dir,n));
    var cfg=new OfflineTtsConfig();
    cfg.Model.Supertonic.DurationPredictor=p("duration_predictor.int8.onnx");
    cfg.Model.Supertonic.TextEncoder=p("text_encoder.int8.onnx");
    cfg.Model.Supertonic.VectorEstimator=p("vector_estimator.int8.onnx");
    cfg.Model.Supertonic.Vocoder=p("vocoder.int8.onnx");
    cfg.Model.Supertonic.TtsJson=p("tts.json");
    cfg.Model.Supertonic.UnicodeIndexer=p("unicode_indexer.bin");
    string stockPath=Path.GetFullPath(Path.Combine(dir,"profiles","voice.bin"));
    var stockPin=pins.Single(f=>string.Equals(Path.GetFullPath(f.Name),stockPath,StringComparison.OrdinalIgnoreCase));
    try{voiceBundle=VoiceStore.Build(stockPin,ct);cfg.Model.Supertonic.VoiceStyle=voiceBundle.Path==null?p("profiles/voice.bin"):NeuralPack.NativePath(voiceBundle.Path);}
    catch(OperationCanceledException){throw;}catch(Exception){if(voiceBundle!=null)voiceBundle.Dispose();voiceBundle=new VoiceBundle{Revision=revision};cfg.Model.Supertonic.VoiceStyle=p("profiles/voice.bin");}

    cfg.Model.NumThreads=requested;cfg.Model.Debug=0;cfg.Model.Provider="cpu:"+p("cpu.conf");ct.ThrowIfCancellationRequested();
    OfflineTts instance;
    try{instance=CreateChecked(cfg,10+voiceBundle.Ids.Length);}
    catch{if(voiceBundle.Ids.Length==0)throw;ct.ThrowIfCancellationRequested();voiceBundle.Dispose();voiceBundle=new VoiceBundle{Revision=revision};cfg.Model.Supertonic.VoiceStyle=p("profiles/voice.bin");instance=CreateChecked(cfg,10);}
    model=instance;
#if QA
    TestLoads++;
#endif
    ct.ThrowIfCancellationRequested();threads=requested;status="Готова (модель в памяти)";
   }catch{DropUnderLock();throw;}
  }
  static OfflineTts CreateChecked(OfflineTtsConfig cfg,int speakers){var instance=new OfflineTts(cfg);try{if(instance.SampleRate!=NeuralPack.SampleRate||instance.NumSpeakers!=speakers)throw new IOException("Supertonic: несовместимый голосовой комплект.");return instance;}catch{instance.Dispose();throw;}}
  public static Task<NeuralPcm> Generate(Config c,string voice,string text,CancellationToken ct){
   if(!c.NeuralTermsAccepted)throw new InvalidOperationException("Supertonic: сначала примите условия использования на странице «Голоса».");
   return Task.Factory.StartNew(()=>{lock(gate){NeuralPack.PrepareRuntime(ct);}return GenerateSync(c,voice,text,ct);},ct,TaskCreationOptions.LongRunning,TaskScheduler.Default);
  }
  [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] static NeuralPcm GenerateSync(Config c,string voice,string text,CancellationToken ct){
   try{Thread.CurrentThread.Priority=ThreadPriority.BelowNormal;}catch{}
   lock(gate){

    try{ct.ThrowIfCancellationRequested();if(Interlocked.Exchange(ref releaseRequested,0)!=0)DropUnderLock();
     Load(Config.Bound(c.NeuralThreads,1,4),ct);ct.ThrowIfCancellationRequested();
     status="Синтезирует";var sw=System.Diagnostics.Stopwatch.StartNew();
     var cfg=new OfflineTtsGenerationConfig{Sid=NeuralPack.ResolveVoice(c,voice,voiceBundle.Ids),NumSteps=NeuralPack.Steps,Speed=Config.Bound(c.Speed,50,175)/100.0f,Extra=new System.Collections.Hashtable{{"lang",NeuralPack.Language(c,text)}}};
     OfflineTtsGeneratedAudio a=null;try{
      // The callback is only used to request cancellation; output is taken from
      // the original GeneratedAudio, preserving all samples and pauses.
      a=((OfflineTts)model).GenerateWithConfig(text,cfg,(ptr,n,progress,arg)=>ct.IsCancellationRequested?0:1);
      ct.ThrowIfCancellationRequested();
      if(a==null||a.SampleRate!=NeuralPack.SampleRate||a.NumSamples<=0||a.NumSamples>8*1024*1024)throw new IOException("Supertonic: модель вернула пустой или слишком большой звук.");
      sw.Stop();var floats=a.Samples;var bytes=new byte[floats.Length*2];
      for(int i=0;i<floats.Length;i++){if((i&8191)==0)ct.ThrowIfCancellationRequested();float x=floats[i];if(float.IsNaN(x)||float.IsInfinity(x))x=0;
       int s=(int)Math.Round(Math.Max(-1f,Math.Min(1f,x))*32767);bytes[i*2]=(byte)s;bytes[i*2+1]=(byte)(s>>8);}
      return new NeuralPcm{Bytes=bytes,Rate=a.SampleRate,GenerationMs=sw.ElapsedMilliseconds};
     }finally{if(a!=null)a.Dispose();}
    }catch(OperationCanceledException){throw;}catch(IOException){DropUnderLock();throw;}catch(Exception ex){DropUnderLock();throw new IOException("Supertonic: движок недоступен ("+ex.GetType().Name+").");}
    finally{if(Interlocked.Exchange(ref releaseRequested,0)!=0)DropUnderLock();else if(model!=null){status="Готова (модель в памяти)";}else status="Не загружена";}
   }
  }
 }
}

