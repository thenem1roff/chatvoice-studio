
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
namespace ChatVoice {
internal static class QwenPcmQA {
 static int n;
 static void Check(bool ok,string label){if(!ok)throw new IOException("FAIL "+label);Console.WriteLine("OK "+label);n++;}
 static short[] Tone(int frames){return Enumerable.Range(0,frames).Select(i=>(short)(5000*Math.Sin(2*Math.PI*320*i/24000))).ToArray();}
 static byte[] Bytes(short[] a){var b=new byte[a.Length*2];Buffer.BlockCopy(a,0,b,0,b.Length);return b;}
 static async Task<long> Drain(QwenPcmStream stream){var b=new byte[4096];long total=0;int k;while((k=await stream.ReadAsync(b,0,b.Length,CancellationToken.None))>0)total+=k;return total;}
 static async Task Run(){
  var tone=Tone(24000);
  foreach(int speed in new[]{50,100,110,175}){
   var output=new List<short>();var tempo=new QwenTempo(speed,a=>output.AddRange(a));for(int i=0;i<tone.Length;i+=480)tempo.Push(tone.Skip(i).Take(480).ToArray());tempo.Finish();int expected=(int)Math.Round(24000*100.0/speed);Check(Math.Abs(output.Count-expected)<480,"tempo "+speed+" duration within 20ms");int zc=0;for(int i=1000;i<output.Count-1000;i++)if(output[i-1]<0&&output[i]>=0)zc++;double hz=zc*24000.0/(output.Count-2000);Check(Math.Abs(hz-320)<25,"tempo "+speed+" approximate pitch");
  }
  using(var a=new QwenPcmStream(100,CancellationToken.None)){var first=Drain(a);a.Append(new byte[240]);a.Append(Bytes(Tone(960)));await Task.Delay(50);Check(!first.IsCompleted,"start gate waiting for buffer");a.Append(Bytes(Tone(4800)));a.Complete();Check(await first>10000,"first audible prebuffer then EOS");a.Release();}
  using(var a=new QwenPcmStream(100,CancellationToken.None)){var blocked=Task.Run(()=>{try{for(int i=0;i<1000;i++)a.Append(Bytes(Tone(4800)));return false;}catch(OperationCanceledException){return true;}});await Task.Delay(80);Check(!blocked.IsCompleted,"bounded producer backpressure");a.Abort();Check(await blocked,"cancel wakes blocked producer");a.Release();}
  using(var a=new QwenPcmStream(100,CancellationToken.None)){var read=Drain(a);a.Abort();bool canceled=false;try{await read;}catch(OperationCanceledException){canceled=true;}Check(canceled,"cancel wakes startup reader");a.Release();}
  using(var a=new QwenPcmStream(100,CancellationToken.None)){a.Append(new byte[240]);a.Complete();bool err=false;try{await Drain(a);}catch(IOException){err=true;}Check(err,"all-silence response fails");a.Release();}
  using(var a=new QwenPcmStream(100,CancellationToken.None)){bool err=false;try{a.Append(new byte[3]);}catch(IOException){err=true;}Check(err,"odd malformed PCM rejected");a.Release();}
 }
 static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("PASS "+n+" PCM controls");return 0;}catch(Exception e){Console.WriteLine(e);return 1;}}
}
}
