using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace ChatVoice {
public static class MemoryAudio{
 class Entry{public byte[] Data;public DateTime Exp,Last;}
 static Dictionary<string,Entry> data=new Dictionary<string,Entry>();static int bytes;static long generation;public static long Generation{get{lock(data)return generation;}}
 static void Sweep(DateTime now){foreach(var k in data.Where(x=>x.Value.Exp<=now).Select(x=>x.Key).ToArray()){bytes-=data[k].Data.Length;data.Remove(k);}}
 public static byte[] Get(string k){lock(data){var now=DateTime.UtcNow;Sweep(now);Entry a;if(data.TryGetValue(k,out a)){a.Last=now;return a.Data;}return null;}}
 public static int Bytes{get{lock(data){Sweep(DateTime.UtcNow);return bytes;}}}
 public static void Set(string k,byte[] b,int cap,int mins,long epoch=-1){lock(data){if(epoch>=0&&generation!=epoch)return;var now=DateTime.UtcNow;Sweep(now);cap=Config.Bound(cap,1,64)*1048576;if(b==null||b.Length<2||b.Length>cap||b.Length>1048576)return;Entry old;if(data.TryGetValue(k,out old)){bytes-=old.Data.Length;data.Remove(k);}while(data.Count>0&&(bytes+b.Length>cap||data.Count>=128)){var stale=data.OrderBy(x=>x.Value.Last).First();data.Remove(stale.Key);bytes-=stale.Value.Data.Length;}data[k]=new Entry{Data=b,Exp=now.AddMinutes(Config.Bound(mins,1,120)),Last=now};bytes+=b.Length;}}
 public static void Clear(){lock(data){generation++;data.Clear();bytes=0;}}
}
sealed class Tee:Stream{
 readonly Stream inner;public bool Valid;public readonly MemoryStream Buffer=new MemoryStream();public Tee(Stream s,bool store){inner=s;Valid=store;}
 public override async Task<int> ReadAsync(byte[] b,int off,int cnt,CancellationToken ct){int n;using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct)){deadline.CancelAfter(TimeSpan.FromSeconds(15));using(deadline.Token.Register(()=>inner.Dispose()))n=await inner.ReadAsync(b,off,cnt,deadline.Token).ConfigureAwait(false);}if(Valid){if(Buffer.Length+n<=1048576)Buffer.Write(b,off,n);else{Valid=false;Buffer.SetLength(0);}}return n;}
 public override int Read(byte[] b,int o,int c){throw new NotSupportedException();}public override bool CanRead{get{return true;}}public override bool CanSeek{get{return false;}}public override bool CanWrite{get{return false;}}public override long Length{get{throw new NotSupportedException();}}public override long Position{get{throw new NotSupportedException();}set{throw new NotSupportedException();}}public override void Flush(){}public override long Seek(long x,SeekOrigin o){throw new NotSupportedException();}public override void SetLength(long x){throw new NotSupportedException();}public override void Write(byte[] b,int o,int c){throw new NotSupportedException();}protected override void Dispose(bool d){if(d)Buffer.Dispose();base.Dispose(d);}
}
}