using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ChatVoice {
public sealed class SafetyUserEntry {
 public string Id {get;set;} public string Text {get;set;} public string Mode {get;set;} public bool Enabled {get;set;} public bool Protective {get;set;}
}
public sealed class SafetyProfile {
 public int Version {get;set;} public int Revision {get;set;}
 public bool BuiltinEnabled {get;set;} public bool PersonalEnabled {get;set;}
 public Dictionary<string,bool> Groups {get;set;} public Dictionary<string,bool> Overrides {get;set;} public List<SafetyUserEntry> Own {get;set;}
 public SafetyProfile(){Version=1;BuiltinEnabled=true;PersonalEnabled=true;Groups=new Dictionary<string,bool>();Overrides=new Dictionary<string,bool>();Own=new List<SafetyUserEntry>();}
 public void Touch(){Revision=Revision==int.MaxValue?0:Revision+1;}
 internal SafetyProfile WithOwn(List<SafetyUserEntry> entries){var copy=(SafetyProfile)MemberwiseClone();copy.Own=entries;return copy;}
}
public sealed class SafetyTransfer{
 public int Version {get;set;} public List<SafetyUserEntry> Entries {get;set;}
 public SafetyTransfer(){Version=1;Entries=new List<SafetyUserEntry>();}
}
public sealed class SafetyImportResult{
 public readonly List<SafetyUserEntry> Items=new List<SafetyUserEntry>(); public int Duplicate,Invalid,Excess;
}
public sealed class SafetyRow {
 public string Id,Text,Group,Language,Source,Mode;public bool Builtin,Enabled,Active,Protective;
}
public static class SafetyDictionary {
 public const int MaxOwn=5000,MaxText=200,MaxOwnChars=120000;
 public const string Whole="whole", Substring="substring", LegacyWhole="legacy-whole";
 public static readonly string[] Groups={"discrimination","threat","profanity","explicit"};
 public static string GroupName(string g){switch(g){case "discrimination":return "Дискриминационные оскорбления";case "threat":return "Угрозы и призывы к вреду";case "profanity":return "Мат и грубость";case "explicit":return "Откровенная лексика";default:return "Свои слова";}}
 public static string ModeName(string mode){return mode==Substring?"Подстрока":mode==LegacyWhole?"Слово / фраза (прежний список)":"Целое слово / фраза";}
 public static string SourceName(string s){switch(s){case "LDNOOBW":return "Shutterstock · CC BY";case "DSO":return "DSO · MIT";case "Review":return "Ручной отбор";default:return "Мои";}}
 static readonly Lazy<SafetyRow[]> catalog=new Lazy<SafetyRow[]>(LoadCatalog);
 static SafetyRow[] LoadCatalog(){
  var list=new List<SafetyRow>();var distinct=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(string line in SafetyCatalogData.Tsv.Split('\n')){
   var p=line.TrimEnd('\r').Split('\t');
   if(p.Length!=4||!Groups.Contains(p[0])||!new[]{"ru","en"}.Contains(p[1])||!new[]{"LDNOOBW","DSO","Review"}.Contains(p[2])||!ValidLiteral(p[3],MaxText)||!distinct.Add(p[3]))throw new InvalidOperationException("Некорректный встроенный словарь.");
   list.Add(new SafetyRow{Id="builtin:"+p[3].ToUpperInvariant(),Text=p[3],Group=p[0],Language=p[1],Source=p[2],Mode=Whole,Builtin=true,Enabled=true,Active=true,Protective=true});
  }return list.ToArray();
 }
 public static int BuiltinCount{get{return catalog.Value.Length;}}
 static bool DefaultGroup(string group){return group=="discrimination"||group=="threat";}
 public static bool GroupEnabled(SafetyProfile p,string group){bool v;return p.Groups!=null&&p.Groups.TryGetValue(group,out v)?v:DefaultGroup(group);}
 public static bool ValidLiteral(string value,int max){
  if(string.IsNullOrWhiteSpace(value)||value.Length>max)return false;
  for(int i=0;i<value.Length;i++){char ch=value[i];if(char.IsControl(ch)||char.GetUnicodeCategory(ch)==UnicodeCategory.Format)return false;if(char.IsHighSurrogate(ch)){if(i+1==value.Length||!char.IsLowSurrogate(value[++i]))return false;}else if(char.IsLowSurrogate(ch))return false;}
  return true;
 }
 static string Language(string text){bool ru=text.Any(c=>(c>='а'&&c<='я')||(c>='А'&&c<='Я')||c=='ё'||c=='Ё'),en=text.Any(c=>(c>='a'&&c<='z')||(c>='A'&&c<='Z'));return ru&&en?"mix":ru?"ru":en?"en":"other";}
 static string Identity(SafetyUserEntry e){return (e.Protective?"p":"o")+"\u0001"+e.Mode+"\u0001"+e.Text;}
 static int CharCount(IEnumerable<SafetyUserEntry> list){long n=0;foreach(var e in list){n+=e.Text.Length;if(n>int.MaxValue)return int.MaxValue;}return (int)n;}
 static bool ValidProfile(SafetyProfile p){
  if(p==null||p.Version!=1||p.Groups==null||p.Overrides==null||p.Own==null||p.Own.Count>MaxOwn||p.Groups.Count>100||p.Overrides.Count>6000)return false;
  var ids=new HashSet<Guid>();var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var e in p.Own){Guid id;if(e==null||!Guid.TryParseExact(e.Id,"N",out id)||!ids.Add(id)||!new[]{Whole,Substring,LegacyWhole}.Contains(e.Mode)||!ValidLiteral(e.Text,e.Mode==Whole?MaxText:1500)||!keys.Add(Identity(e)))return false;}
  return CharCount(p.Own)<=MaxOwnChars;
 }
 static IEnumerable<string> LegacySafetyTerms(string s){return (s??"").Split(new[]{'\r','\n',',',';'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.Length>0&&!x.StartsWith("#"));}
 static IEnumerable<string> LegacyWords(string s){return (s??"").Split(new[]{',',';','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.Length>0);}
 // Reserve room for ordinary per-word overrides and category changes. A manually
 // imported near-limit config must reject a new entry before changing the editor model.
 static bool FitsStorage(Config config,SafetyProfile profile){
  try{return Encoding.UTF8.GetByteCount(J.WriteProfile(config.WithSafety(profile)))<=J.ProfileMaxBytes-65536;}
  catch(InvalidOperationException){return false;}catch(ArgumentException){return false;}catch(System.IO.InvalidDataException){return false;}
 }
 static bool SameDefault(string s){
  var terms=LegacySafetyTerms(s).ToArray();
  var old=new HashSet<string>(terms,StringComparer.OrdinalIgnoreCase);
  return terms.Length<=512&&old.SetEquals(LegacySafetyTerms(Filter.DefaultSafety));
 }
 // Never silently replace a customized previous protective list. Keep the original text
 // fields as the rollback snapshot for RC8, which cannot read structured per-entry settings.
 public static void Ensure(Config config){
  if(config.Safety!=null)return;
  var p=new SafetyProfile();foreach(string g in Groups)p.Groups[g]=DefaultGroup(g);
  p.BuiltinEnabled=SameDefault(config.SafetyWords);var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  if(!p.BuiltinEnabled){
   int index=0;
   foreach(string word in LegacySafetyTerms(config.SafetyWords)){
    bool enabled=false;if(word.Length<=100)enabled=index++<512;
    var e=Create(word,LegacyWhole,true,enabled);
    if(!ValidLiteral(e.Text,1500))return; // Preserve original old fields and matching if too unusual/large to migrate safely.
    if(unique.Add(Identity(e)))p.Own.Add(e);
   }
  }
  foreach(string word in LegacyWords(config.Words)){
   var e=Create(word,Substring,false,true);if(!ValidLiteral(e.Text,1500))return;if(unique.Add(Identity(e)))p.Own.Add(e);
  }
  if(ValidProfile(p)&&FitsStorage(config,p))config.Safety=p;
 }
 public static bool Available(Config c){Ensure(c);return ValidProfile(c.Safety);}
 public static SafetyUserEntry Create(string text,string mode,bool protect,bool enabled){return new SafetyUserEntry{Id=Guid.NewGuid().ToString("N"),Text=text,Mode=mode,Protective=protect,Enabled=enabled};}
 public static SafetyRow[] Rows(Config c){
  if(!Available(c))return new SafetyRow[0];var p=c.Safety;var output=new List<SafetyRow>();
  foreach(var r in catalog.Value){bool v,enabled=!p.Overrides.TryGetValue(r.Id,out v)||v;
   output.Add(new SafetyRow{Id=r.Id,Text=r.Text,Group=r.Group,Language=r.Language,Source=r.Source,Mode=r.Mode,Builtin=true,Protective=true,Enabled=enabled,Active=c.UseSafetyWords&&p.BuiltinEnabled&&GroupEnabled(p,r.Group)&&enabled});
  }
  foreach(var e in p.Own)output.Add(new SafetyRow{Id=e.Id,Text=e.Text,Group="own",Language=Language(e.Text),Source="Own",Mode=e.Mode,Builtin=false,Protective=e.Protective,Enabled=e.Enabled,Active=p.PersonalEnabled&&e.Enabled&&(!e.Protective||c.UseSafetyWords)});
  return output.ToArray();
 }
 public static bool Toggle(Config c,string id,bool enabled){
  var p=c.Safety;if(!ValidProfile(p))return false;if(catalog.Value.Any(x=>x.Id==id)){if(enabled)p.Overrides.Remove(id);else p.Overrides[id]=false;p.Touch();return true;}
  var e=p.Own.FirstOrDefault(x=>x.Id==id);if(e==null)return false;e.Enabled=enabled;p.Touch();return true;
 }
 public static SafetyUserEntry FindOwn(Config c,string id){return c.Safety==null?null:c.Safety.Own.FirstOrDefault(x=>x.Id==id);}
 public static bool DeleteOwn(Config c,string id){var e=FindOwn(c,id);if(e==null)return false;c.Safety.Own.Remove(e);c.Safety.Touch();return true;}
 static bool DuplicateOwn(IEnumerable<SafetyUserEntry> own,string text,string mode,bool protective,string except){
  return own.Any(x=>x.Id!=except&&x.Protective==protective&&x.Mode==mode&&string.Equals(x.Text,text,StringComparison.OrdinalIgnoreCase));
 }
 public static string ChangeOwn(Config c,string id,string text,string mode,bool protect,bool enabled){
  if(!Available(c))return "Прежний список сохранён. Новая структура недоступна.";
  text=(text??"").Trim();if(mode!=Whole&&mode!=Substring&&mode!=LegacyWhole||!ValidLiteral(text,mode==Whole?MaxText:1500))return "Введите видимое слово или фразу не длиннее "+MaxText+" символов.";
  var p=c.Safety;var old=id==null?null:FindOwn(c,id);
  if(id!=null&&old==null)return "Запись не найдена.";
  if(DuplicateOwn(p.Own,text,mode,protect,id))return "Такая своя запись уже есть.";
  if((old==null&&p.Own.Count>=MaxOwn)||CharCount(p.Own)-(old==null?0:old.Text.Length)+text.Length>MaxOwnChars)return "Достигнут предел словаря. Удалите ненужные записи.";
  var candidate=p.Own.ToList();if(old==null)candidate.Add(Create(text,mode,protect,enabled));else candidate[candidate.IndexOf(old)]=new SafetyUserEntry{Id=old.Id,Text=text,Mode=mode,Protective=protect,Enabled=enabled};
  if(!FitsStorage(c,p.WithOwn(candidate)))return "Файл настроек слишком велик. Удалите ненужные записи.";
  p.Own=candidate;p.Touch();return null;
 }
 public static SafetyImportResult PreviewImport(Config c,IEnumerable<SafetyUserEntry> entries){
  var r=new SafetyImportResult();if(!Available(c))return r;
  var p=c.Safety;var used=new HashSet<string>(p.Own.Select(Identity),StringComparer.OrdinalIgnoreCase);int chars=CharCount(p.Own);
  foreach(var item in entries){
   if(item==null||!new[]{Whole,Substring,LegacyWhole}.Contains(item.Mode)||!ValidLiteral((item.Text??"").Trim(),item.Mode==Whole?MaxText:1500)){r.Invalid++;continue;}
   var e=Create(item.Text.Trim(),item.Mode,item.Protective,item.Enabled);if(!used.Add(Identity(e))){r.Duplicate++;continue;}
   if(p.Own.Count+r.Items.Count>=MaxOwn||chars+e.Text.Length>MaxOwnChars){r.Excess++;continue;}r.Items.Add(e);chars+=e.Text.Length;
  }if(r.Items.Count>0&&!FitsStorage(c,p.WithOwn(p.Own.Concat(r.Items).ToList()))){r.Excess+=r.Items.Count;r.Items.Clear();}return r;
 }
 public static int CommitImport(Config c,SafetyImportResult preview){var final=PreviewImport(c,preview.Items);if(final.Items.Count>0){c.Safety.Own=c.Safety.Own.Concat(final.Items).ToList();c.Safety.Touch();}return final.Items.Count;}
 public static SafetyTransfer ExportOwn(Config c){var result=new SafetyTransfer();if(Available(c))result.Entries=c.Safety.Own.Select(e=>Create(e.Text,e.Mode,e.Protective,e.Enabled)).ToList();return result;}
 static readonly Dictionary<char,string> latin=new Dictionary<char,string>{{'а',"a"},{'б',"b"},{'в',"v"},{'г',"g"},{'д',"d"},{'е',"e"},{'ё',"yo"},{'ж',"zh"},{'з',"z"},{'и',"i"},{'й',"y"},{'к',"k"},{'л',"l"},{'м',"m"},{'н',"n"},{'о',"o"},{'п',"p"},{'р',"r"},{'с',"s"},{'т',"t"},{'у',"u"},{'ф',"f"},{'х',"kh"},{'ц',"ts"},{'ч',"ch"},{'ш',"sh"},{'щ',"shch"},{'ъ',""},{'ы',"y"},{'ь',""},{'э',"e"},{'ю',"yu"},{'я',"ya"}};
 public static string Transliterate(string text){var b=new StringBuilder();foreach(char c in (text??"").ToLowerInvariant()){string part;if(latin.TryGetValue(c,out part))b.Append(part);else b.Append(c);}return b.ToString();}
 public static bool Search(SafetyRow row,string query){query=(query??"").Trim();if(query=="")return true;if(row.Text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)return true;var q=Transliterate(query);return q.Length>0&&Transliterate(row.Text).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0;}
 // No untrusted regex. Only migrated exact-mode text uses the old escaped-expression semantics.
 sealed class Node{public Dictionary<char,Node> Next=new Dictionary<char,Node>();public Node Fail;public List<SafetyRow> Out=new List<SafetyRow>();}
 sealed class Compiled {
  readonly Node wholeRoot,substringRoot;readonly SafetyRow[] substringFallback,wholeFallback,legacy;readonly Regex legacyPattern;
  readonly Dictionary<string,int> substringOrder=new Dictionary<string,int>(StringComparer.Ordinal);
  static bool WordAt(string text,int index){if(index<0||index>=text.Length)return false;if(text[index]=='_')return true;if(char.IsLowSurrogate(text[index])&&index>0&&char.IsHighSurrogate(text[index-1]))index--;
   UnicodeCategory cat=CharUnicodeInfo.GetUnicodeCategory(text,index);return cat==UnicodeCategory.UppercaseLetter||cat==UnicodeCategory.LowercaseLetter||cat==UnicodeCategory.TitlecaseLetter||cat==UnicodeCategory.ModifierLetter||cat==UnicodeCategory.OtherLetter||cat==UnicodeCategory.NonSpacingMark||cat==UnicodeCategory.SpacingCombiningMark||cat==UnicodeCategory.EnclosingMark||cat==UnicodeCategory.DecimalDigitNumber||cat==UnicodeCategory.LetterNumber||cat==UnicodeCategory.OtherNumber;
  }
  static bool WholeAt(string text,int at,int len){return !WordAt(text,at-1)&&!WordAt(text,at+len);}
  static Node BuildTrie(IEnumerable<SafetyRow> rows){
   var root=new Node();
   foreach(var row in rows){Node n=root;foreach(char ch in row.Text){char key=char.ToUpperInvariant(ch);Node child;if(!n.Next.TryGetValue(key,out child))n.Next[key]=child=new Node();n=child;}n.Out.Add(row);}
   root.Fail=root;var q=new Queue<Node>();foreach(Node n in root.Next.Values){n.Fail=root;q.Enqueue(n);}
   while(q.Count>0){Node n=q.Dequeue();foreach(var edge in n.Next){Node child=edge.Value;Node f=n.Fail;while(f!=root&&!f.Next.ContainsKey(edge.Key))f=f.Fail;Node target;child.Fail=f.Next.TryGetValue(edge.Key,out target)&&target!=child?target:root;child.Out.AddRange(child.Fail.Out);q.Enqueue(child);}}
   return root;
  }
  public Compiled(IEnumerable<SafetyRow> source){
   var rows=source.Where(x=>x.Active).ToArray();
   var subs=rows.Where(x=>x.Mode==Substring).ToArray();for(int i=0;i<subs.Length;i++)substringOrder[subs[i].Id]=i;
   legacy=rows.Where(x=>x.Mode==LegacyWhole).ToArray();
   if(legacy.Length>0)legacyPattern=new Regex(@"(?<![\p{L}\p{M}\p{N}_])(?:"+string.Join("|",legacy.Select(x=>Regex.Escape(x.Text)))+@")(?![\p{L}\p{M}\p{N}_])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
   substringFallback=subs.Where(x=>x.Text.Any(char.IsSurrogate)).ToArray();wholeFallback=rows.Where(x=>x.Mode==Whole&&x.Text.Any(char.IsSurrogate)).ToArray();
   substringRoot=BuildTrie(subs.Where(x=>!x.Text.Any(char.IsSurrogate)));
   wholeRoot=BuildTrie(rows.Where(x=>x.Mode==Whole&&!x.Text.Any(char.IsSurrogate)));
  }
  SafetyRow FirstSubstring(string text){
   // Legacy substring semantics: OrdinalIgnoreCase anywhere, first active user entry
   // takes precedence, independent of where in the phrase the match occurs.
   if(substringOrder.Count==0)return null;SafetyRow best=null;int rank=int.MaxValue;Node n=substringRoot;
   for(int i=0;i<text.Length&&rank!=0;i++){char k=char.ToUpperInvariant(text[i]);while(n!=substringRoot&&!n.Next.ContainsKey(k))n=n.Fail;Node child;n=n.Next.TryGetValue(k,out child)?child:substringRoot;
    foreach(var row in n.Out){int ri=substringOrder[row.Id],start=i+1-row.Text.Length;if(ri<rank&&start>=0&&string.Compare(text,start,row.Text,0,row.Text.Length,StringComparison.OrdinalIgnoreCase)==0){best=row;rank=ri;}}
   }
   foreach(var row in substringFallback){int ri=substringOrder[row.Id];if(ri<rank&&text.IndexOf(row.Text,StringComparison.OrdinalIgnoreCase)>=0){best=row;rank=ri;if(rank==0)break;}}
   return best;
  }
  public SafetyRow Match(string text){
   var substring=FirstSubstring(text);if(substring!=null)return substring;
   if(legacyPattern!=null){var m=legacyPattern.Match(text);if(m.Success)return legacy.FirstOrDefault(r=>string.Equals(r.Text,m.Value,StringComparison.OrdinalIgnoreCase))??new SafetyRow{Text=m.Value,Group="own",Source="Own",Mode=LegacyWhole};}
   foreach(var row in wholeFallback){int from=0;while(from<text.Length){int a=text.IndexOf(row.Text,from,StringComparison.OrdinalIgnoreCase);if(a<0)break;if(WholeAt(text,a,row.Text.Length))return row;from=a+1;}}
   Node n=wholeRoot;for(int i=0;i<text.Length;i++){char k=char.ToUpperInvariant(text[i]);while(n!=wholeRoot&&!n.Next.ContainsKey(k))n=n.Fail;Node child;n=n.Next.TryGetValue(k,out child)?child:wholeRoot;
    foreach(var row in n.Out){int start=i+1-row.Text.Length;if(start>=0&&WholeAt(text,start,row.Text.Length)&&string.Compare(text,start,row.Text,0,row.Text.Length,StringComparison.OrdinalIgnoreCase)==0)return row;}
   }return null;
  }
 }
 sealed class Cache{public int Revision=-1;public bool Global,Valid;public Compiled Matcher;}
 static readonly ConditionalWeakTable<SafetyProfile,Cache> cache=new ConditionalWeakTable<SafetyProfile,Cache>();
 public static SafetyRow Match(Config config,string text,out bool supported){
  supported=false;if(config.Safety==null)return null;var p=config.Safety;var c=cache.GetValue(p,_=>new Cache());
  lock(c){if(c.Revision!=p.Revision||c.Matcher==null||c.Global!=config.UseSafetyWords){c.Revision=p.Revision;c.Global=config.UseSafetyWords;c.Valid=ValidProfile(p);c.Matcher=c.Valid?new Compiled(Rows(config)):null;}supported=c.Valid;return c.Valid?c.Matcher.Match(text??""):null;}
 }
}
}
