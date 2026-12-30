// Evaluation-only native ABI; not a production entry point.
// Source: KoljaB/qwentts.cpp commit 965170af9a12ab3e4d33b115af2cb582771e31f5
// ABI v5; MIT. Actual DLLs must be provenance-verified before any call.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
namespace ChatVoice {
 internal sealed class QwenFrameCapException:IOException {internal QwenFrameCapException():base("Qwen3: фраза достигла предела генерации без подтвержденного окончания.") {}}
 internal sealed class QwenNativeAbi:IDisposable {
  internal const string Revision="965170a";
  [StructLayout(LayoutKind.Sequential)] internal struct Init {
   public int Abi;public IntPtr Talker,Codec;public byte FlashAttention,ClampFp16;public int MaxBatch;public float CodecChunkSec;
  }
  [StructLayout(LayoutKind.Sequential)] internal struct Params {
   public int Abi;public IntPtr Text,Lang,Instruct,Speaker,RefAudio;public int RefSamples;public IntPtr RefText;
   public long Seed;public int MaxNewTokens;public byte DoSample;public float Temperature;public int TopK;public float TopP,Repetition;
   public byte SubDoSample;public float SubTemperature;public int SubTopK;public float SubTopP;
   public IntPtr DumpDir,Cancel,CancelData,OnChunk,ChunkData,RefSpeaker;public int RefDim;public IntPtr RefCodes;public int RefT;public IntPtr OnsetIds;public int OnsetCount,OnsetFrames;
  }
  [StructLayout(LayoutKind.Sequential)] internal struct VoiceRef {public IntPtr Embedding;public int Dim;public IntPtr Codes;public int Frames,Codebooks;}
  [StructLayout(LayoutKind.Sequential)] internal struct Audio {public IntPtr Samples;public int Count,Rate,Channels;}
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr VersionFn();
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int CpuOnlyFn();
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void LogFn(int level,IntPtr msg,IntPtr user);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void LogSetFn(LogFn callback,IntPtr user);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void InitDefaultFn(ref Init p);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr InitFn(ref Init p);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void FreeFn(IntPtr context);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int BooksFn(IntPtr context);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void ParamsDefaultFn(ref Params p);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int SynthesizeFn(IntPtr context,ref Params p,ref Audio audio);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void AudioFreeFn(ref Audio audio);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int ReferenceFn(IntPtr context,IntPtr pcm,int n,ref VoiceRef profile);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void ReferenceFreeFn(ref VoiceRef profile);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int CacheFn(IntPtr context,int count);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int CacheStatsFn(IntPtr context,out ulong hits,out ulong misses);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return:MarshalAs(UnmanagedType.I1)] internal delegate bool CancelFn(IntPtr user);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return:MarshalAs(UnmanagedType.I1)] internal delegate bool ChunkFn(IntPtr samples,int n,IntPtr user);
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr LoadLibraryExW(string path,IntPtr file,uint flags);
  [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true,SetLastError=true)]static extern IntPtr GetProcAddress(IntPtr module,string symbol);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetDefaultDllDirectories(uint flags);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool FreeLibrary(IntPtr module);
  [DllImport("kernel32.dll")]static extern IntPtr GetCurrentProcess();
  [DllImport("advapi32.dll",SetLastError=true)]static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
  [DllImport("advapi32.dll",SetLastError=true)]static extern bool GetTokenInformation(IntPtr token,int info,IntPtr value,uint capacity,out uint needed);
  [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr value);
  IntPtr module,context;LogFn log;LogSetFn logSet;FreeFn free;ParamsDefaultFn defaultParams;SynthesizeFn synth;AudioFreeFn freeAudio;ReferenceFn extract;ReferenceFreeFn freeRef;CacheStatsFn stats;CacheFn cache;
  bool sawCuda,wrongBackend;int disposed;
  static string Ascii(IntPtr p){return p==IntPtr.Zero?"":Marshal.PtrToStringAnsi(p);}
  static void Require(bool ok,string err){if(!ok)throw new IOException(err);}
  internal static void RequireContained(){
   IntPtr token=IntPtr.Zero,buf=Marshal.AllocHGlobal(4);
   try{uint size;Require(OpenProcessToken(GetCurrentProcess(),8,out token),"Cannot read process token.");
    Require(GetTokenInformation(token,29,buf,4,out size)&&Marshal.ReadInt32(buf)==1,"Refusing native inference outside AppContainer.");
    GetTokenInformation(token,30,IntPtr.Zero,0,out size);Require(size>=4&&size<=65536,"Invalid capabilities info.");
    Marshal.FreeHGlobal(buf);buf=IntPtr.Zero;buf=Marshal.AllocHGlobal((int)size);
    Require(GetTokenInformation(token,30,buf,size,out size)&&Marshal.ReadInt32(buf)==0,"Refusing native inference with capabilities.");
   }finally{if(buf!=IntPtr.Zero)Marshal.FreeHGlobal(buf);if(token!=IntPtr.Zero)CloseHandle(token);}
  }
  T Bind<T>(string symbol) where T:class {IntPtr p=GetProcAddress(module,symbol);Require(p!=IntPtr.Zero,"Required native export missing: "+symbol);return Marshal.GetDelegateForFunctionPointer(p,typeof(T)) as T;}
  static IntPtr Utf8(string s){if(s==null)return IntPtr.Zero;if(s.IndexOf('\0')>=0)throw new ArgumentException("NUL in string");byte[] b=new UTF8Encoding(false,true).GetBytes(s+"\0");var p=Marshal.AllocHGlobal(b.Length);Marshal.Copy(b,0,p,b.Length);return p;}
  static void Release(IntPtr p){if(p!=IntPtr.Zero)Marshal.FreeHGlobal(p);}
  static void Layout(Type type,int size,params object[] offsets){Require(Marshal.SizeOf(type)==size,"ABI size "+type.Name);for(int i=0;i<offsets.Length;i+=2)Require(Marshal.OffsetOf(type,(string)offsets[i]).ToInt32()==(int)offsets[i+1],"ABI offset "+type.Name+"."+offsets[i]);}
  internal static void CheckLayout(){
   Require(IntPtr.Size==8&&BitConverter.IsLittleEndian,"Native benchmark needs x64 little-endian.");
   Layout(typeof(Init),40,"Abi",0,"Talker",8,"Codec",16,"FlashAttention",24,"ClampFp16",25,"MaxBatch",28,"CodecChunkSec",32);
   Layout(typeof(Params),200,"Text",8,"Lang",16,"RefAudio",40,"RefSamples",48,"RefText",56,"Seed",64,"MaxNewTokens",72,"DoSample",76,"Temperature",80,"SubDoSample",96,"SubTemperature",100,"DumpDir",112,"Cancel",120,"OnChunk",136,"RefSpeaker",152,"RefDim",160,"RefCodes",168,"RefT",176,"OnsetIds",184,"OnsetCount",192,"OnsetFrames",196);
   Layout(typeof(VoiceRef),32,"Embedding",0,"Dim",8,"Codes",16,"Frames",24,"Codebooks",28);
   Layout(typeof(Audio),24,"Samples",0,"Count",8,"Rate",12,"Channels",16);
  }
  QwenNativeAbi(){}
  // Caller must verify manifest + all files and launch this in the dedicated zero-capability child.
  internal static QwenNativeAbi OpenVerified(string bin,string modelDirectory,string quant){
   Require(quant=="Q8_0"||quant=="Q4_K_M","Unknown quantization.");
   RequireContained();CheckLayout();Require(Environment.GetEnvironmentVariable("GGML_BACKEND")=="CUDA0"&&Environment.GetEnvironmentVariable("QWENTTS_CPU_THREADS")=="2","Missing forced GPU/CPU thread cap.");
   bin=Path.GetFullPath(bin);modelDirectory=Path.GetFullPath(modelDirectory);
   var p=new QwenNativeAbi();IntPtr a=IntPtr.Zero,b=IntPtr.Zero;
   try{
    // Restrict dependent DLL lookup to the verified worker directory/System32. No CWD or external PATH fallback.
    Require(SetDefaultDllDirectories(0x00000200|0x00000800),"Cannot restrict DLL lookup.");
    p.module=LoadLibraryExW(Path.Combine(bin,"qwen.dll"),IntPtr.Zero,0x00000100|0x00000800);Require(p.module!=IntPtr.Zero,"Native Qwen library could not load (Win32 "+Marshal.GetLastWin32Error()+").");
    string revision=Ascii(p.Bind<VersionFn>("qt_version")());Require(revision.StartsWith(Revision+" ",StringComparison.Ordinal),"Native Qwen revision mismatch.");
    Require(p.Bind<CpuOnlyFn>("qt_cpu_only")()==0,"CPU-only build rejected.");
    p.log=(level,msg,user)=>{try{string line=Ascii(msg);if(line.StartsWith("[Load] Talker backend:",StringComparison.Ordinal)){
      if(line.StartsWith("[Load] Talker backend: CUDA0 ",StringComparison.Ordinal))p.sawCuda=true;else p.wrongBackend=true;}}catch{p.wrongBackend=true;}};
    p.logSet=p.Bind<LogSetFn>("qt_log_set");p.logSet(p.log,IntPtr.Zero);
    p.free=p.Bind<FreeFn>("qt_free");p.defaultParams=p.Bind<ParamsDefaultFn>("qt_tts_default_params");p.synth=p.Bind<SynthesizeFn>("qt_synthesize");p.freeAudio=p.Bind<AudioFreeFn>("qt_audio_free");p.extract=p.Bind<ReferenceFn>("qt_extract_voice_ref");p.freeRef=p.Bind<ReferenceFreeFn>("qt_voice_ref_free");p.stats=p.Bind<CacheStatsFn>("qt_icl_prefix_cache_stats");
    Init q=new Init();p.Bind<InitDefaultFn>("qt_init_default_params")(ref q);Require(q.Abi==5,"Native Qwen ABI mismatch.");
    Require(String.Equals(Directory.GetCurrentDirectory(),bin,StringComparison.OrdinalIgnoreCase)&&String.Equals(modelDirectory,Path.GetFullPath(Path.Combine(bin,"..","downloads")),StringComparison.OrdinalIgnoreCase),"Unexpected worker/model directory.");a=Utf8(@"..\downloads\qwen-talker-0.6b-base-"+quant+".gguf");b=Utf8(@"..\downloads\qwen-tokenizer-12hz-"+quant+".gguf");q.Talker=a;q.Codec=b;q.MaxBatch=1;q.FlashAttention=1;q.ClampFp16=0;
    p.context=p.Bind<InitFn>("qt_init")(ref q);Require(p.context!=IntPtr.Zero&&p.sawCuda&&!p.wrongBackend,"CUDA initialization failed or non-CUDA backend selected.");
    Require(p.Bind<BooksFn>("qt_num_codebooks")(p.context)==16,"Unexpected codec codebook count.");
    p.cache=p.Bind<CacheFn>("qt_set_icl_prefix_cache");Require(p.cache(p.context,1)==0,"Cannot enable one-profile ICL cache.");
    return p;
   }catch{p.Dispose();throw;}finally{Release(a);Release(b);}
  }
  internal Tuple<float[],int[],int> Extract(float[] samples){
   Require(samples!=null&&samples.Length>=72000&&samples.Length<=720000,"Reference outside 3-30s.");
   foreach(float x in samples)Require(!float.IsNaN(x)&&!float.IsInfinity(x)&&Math.Abs(x)<=1,"Invalid reference PCM.");
   var pin=GCHandle.Alloc(samples,GCHandleType.Pinned);VoiceRef r=new VoiceRef();
   try{
    Require(extract(context,pin.AddrOfPinnedObject(),samples.Length,ref r)==0,"Native voice-reference encoding failed.");
    Require(r.Embedding!=IntPtr.Zero&&r.Codes!=IntPtr.Zero&&r.Dim==1024&&r.Codebooks==16&&r.Frames>=1&&r.Frames<=384,"Unexpected native profile shape.");
    float[] speaker=new float[1024];int[] codes=new int[16*r.Frames];Marshal.Copy(r.Embedding,speaker,0,speaker.Length);Marshal.Copy(r.Codes,codes,0,codes.Length);
    CheckLatents(speaker,codes,r.Frames);return Tuple.Create(speaker,codes,r.Frames);
   }finally{freeRef(ref r);pin.Free();}
  }
  internal static void CheckLatents(float[] speaker,int[] codes,int frames){
   Require(speaker!=null&&speaker.Length==1024&&frames>0&&frames<=384&&codes!=null&&codes.Length==16*frames,"Invalid latent shape.");
   double norm=0;foreach(float x in speaker){Require(!float.IsNaN(x)&&!float.IsInfinity(x)&&Math.Abs(x)<=64,"Invalid speaker embedding.");norm+=(double)x*x;}
   Require(norm>=.01&&norm<=16384,"Invalid speaker norm.");foreach(int code in codes)Require(code>=0&&code<2048,"Invalid ref code.");
  }
  internal const int GenerationTokenCap=256;
  internal static bool LimitReached(int pcmSamples){return pcmSamples>=(GenerationTokenCap-1)*1920;}
  internal int Stream(string text,string language,Tuple<float[],int[],int> profile,string transcript,long seed,Func<float[],bool> onChunk,Func<bool> cancel){
   Require(!String.IsNullOrWhiteSpace(text)&&text.Length<=240&&new[]{"russian","english","auto"}.Contains(language)&&onChunk!=null,"Invalid synth input.");
   if(profile!=null){CheckLatents(profile.Item1,profile.Item2,profile.Item3);Require(!String.IsNullOrWhiteSpace(transcript)&&transcript.Length<=1600,"ICL transcript required.");}
   Params p=new Params();defaultParams(ref p);Require(p.Abi==5,"ABI mismatch.");
   Audio output=new Audio();IntPtr tx=IntPtr.Zero,la=IntPtr.Zero,rr=IntPtr.Zero;GCHandle sp=new GCHandle(),co=new GCHandle();int count=0;bool callbackFailed=false;
   ChunkFn chunk=(samples,n,user)=>{try{if(samples==IntPtr.Zero||n<1||n>30720||n>24*24000-count){callbackFailed=true;return false;}float[] a=new float[n];Marshal.Copy(samples,a,0,n);foreach(float v in a)if(float.IsNaN(v)||float.IsInfinity(v)||Math.Abs(v)>8){callbackFailed=true;return false;}count+=n;return onChunk(a);}catch{callbackFailed=true;return false;}};
   CancelFn stop=(user)=>{try{return cancel!=null&&cancel();}catch{return true;}};
   try{
    tx=Utf8(text);la=Utf8(language);p.Text=tx;p.Lang=la;p.Seed=seed;p.MaxNewTokens=GenerationTokenCap;
    p.OnChunk=Marshal.GetFunctionPointerForDelegate(chunk);p.Cancel=Marshal.GetFunctionPointerForDelegate(stop);
    if(profile!=null){rr=Utf8(transcript);sp=GCHandle.Alloc(profile.Item1,GCHandleType.Pinned);co=GCHandle.Alloc(profile.Item2,GCHandleType.Pinned);p.RefSpeaker=sp.AddrOfPinnedObject();p.RefDim=1024;p.RefCodes=co.AddrOfPinnedObject();p.RefT=profile.Item3;p.RefText=rr;}
    int status=synth(context,ref p,ref output);Require(!callbackFailed&&output.Samples==IntPtr.Zero&&output.Count==0,"Invalid streaming output.");
    if(status==0){Require(count>0,"Empty native PCM.");if(LimitReached(count))throw new QwenFrameCapException();}
    return status;
   }finally{GC.KeepAlive(chunk);GC.KeepAlive(stop);freeAudio(ref output);if(sp.IsAllocated)sp.Free();if(co.IsAllocated)co.Free();Release(tx);Release(la);Release(rr);}
  }
  internal void ResetPrefix(){Require(cache(context,0)==0&&cache(context,1)==0,"Cannot reset private profile cache.");}
  internal Tuple<ulong,ulong> CacheStats(){ulong hits,misses;Require(stats(context,out hits,out misses)!=0,"Cache stats unavailable.");return Tuple.Create(hits,misses);}
  public void Dispose(){if(Interlocked.Exchange(ref disposed,1)!=0)return;if(context!=IntPtr.Zero&&free!=null){free(context);context=IntPtr.Zero;}if(logSet!=null)logSet(null,IntPtr.Zero);GC.KeepAlive(log);if(module!=IntPtr.Zero){FreeLibrary(module);module=IntPtr.Zero;}}
 }
 // Measure first non-silent 5ms RMS window, generation factor and conservative continuous-playback timeline.
 // Time measured at arrival in receiver (includes IPC); first audible prediction is not speaker/OS measured.
 internal sealed class QwenNativeTiming {
  const int Rate=24000;const int Window=120;const int Startup=3840;const double SilenceRms=.006;
  readonly List<Tuple<double,int>> arrival=new List<Tuple<double,int>>();
  int total,firstAudible=-1,winN;double winSquare;double last=-1,first=-1;
  internal void Add(float[] a,double seconds){
   if(a==null||a.Length==0||seconds<0||seconds<last||a.Length>30720||a.Length>24*Rate-total)throw new InvalidDataException("Invalid PCM timing.");
   if(first<0)first=seconds;last=seconds;
   for(int i=0;i<a.Length;i++){float v=a[i];if(float.IsNaN(v)||float.IsInfinity(v)||Math.Abs(v)>8)throw new InvalidDataException("Invalid PCM.");
    winSquare+=(double)v*v;winN++;if(winN==Window){if(firstAudible<0&&Math.Sqrt(winSquare/Window)>=SilenceRms)firstAudible=total+i+1-Window;winN=0;winSquare=0;}}
   total+=a.Length;arrival.Add(Tuple.Create(seconds,total));
  }
  internal sealed class Result {public double FirstChunk,PredictedAudible,GenerationSeconds,AudioSeconds,Rtf,MaxGap,UnderrunSeconds;public int Samples,Chunks,Underruns;public bool Audible;}
  internal Result Finish(double duration){if(total<=0||duration<last||firstAudible<0)throw new InvalidDataException("No valid audible PCM.");int target=Math.Min(total,firstAudible+Startup);double start=arrival.First(a=>a.Item2>=target).Item1;double cursor=start;int prev=target,prevSamples=0,gaps=0;double underrun=0,maxGap=0,previousTime=0;
   // At the arrival event that fills initial 160ms of audible audio, all available
   // frames (minus leading silence) become the initial playback buffer.
   bool started=false;double bufferedUntil=0;
   foreach(var a in arrival){if(previousTime>0)maxGap=Math.Max(maxGap,a.Item1-previousTime);previousTime=a.Item1;
    if(!started){if(a.Item2<target){prevSamples=a.Item2;continue;}started=true;bufferedUntil=a.Item1+(a.Item2-firstAudible)/(double)Rate;prevSamples=a.Item2;continue;}
    if(a.Item1>bufferedUntil+0.001){gaps++;underrun+=a.Item1-bufferedUntil;bufferedUntil=a.Item1;}bufferedUntil+=(a.Item2-prevSamples)/(double)Rate;prevSamples=a.Item2;
   }
   return new Result{FirstChunk=first,PredictedAudible=start,GenerationSeconds=duration,AudioSeconds=total/(double)Rate,Rtf=duration/(total/(double)Rate),MaxGap=maxGap,UnderrunSeconds=underrun,Samples=total,Chunks=arrival.Count,Underruns=gaps,Audible=true};
  }
 }
}
