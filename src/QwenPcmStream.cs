// Bounded local streaming PCM pipeline, independent of native DLLs.
// Existing Wave.PlayRate consumes Stream.ReadAsync; startup buffer and backpressure
// keep synthesis from running arbitrarily far ahead of playback.
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
namespace ChatVoice {
 internal sealed class QwenTempo {
  const int Hop=240,Window=480,Search=120;
  readonly double ratio;readonly List<short> input=new List<short>(2048);
  readonly Action<short[]> deliver;short[] tail;long origin,totalIn,totalOut;double next;
  internal QwenTempo(int speed,Action<short[]> output){ratio=Math.Max(.5,Math.Min(1.75,speed/100.0));deliver=output;}
  void Emit(short[] x){if(x.Length==0)return;totalOut+=x.Length;deliver(x);}
  internal void Push(short[] samples){
   if(samples==null||samples.Length==0)return;totalIn+=samples.Length;
   if(ratio==1){Emit(samples);return;}input.AddRange(samples);Process(false);
  }
  void Process(bool end){
   // First synthesis window: emit the first half, keep tail for overlap.
   if(tail==null&&input.Count>=Window){var head=input.GetRange(0,Hop).ToArray();tail=input.GetRange(Hop,Hop).ToArray();Emit(head);next=origin+Hop*ratio;}
   while(tail!=null){
    long target=(long)Math.Round(next);int local=(int)(target-origin);int lo=Math.Max(0,local-Search),hi=Math.Min(input.Count-Window,local+Search);
    if(hi<lo||(!end&&local+Search+Window>input.Count))break;
    // Search sparse candidates then retain the highest normalized correlation.
    int best=Math.Max(lo,Math.Min(local,hi));double bestScore=Double.NegativeInfinity;
    double te=0;for(int j=0;j<Hop;j+=3)te+=(double)tail[j]*tail[j];
    if(te>1000){for(int offset=lo;offset<=hi;offset+=3){double xy=0,ee=0;for(int j=0;j<Hop;j+=3){double v=input[offset+j];xy+=tail[j]*v;ee+=v*v;}double score=ee>1000?xy/Math.Sqrt(te*ee):0;score-=Math.Abs(offset-local)*0.00005;if(score>bestScore){bestScore=score;best=offset;}}}
    var block=new short[Hop];for(int j=0;j<Hop;j++){double a=(j+.5)/Hop;block[j]=(short)Math.Round((1-a)*tail[j]+a*input[best+j]);}
    tail=input.GetRange(best+Hop,Hop).ToArray();Emit(block);next+=Hop*ratio;
    int remove=(int)Math.Max(0,Math.Floor(next-OriginGuard()-origin));if(remove>0){remove=Math.Min(remove,input.Count);input.RemoveRange(0,remove);origin+=remove;}
   }
  }
  static int OriginGuard(){return Search+Window;}
  internal void Finish(){
   if(ratio==1)return;Process(true);
   long desired=(long)Math.Round(totalIn/ratio);int rest=(int)Math.Max(0,desired-totalOut);
   // Last overlap segment, then a short bounded terminal interpolation only.
   // Main voiced content uses WSOLA; the final tail is never a full resample.
   if(tail==null){var whole=input.ToArray();int n=(int)Math.Min(desired,whole.Length*2L);if(n>0&&whole.Length>0){var output=new short[n];for(int i=0;i<n;i++)output[i]=whole[Math.Min(whole.Length-1,(int)Math.Round(i*ratio))];Emit(output);}input.Clear();return;}
   if(rest>0){int n=Math.Min(rest,Hop);var last=new short[n];Array.Copy(tail,last,n);Emit(last);rest-=n;}
   if(rest>0){int available=Math.Min(input.Count,Window+Search);var last=new short[Math.Min(rest,Window+Search*2)];int begin=Math.Max(0,input.Count-available);for(int i=0;i<last.Length;i++){int j=Math.Min(input.Count-1,begin+(int)Math.Round(i*ratio));last[i]=j>=0?input[j]:(short)0;}Emit(last);}
   input.Clear();Array.Clear(tail,0,tail.Length);tail=null;
  }
 }
 internal sealed class QwenPcmStream:Stream {
  const int BlockBytes=4096,Capacity=12,StartupBytes=7680,Rate=24000;
  readonly BlockingCollection<byte[]> chunks=new BlockingCollection<byte[]>(Capacity);
  readonly CancellationTokenSource stop;
  readonly TaskCompletionSource<bool> ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
  readonly List<short> onset=new List<short>(4096);readonly QwenTempo tempo;
  byte[] reading;int offset;readonly byte[] pending=new byte[BlockBytes];int pendingCount;long pushed;bool found,finished;
  Exception failure;int disposed;
  internal QwenPcmStream(int speed,CancellationToken ct){stop=CancellationTokenSource.CreateLinkedTokenSource(ct);tempo=new QwenTempo(speed,PushSamples);}
  internal CancellationToken Token{get{return stop.Token;}}
  internal long Bytes{get{return Interlocked.Read(ref pushed);}}
  void PushSamples(short[] a){
   var bytes=new byte[a.Length*2];for(int i=0;i<a.Length;i++){bytes[2*i]=(byte)a[i];bytes[2*i+1]=(byte)(a[i]>>8);}
   int pos=0;while(pos<bytes.Length){Token.ThrowIfCancellationRequested();int n=Math.Min(BlockBytes-pendingCount,bytes.Length-pos);Buffer.BlockCopy(bytes,pos,pending,pendingCount,n);pendingCount+=n;pos+=n;if(pendingCount==BlockBytes)FlushPending();}
  }
  void FlushPending(){if(pendingCount==0)return;byte[] block=new byte[pendingCount];Buffer.BlockCopy(pending,0,block,0,pendingCount);chunks.Add(block,Token);long total=Interlocked.Add(ref pushed,pendingCount);pendingCount=0;if(total>=StartupBytes)ready.TrySetResult(true);}
  internal void Append(byte[] pcm){
   Token.ThrowIfCancellationRequested();if(finished||pcm==null||pcm.Length==0||(pcm.Length&1)!=0||pcm.Length>QwenPipe.MaxChunkSamples*2)throw new IOException("Qwen3: неверный PCM блок.");
   var a=new short[pcm.Length/2];Buffer.BlockCopy(pcm,0,a,0,pcm.Length);
   if(found){tempo.Push(a);return;}
   onset.AddRange(a);
   // Search successive 5ms RMS windows. Keep only a 15ms pre-roll before
   // the first confidently audible window, rather than a long silent lead-in.
   const int win=120,pre=360;int start=-1;
   for(int i=0;i+win<=onset.Count;i+=win){double sum=0;for(int j=i;j<i+win;j++)sum+=(double)onset[j]*onset[j];if(Math.Sqrt(sum/win)>=196.6){start=Math.Max(0,i-pre);break;}}
   if(start>=0){found=true;tempo.Push(onset.GetRange(start,onset.Count-start).ToArray());onset.Clear();}
   else if(onset.Count>Rate*2){int keep=pre+win;onset.RemoveRange(0,onset.Count-keep);} // bounded leading silence
  }
  internal void Complete(Exception ex=null){
   if(finished)return;finished=true;failure=ex;
   try{if(ex==null&&!Token.IsCancellationRequested){if(found){tempo.Finish();FlushPending();}else failure=new IOException("Qwen3: модель вернула только тишину.");}}
   catch(Exception e){failure=e;}
   finally{onset.Clear();ready.TrySetResult(true);try{chunks.CompleteAdding();}catch{}}
  }
  internal void Abort(){try{stop.Cancel();}catch{}ready.TrySetResult(true);}
  public override async Task<int> ReadAsync(byte[] buffer,int start,int count,CancellationToken ct){
   if(buffer==null||start<0||count<0||start+count>buffer.Length)throw new ArgumentException();if(count==0)return 0;
   using(var both=CancellationTokenSource.CreateLinkedTokenSource(ct,Token)){
    var token=both.Token;if(!ready.Task.IsCompleted)await Task.WhenAny(ready.Task,Task.Delay(Timeout.Infinite,token)).ConfigureAwait(false);token.ThrowIfCancellationRequested();
    if(reading==null||offset>=reading.Length){reading=null;offset=0;byte[] next=null;bool got=await Task.Run(()=>chunks.TryTake(out next,Timeout.Infinite,token)).ConfigureAwait(false);if(!got){if(failure!=null)throw failure;return 0;}reading=next;}
    int n=Math.Min(count,reading.Length-offset);Buffer.BlockCopy(reading,offset,buffer,start,n);offset+=n;return n;
   }
  }
  public override int Read(byte[] buffer,int offset,int count){return ReadAsync(buffer,offset,count,CancellationToken.None).GetAwaiter().GetResult();}
  public override bool CanRead{get{return true;}}public override bool CanSeek{get{return false;}}public override bool CanWrite{get{return false;}}
  public override long Length{get{throw new NotSupportedException();}}public override long Position{get{throw new NotSupportedException();}set{throw new NotSupportedException();}}
  public override void Flush(){}public override long Seek(long x,SeekOrigin o){throw new NotSupportedException();}public override void SetLength(long x){throw new NotSupportedException();}public override void Write(byte[] x,int o,int n){throw new NotSupportedException();}
  protected override void Dispose(bool disposing){if(disposing&&Interlocked.Exchange(ref disposed,1)==0){Abort();}base.Dispose(disposing);}
  // Called only after the producer and playback have both joined.
  internal void Release(){Abort();chunks.Dispose();stop.Dispose();}
 }
}
