using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
namespace ChatVoice {
 class QwenNativeBenchQA {
  static int n;
  static void Assert(bool ok,string name){if(!ok)throw new Exception(name);n++;Console.WriteLine("OK "+name);}
  static void Reject(Action action,string name){try{action();}catch(InvalidDataException){Assert(true,name);return;}throw new Exception("accepted "+name);}
  static byte[] Tensors(string dtype,bool invalid=false){
   const int t=3;int codeBytes=t*16*8,speakerBytes=1024*(dtype=="BF16"?2:4);
   string header="{\"ref_code\":{\"dtype\":\"I64\",\"shape\":[3,16],\"data_offsets\":[0,"+codeBytes+"]},\"ref_spk_embedding\":{\"dtype\":\""+dtype+"\",\"shape\":[1024],\"data_offsets\":["+codeBytes+","+(codeBytes+speakerBytes)+"]}}";
   int pad=(8-header.Length%8)%8;header+=new string(' ',pad);
   using(var m=new MemoryStream())using(var w=new BinaryWriter(m)){w.Write((ulong)header.Length);w.Write(Encoding.UTF8.GetBytes(header));for(int time=0;time<t;time++)for(int k=0;k<16;k++)w.Write((long)(invalid&&time==2&&k==0?2048:time*100+k));for(int i=0;i<1024;i++){float f=i==0?-1.5f:i==1?1.25f:.125f;if(dtype=="BF16")w.Write((ushort)(BitConverter.ToUInt32(BitConverter.GetBytes(f),0)>>16));else w.Write(f);}w.Flush();return m.ToArray();}
  }
  static byte[] Wav(int hz,double freq){int n=hz*3;using(var m=new MemoryStream())using(var w=new BinaryWriter(m)){w.Write(Encoding.ASCII.GetBytes("RIFF"));w.Write(36+n*2);w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((ushort)1);w.Write((ushort)1);w.Write(hz);w.Write(hz*2);w.Write((ushort)2);w.Write((ushort)16);w.Write(Encoding.ASCII.GetBytes("data"));w.Write(n*2);for(int i=0;i<n;i++)w.Write((short)(8192*Math.Sin(2*Math.PI*freq*i/hz)));w.Flush();return m.ToArray();}}
  static float[] Tone(int n){return Enumerable.Range(0,n).Select(i=>(float)(.1*Math.Sin(i*.1))).ToArray();}
  static int Main(string[] args){try{
    QwenNativeAbi.CheckLayout();Assert(true,"C ABI v5 x64 sizes and offsets");
    foreach(var dtype in new[]{"BF16","F32"}){var p=QwenProfileFormat.NativeLatents(Tensors(dtype));Assert(p.Item3==3&&p.Item1.Length==1024&&p.Item2.Length==48&&p.Item1[0]==-1.5f&&p.Item1[1]==1.25f&&p.Item1[2]==.125f,"exact "+dtype+" conversion");bool ok=true;for(int k=0;k<16;k++)for(int t=0;t<3;t++)ok&=p.Item2[k*3+t]==100*t+k;Assert(ok,"exact "+dtype+" T,K -> K,T transpose");}
    Reject(()=>QwenProfileFormat.NativeLatents(Tensors("BF16",true)),"codebook overflow rejected");var bad=Tensors("F32");Array.Copy(BitConverter.GetBytes(Single.NaN),0,bad,bad.Length-4,4);Reject(()=>QwenProfileFormat.NativeLatents(bad),"NaN rejected");
    var wav=QwenProfileFormat.NativeWav24k(Wav(16000,440));Assert(wav.Length==72000&&wav.All(v=>!Single.IsNaN(v)&&!Single.IsInfinity(v)&&Math.Abs(v)<.26f),"16k->24k resample bounded");
    var low=QwenProfileFormat.NativeWav24k(Wav(48000,440));var high=QwenProfileFormat.NativeWav24k(Wav(48000,18000));double lo=low.Skip(24).Take(71950).Select(x=>x*x).Average(),hi=high.Skip(24).Take(71950).Select(x=>x*x).Average();Assert(lo>.02&&hi<lo*.001,"48k->24k anti-alias >30dB");
    var timing=new QwenNativeTiming();timing.Add(new float[1920],.1);timing.Add(Tone(1920),.15);timing.Add(Tone(1920),.2);timing.Add(Tone(1920),.23);var result=timing.Finish(.24);
    Assert(Math.Abs(result.FirstChunk-.1)<1e-8&&Math.Abs(result.PredictedAudible-.2)<1e-8&&result.Underruns==0&&Math.Abs(result.Rtf-.75)<1e-8,"fast stream and silence-trimmed predicted onset");
    var slow=new QwenNativeTiming();slow.Add(Tone(3840),.1);slow.Add(Tone(1920),.5);var sr=slow.Finish(.5);Assert(sr.Underruns==1&&Math.Abs(sr.UnderrunSeconds-.24)<1e-8,"stream underrun counted");
    var silence=new QwenNativeTiming();silence.Add(new float[1920],.1);Reject(()=>silence.Finish(.2),"silence-only rejected");Reject(()=>timing.Add(new[]{Single.NaN},.4),"malformed PCM rejected");
    // There is no GPU probe or third-party DLL load in these tests.
    bool contained=false;try{QwenNativeAbi.RequireContained();contained=true;}catch(IOException){}Assert(!contained,"unsandboxed native inference gate closed");
    Assert(QwenNativeAbi.LimitReached(255*1920)&&!QwenNativeAbi.LimitReached(254*1920),"native frame-cap hit cannot be counted as success");
    var parts=QwenTts.Parts(new string('я',99)+"😀"+new string('я',120)).ToArray();Assert(parts.All(x=>x.Length<=100&&!Char.IsHighSurrogate(x[x.Length-1])&&!Char.IsLowSurrogate(x[0]))&&String.Concat(parts)==new string('я',99)+"😀"+new string('я',120),"long parts bounded without surrogate loss");
    Console.WriteLine("PASS "+n+" native evaluation unit tests (no GPU/no model calls).");return 0;
  }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}}
 }
}
