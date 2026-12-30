using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;
namespace ChatVoice {
 internal sealed class QwenVoiceManifest {
  public int Schema{get;set;}public string Format{get;set;}public string ModelRevision{get;set;}public string Name{get;set;}public string Language{get;set;}public string RefText{get;set;}public bool XVectorOnly{get;set;}public bool IclMode{get;set;}public string Source{get;set;}public string Attribution{get;set;}public bool LocalUseOnly{get;set;}public bool Synthetic{get;set;}public string TensorSha256{get;set;}public int TensorSize{get;set;}
 }
 internal sealed class QwenProfileInfo {
  public string Id{get;set;}public string Name{get;set;}public string Format{get;set;}public string ModelRevision{get;set;}public string Language{get;set;}public string RefText{get;set;}public string Source{get;set;}public string Attribution{get;set;}public bool Consent{get;set;}public bool LocalUseOnly{get;set;}public bool Synthetic{get;set;}public string Sha256{get;set;}public int Size{get;set;}
  internal QwenProfileInfo Copy(){return (QwenProfileInfo)MemberwiseClone();}
 }
 internal sealed class QwenLocalProfile {public QwenProfileInfo Info;public byte[] Data;}
 internal static class QwenProfileFormat {
  public const int MaxData=4*1024*1024,MaxProfiles=16;
  public const string TensorFormat="qwen3-icl-safetensors-v1",WavFormat="qwen3-icl-wav-v1";
  static InvalidDataException Bad(string msg){return new InvalidDataException("Qwen3: "+msg);}
  internal static bool Visible(string text,int max){if(String.IsNullOrWhiteSpace(text)||text.Length>max)return false;for(int i=0;i<text.Length;i++){char ch=text[i];if(Char.IsControl(ch)||Char.GetUnicodeCategory(ch)==UnicodeCategory.Format)return false;if(Char.IsHighSurrogate(ch)){if(i+1==text.Length||!Char.IsLowSurrogate(text[++i]))return false;}else if(Char.IsLowSurrogate(ch))return false;}return true;}
  internal static bool Lang(string x){return new[]{"Russian","English","Auto","Chinese","Japanese","Korean","German","French","Spanish","Portuguese","Italian"}.Contains(x);}
  internal static bool Id(string s){Guid g;return s!=null&&Guid.TryParseExact(s,"N",out g);}
  internal static void ValidateInfo(QwenProfileInfo p){if(p==null||!Id(p.Id)||!Visible(p.Name,80)||!new[]{TensorFormat,WavFormat}.Contains(p.Format)||p.ModelRevision!=QwenPack.ModelRevision||!Lang(p.Language)||!Visible(p.RefText,1600)||!Visible(p.Source,400)||!Visible(p.Attribution,200)||!p.Consent||!p.LocalUseOnly||!p.Synthetic||p.Sha256==null||p.Sha256.Length!=64||p.Sha256.Any(x=>!("0123456789abcdef".Contains(x)))||p.Size<1||p.Size>MaxData)throw Bad("неверный приватный профиль или отсутствует локальное разрешение.");}
  static Dictionary<string,object> Obj(object value){var d=value as Dictionary<string,object>;if(d==null)throw Bad("некорректный заголовок safetensors.");return d;}
  static int Num(object o){if(o is int)return (int)o;if(o is long&&((long)o)>=0&&((long)o)<=Int32.MaxValue)return (int)(long)o;throw Bad("некорректная размерность safetensors.");}
  static int[] Vec(object o){var a=o as System.Collections.IEnumerable;if(a==null||o is string)throw Bad("некорректная форма safetensors.");return a.Cast<object>().Select(Num).ToArray();}
  internal static void Tensor(byte[] bytes){
   if(bytes==null||bytes.Length<32||bytes.Length>MaxData)throw Bad("недопустимый размер safetensors.");
   ulong h=BitConverter.ToUInt64(bytes,0);if(h<16||h>65536||h>(ulong)bytes.Length-8)throw Bad("некорректная длина заголовка safetensors.");
   var root=Obj(J.Read<object>(new UTF8Encoding(false,true).GetString(bytes,8,(int)h).TrimEnd(' ')));
   if(root.Keys.Any(x=>x!="__metadata__"&&x!="ref_code"&&x!="ref_spk_embedding")||!root.ContainsKey("ref_code")||!root.ContainsKey("ref_spk_embedding"))throw Bad("разрешены только два тензора голосового ICL prompt.");
   var ranges=new List<int[]>();int offset=8+(int)h,dataSize=bytes.Length-offset;
   foreach(string key in new[]{"ref_code","ref_spk_embedding"}){
    var d=Obj(root[key]);if(d.Count!=3||!d.ContainsKey("dtype")||!d.ContainsKey("shape")||!d.ContainsKey("data_offsets"))throw Bad("неверное описание тензора.");
    string dtype=d["dtype"] as string;int[] shape=Vec(d["shape"]),range=Vec(d["data_offsets"]);if(range.Length!=2||range[0]<0||range[1]<range[0]||range[1]>dataSize)throw Bad("границы данных тензора.");
    if(key=="ref_code"){if(dtype!="I64"||shape.Length!=2||shape[0]<1||shape[0]>384||shape[1]!=16||range[1]-range[0]!=shape[0]*16*8)throw Bad("форма кодов ICL несовместима.");for(int p=range[0];p<range[1];p+=8){long value=BitConverter.ToInt64(bytes,offset+p);if(value<0||value>=2048)throw Bad("код ICL вне codebook.");}}
    else{int width=dtype=="BF16"?2:dtype=="F32"?4:0;if(width==0||shape.Length!=1||shape[0]!=1024||range[1]-range[0]!=1024*width)throw Bad("форма вектора голоса несовместима.");double sum=0;for(int p=range[0];p<range[1];p+=width){float value;if(width==4)value=BitConverter.ToSingle(bytes,offset+p);else value=BitConverter.ToSingle(BitConverter.GetBytes(((uint)BitConverter.ToUInt16(bytes,offset+p))<<16),0);if(float.IsNaN(value)||float.IsInfinity(value)||Math.Abs(value)>64)throw Bad("некорректный вектор голоса.");sum+=(double)value*value;}if(sum<0.01||sum>128*128)throw Bad("некорректная норма вектора.");}
    ranges.Add(range);
   }
   ranges=ranges.OrderBy(x=>x[0]).ToList();if(ranges[0][0]!=0||ranges[0][1]!=ranges[1][0]||ranges[1][1]!=dataSize)throw Bad("пересечение или скрытые данные safetensors.");
  }
  // Hugging Face safetensors reference codes are [T,K] int64 in C order.
  // qwentts.cpp ABI5 uses [K,T] int32 in C order, with T fastest.
  // The model's BF16/F32 speaker vector is converted to float32 exactly.
  // This is a structural conversion only; acoustic parity on GGUF must be measured.
  internal static Tuple<float[],int[],int> NativeLatents(byte[] bytes){
   Tensor(bytes);int h=checked((int)BitConverter.ToUInt64(bytes,0)),off=8+h;
   var root=Obj(J.Read<object>(new UTF8Encoding(false,true).GetString(bytes,8,h).TrimEnd(' ')));
   var a=Obj(root["ref_code"]);var b=Obj(root["ref_spk_embedding"]);int t=Vec(a["shape"])[0],co=off+Vec(a["data_offsets"])[0],so=off+Vec(b["data_offsets"])[0];
   var codes=new int[16*t];var speaker=new float[1024];for(int time=0;time<t;time++)for(int k=0;k<16;k++)codes[k*t+time]=checked((int)BitConverter.ToInt64(bytes,co+8*(time*16+k)));
   bool bf16=(string)b["dtype"]=="BF16";for(int i=0;i<speaker.Length;i++)speaker[i]=bf16?BitConverter.ToSingle(BitConverter.GetBytes(((uint)BitConverter.ToUInt16(bytes,so+i*2))<<16),0):BitConverter.ToSingle(bytes,so+i*4);
   return Tuple.Create(speaker,codes,t);
  }
  internal static float[] NativeWav24k(byte[] bytes){
   bytes=CanonicalWav(bytes);
   int rate=BitConverter.ToInt32(bytes,24),frames=(bytes.Length-44)/2;
   var samples=new float[(int)Math.Round(frames*24000.0/rate)];
   // A bounded windowed-sinc resampler, anti-aliasing for input above 24k.
   // Native decoder expects exactly 24k mono float32.
   const int radius=12;double cutoff=Math.Min(1.0,24000.0/rate);
   for(int i=0;i<samples.Length;i++){double pos=i*(double)rate/24000,acc=0,ws=0;int center=(int)Math.Floor(pos);for(int k=center-radius+1;k<=center+radius;k++){if(k<0||k>=frames)continue;double d=pos-k;if(Math.Abs(d)>=radius)continue;double x=Math.PI*d*cutoff;double sinc=Math.Abs(x)<1e-10?1:Math.Sin(x)/x;double w=cutoff*sinc*(0.5+0.5*Math.Cos(Math.PI*d/radius));acc+=w*BitConverter.ToInt16(bytes,44+k*2)/32768.0;ws+=w;}samples[i]=(float)Math.Max(-1,Math.Min(1,Math.Abs(ws)>1e-10?acc/ws:0));}
   return samples;
  }
  internal static byte[] CanonicalWav(byte[] bytes){
   if(bytes==null||bytes.Length<44||bytes.Length>MaxData)throw Bad("недопустимый размер WAV.");int rate=0,channels=0,pos=12,start=-1,len=0;bool fmt=false;
   using(var reader=new BinaryReader(new MemoryStream(bytes,false))){
    if(new string(reader.ReadChars(4))!="RIFF"||reader.ReadUInt32()!=bytes.Length-8||new string(reader.ReadChars(4))!="WAVE")throw Bad("требуется обычный PCM WAV.");
    while(pos+8<=bytes.Length){reader.BaseStream.Position=pos;string name=new string(reader.ReadChars(4));uint size=reader.ReadUInt32();long end=(long)pos+8+size;if(end>bytes.Length||end+((size&1)!=0?1:0)>bytes.Length)throw Bad("повреждён WAV.");
     if(name=="fmt "){if(fmt||size<16||size>64)throw Bad("неверный fmt WAV.");fmt=true;ushort form=reader.ReadUInt16();channels=reader.ReadUInt16();rate=reader.ReadInt32();int byteRate=reader.ReadInt32(),align=reader.ReadUInt16(),bits=reader.ReadUInt16();if(form!=1||(channels!=1&&channels!=2)||rate<16000||rate>48000||bits!=16||align!=channels*2||byteRate!=rate*align)throw Bad("нужен PCM 16-bit mono/stereo 16–48 kHz.");}
     if(name=="data"){if(start>=0)throw Bad("повторный data WAV.");start=pos+8;len=(int)size;}
     pos=(int)(end+((size&1)!=0?1:0));
    }
   }
   if(pos!=bytes.Length||!fmt||start<0||len%(channels*2)!=0)throw Bad("неполный WAV.");
   int frames=len/(channels*2);if(frames<rate*3||frames>rate*30)throw Bad("референс должен длиться от 3 до 30 секунд.");
   using(var m=new MemoryStream())using(var w=new BinaryWriter(m)){w.Write(Encoding.ASCII.GetBytes("RIFF"));w.Write(36+frames*2);w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((ushort)1);w.Write((ushort)1);w.Write(rate);w.Write(rate*2);w.Write((ushort)2);w.Write((ushort)16);w.Write(Encoding.ASCII.GetBytes("data"));w.Write(frames*2);
    for(int i=0;i<frames;i++){int p=start+i*channels*2;int a=BitConverter.ToInt16(bytes,p);if(channels==2)a=(a+BitConverter.ToInt16(bytes,p+2))/2;w.Write((short)a);}w.Flush();return m.ToArray();}
  }
  internal static byte[] ReadFile(string path,int cap){QwenSandbox.NoLinks(path);using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){if(f.Length<1||f.Length>cap)throw Bad("слишком большой файл.");var b=new byte[(int)f.Length];int p=0,n;while(p<b.Length&&(n=f.Read(b,p,b.Length-p))>0)p+=n;if(p!=b.Length||f.ReadByte()!=-1)throw Bad("неполный файл.");return b;}}
  internal static QwenLocalProfile ParseWav(string path,string name,string text,string language,bool consent){
   if(!consent)throw Bad("локальное разрешение не подтверждено.");byte[] data=CanonicalWav(ReadFile(path,MaxData));var info=new QwenProfileInfo{Id=Guid.NewGuid().ToString("N"),Name=(name??"").Trim(),Format=WavFormat,ModelRevision=QwenPack.ModelRevision,Language=language,RefText=(text??"").Trim(),Source="Приватный PCM WAV пользователя",Attribution="Указано пользователем",Consent=true,LocalUseOnly=true,Synthetic=true,Sha256=QwenPack.Sha(data),Size=data.Length};ValidateInfo(info);return new QwenLocalProfile{Info=info,Data=data};
  }
  internal static QwenLocalProfile ParsePackage(string path,bool consent){
   if(!consent)throw Bad("локальное разрешение не подтверждено.");return ParsePackageBytes(ReadFile(path,MaxData+131072));
  }
  internal static QwenLocalProfile ParsePackageBytes(byte[] contents){
   if(contents==null||contents.Length<1||contents.Length>MaxData+131072)throw Bad("недопустимый размер профиля.");
   using(var zip=new System.IO.Compression.ZipArchive(new MemoryStream(contents,false),System.IO.Compression.ZipArchiveMode.Read,false)){
    if(zip.Entries.Count!=2)throw Bad("ожидается только manifest.json и voice.safetensors.");byte[] manifest=null,tensor=null;foreach(var e in zip.Entries){int attrs=e.ExternalAttributes;int unix=(attrs>>16)&0xf000;if((unix!=0&&unix!=0x8000)||(attrs&0x400)!=0)throw Bad("недопустимая запись приватного архива.");
     bool isManifest=e.FullName=="manifest.json";if(!isManifest&&e.FullName!="voice.safetensors")throw Bad("посторонний файл приватного архива.");int cap=isManifest?65536:MaxData;if(e.Length<1||e.Length>cap)throw Bad("слишком большой элемент приватного архива.");
     using(var f=e.Open()){byte[] b=new byte[(int)e.Length];int p=0,n;while(p<b.Length&&(n=f.Read(b,p,b.Length-p))>0)p+=n;if(p!=b.Length||f.ReadByte()!=-1)throw Bad("неполный элемент.");if(isManifest){if(manifest!=null)throw Bad("повторный manifest.");manifest=b;}else{if(tensor!=null)throw Bad("повторный tensor.");tensor=b;}}
    }
    if(manifest==null||tensor==null)throw Bad("неполный приватный архив.");var m=J.Read<QwenVoiceManifest>(new UTF8Encoding(false,true).GetString(manifest));
    if(m==null||m.Schema!=1||m.Format!=TensorFormat||m.ModelRevision!=QwenPack.ModelRevision||m.XVectorOnly||!m.IclMode||!m.LocalUseOnly||!m.Synthetic||m.TensorSha256!=QwenPack.Sha(tensor)||m.TensorSize!=tensor.Length)throw Bad("приватный профиль несовместим или повреждён.");
    Tensor(tensor);var info=new QwenProfileInfo{Id=Guid.NewGuid().ToString("N"),Name=m.Name,Format=m.Format,ModelRevision=m.ModelRevision,Language=m.Language,RefText=m.RefText,Source=m.Source,Attribution=m.Attribution,Consent=true,LocalUseOnly=true,Synthetic=true,Sha256=m.TensorSha256,Size=tensor.Length};ValidateInfo(info);return new QwenLocalProfile{Info=info,Data=tensor};
   }
  }
  internal static void ValidateData(QwenLocalProfile p){ValidateInfo(p.Info);if(p.Data==null||p.Data.Length!=p.Info.Size||QwenPack.Sha(p.Data)!=p.Info.Sha256)throw Bad("контрольная сумма приватного профиля не совпадает.");if(p.Info.Format==TensorFormat)Tensor(p.Data);else if(!CanonicalWav(p.Data).SequenceEqual(p.Data))throw Bad("сохранённый WAV не канонический.");}
 }
 internal static class QwenProfiles {
  static readonly object gate=new object();static string loaded;static List<QwenProfileInfo> list;static string problem;
  static string Folder{get{return Path.Combine(Paths.Root,"qwen-local-profiles");}}
  static string Index{get{return Path.Combine(Folder,"profiles.dat");}}
  static byte[] Entropy(string id){return new UTF8Encoding(false).GetBytes("ChatVoice Studio private Qwen profile "+id);}
  static string Payload(string id){if(!QwenProfileFormat.Id(id))throw new InvalidDataException("Qwen3: неверный ID.");return Path.Combine(Folder,"voice-"+id+".dat");}
  static void Ensure(){string root=Path.GetFullPath(Paths.Root);if(root==loaded&&list!=null)return;loaded=root;problem=null;list=new List<QwenProfileInfo>();
   try{QwenSandbox.NoLinks(Folder);QwenSandbox.NoLinks(Index);if(!File.Exists(Index)){if(File.Exists(Index+".bak"))throw new InvalidDataException();return;}
    byte[] encrypted=Convert.FromBase64String(new UTF8Encoding(false,true).GetString(QwenProfileFormat.ReadFile(Index,2*1024*1024)));byte[] bytes=ProtectedData.Unprotect(encrypted,Entropy("index"),DataProtectionScope.CurrentUser);var restored=J.Read<List<QwenProfileInfo>>(new UTF8Encoding(false,true).GetString(bytes));if(restored==null||restored.Count>QwenProfileFormat.MaxProfiles)throw new InvalidDataException();var ids=new HashSet<string>(StringComparer.Ordinal);foreach(var p in restored){QwenProfileFormat.ValidateInfo(p);if(!ids.Add(p.Id))throw new InvalidDataException();}list=restored;
   }catch{problem="Qwen3: список приватных голосов не читается. Файлы не изменены.";list=new List<QwenProfileInfo>();}}
  public static string Problem{get{lock(gate){Ensure();return problem;}}}
  public static QwenProfileInfo[] List(){lock(gate){Ensure();return list.Select(p=>p.Copy()).ToArray();}}
  public static QwenProfileInfo Info(string id){lock(gate){Ensure();var p=list.FirstOrDefault(x=>x.Id==id);return p==null?null:p.Copy();}}
  static void Save(List<QwenProfileInfo> next){Directory.CreateDirectory(Folder);QwenSandbox.NoLinks(Folder);QwenSandbox.NoLinks(Index);QwenSandbox.NoLinks(Index+".bak");byte[] data=new UTF8Encoding(false).GetBytes(J.Write(next));J.Atomic(Index,Convert.ToBase64String(ProtectedData.Protect(data,Entropy("index"),DataProtectionScope.CurrentUser)));list=next;}
  static void Delete(string path){try{QwenSandbox.NoLinks(path);if(File.Exists(path))File.Delete(path);}catch{}}
  public static void Install(QwenLocalProfile p){QwenProfileFormat.ValidateData(p);lock(gate){Ensure();if(problem!=null||list.Count>=QwenProfileFormat.MaxProfiles||list.Any(x=>x.Id==p.Info.Id))throw new IOException("Qwen3: список недоступен или достигнут предел профилей.");
    Directory.CreateDirectory(Folder);QwenSandbox.NoLinks(Folder);string path=Payload(p.Info.Id);QwenSandbox.NoLinks(path);byte[] encrypted=ProtectedData.Protect(p.Data,Entropy(p.Info.Id),DataProtectionScope.CurrentUser);bool own=false;
    try{using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){own=true;f.Write(encrypted,0,encrypted.Length);f.Flush(true);}var next=list.Select(x=>x.Copy()).ToList();next.Add(p.Info.Copy());Save(next);}catch{if(own)Delete(path);throw;}
   }MemoryAudio.Clear();}
  public static QwenLocalProfile Read(string id){lock(gate){Ensure();var info=list.FirstOrDefault(x=>x.Id==id);if(info==null)throw new IOException("Qwen3: выберите приватный голос.");byte[] encrypted=QwenProfileFormat.ReadFile(Payload(id),QwenProfileFormat.MaxData+131072);byte[] data=ProtectedData.Unprotect(encrypted,Entropy(id),DataProtectionScope.CurrentUser);var p=new QwenLocalProfile{Info=info.Copy(),Data=data};QwenProfileFormat.ValidateData(p);return p;}}
  static string LatentPath(string id,string quant){if(!QwenProfileFormat.Id(id)||(quant!="Q4_K_M"&&quant!="Q8_0"))throw new InvalidDataException("Qwen3: неверный ID кэша.");return Path.Combine(Folder,"latent-"+id+"-"+quant+".dat");}
  static byte[] LatentEntropy(QwenProfileInfo info,string quant){return Entropy("latent-v1-"+info.Id+"-"+quant+"-"+info.Sha256+"-"+QwenPack.ManifestSha);}
  internal static Tuple<float[],int[],int> ReadLatents(QwenProfileInfo info,string quant){
   if(info==null||info.Format!=QwenProfileFormat.WavFormat)return null;
   lock(gate){Ensure();if(problem!=null||!list.Any(x=>x.Id==info.Id&&x.Sha256==info.Sha256))return null;
    string path=LatentPath(info.Id,quant);byte[] plain=null;
    try{if(!File.Exists(path))return null;byte[] blob=Convert.FromBase64String(new UTF8Encoding(false,true).GetString(QwenProfileFormat.ReadFile(path,256*1024)));plain=ProtectedData.Unprotect(blob,LatentEntropy(info,quant),DataProtectionScope.CurrentUser);
     using(var r=new BinaryReader(new MemoryStream(plain,false))){if(r.ReadInt32()!=0x31564c51)return null;var v=QwenPipe.Latents(r);if(r.BaseStream.Position!=r.BaseStream.Length){QwenPipe.Clear(v);return null;}return v;}
    }catch{return null;}finally{if(plain!=null)Array.Clear(plain,0,plain.Length);}
   }
  }
  internal static void SaveLatents(QwenProfileInfo info,string quant,Tuple<float[],int[],int> latent){
   if(info==null||info.Format!=QwenProfileFormat.WavFormat)return;
   byte[] plain=null;
   lock(gate){Ensure();if(problem!=null||!list.Any(x=>x.Id==info.Id&&x.Sha256==info.Sha256))return;
    try{Directory.CreateDirectory(Folder);QwenSandbox.NoLinks(Folder);string path=LatentPath(info.Id,quant);QwenSandbox.NoLinks(path);QwenSandbox.NoLinks(path+".bak");
     using(var m=new MemoryStream())using(var w=new BinaryWriter(m)){w.Write(0x31564c51);QwenPipe.Latents(w,latent);w.Flush();plain=m.ToArray();}
     var blob=ProtectedData.Protect(plain,LatentEntropy(info,quant),DataProtectionScope.CurrentUser);J.Atomic(path,Convert.ToBase64String(blob));Delete(path+".bak");
    }catch{/* Derived cache is optional; the validated original profile remains authoritative. */}finally{if(plain!=null)Array.Clear(plain,0,plain.Length);}
   }
  }
  public static bool Remove(string id){if(!QwenProfileFormat.Id(id))return false;bool leftovers=false;lock(gate){Ensure();if(problem!=null)throw new IOException(problem);if(!list.Any(x=>x.Id==id))return false;Save(list.Where(x=>x.Id!=id).Select(x=>x.Copy()).ToList());var paths=new List<string>{Payload(id),Index+".bak"};foreach(string q in new[]{"Q4_K_M","Q8_0"}){string p=LatentPath(id,q);paths.Add(p);paths.Add(p+".bak");}foreach(string p in paths){try{QwenSandbox.NoLinks(p);if(File.Exists(p))File.Delete(p);if(File.Exists(p))leftovers=true;}catch{leftovers=true;}}}MemoryAudio.Clear();if(leftovers)throw new IOException("Qwen3: запись удалена, но некоторые зашифрованные файлы заняты. Проверьте папку qwen-local-profiles после закрытия приложения. Удаление не гарантирует безопасное стирание диска.");return true;}
 }
}
