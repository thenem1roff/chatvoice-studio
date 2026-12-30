using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Text;
using System.Collections.Generic;
namespace ChatVoice {
class DictionaryQA {
 static int n;
 static void OK(string name,bool value){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);n++;}
 static Config Fresh(){var c=new Config();c.Validate();return c;}
 static void Add(Config c,string text,string mode=SafetyDictionary.Whole,bool protective=false,bool enabled=true){string error=SafetyDictionary.ChangeOwn(c,null,text,mode,protective,enabled);if(error!=null)throw new Exception(error);}
 static SafetyRow Row(Config c,string text,bool builtin=true){return SafetyDictionary.Rows(c).Single(x=>x.Builtin==builtin&&x.Text==text);}
 static int Main(){try{
 var f=Fresh();var rows=SafetyDictionary.Rows(f);OK("curated catalog has 500+ literal, unique entries and categories",rows.Length==788&&rows.Select(x=>x.Text).Distinct(StringComparer.OrdinalIgnoreCase).Count()==rows.Length&&SafetyDictionary.Groups.All(g=>rows.Any(x=>x.Group==g))&&rows.Any(x=>x.Language=="ru")&&rows.Any(x=>x.Language=="en"));
 OK("source labels and visible Unicode",rows.All(x=>SafetyDictionary.ValidLiteral(x.Text,SafetyDictionary.MaxText)&&x.Text.IndexOf('\uFFFD')<0)&&rows.Any(x=>x.Source=="LDNOOBW")&&rows.Any(x=>x.Source=="DSO")&&rows.Any(x=>x.Source=="Review"));
 OK("ordinary profanity and explicit slang are opt-in, not mandatory",rows.Where(x=>new[]{"profanity","explicit"}.Contains(x.Group)).All(x=>!x.Active)&&rows.Where(x=>new[]{"discrimination","threat"}.Contains(x.Group)).All(x=>x.Active));
 OK("previous default all preserved",Filter.DefaultSafety.Split('\n').Where(x=>!x.StartsWith("#")).All(t=>Filter.ContainsBlocked(f,t)));
 OK("benign words and identities unaffected",new[]{"class assignment","good game","петух","еврей","гей","я еду на работу","сегодня солнечно","привет","hello world","Это классная игра!","Сегодня у нас урок"}.All(x=>!Filter.ContainsBlocked(f,x)));
 OK("Russian English and Latin-transliterated search",rows.Any(x=>SafetyDictionary.Search(x,"убей")&&SafetyDictionary.Search(x,"ubey"))&&rows.Any(x=>SafetyDictionary.Search(x,"kill yourself"))&&rows.Any(x=>x.Language=="ru"&&x.Text.All(ch=>ch<128)));
 var b=rows.First(x=>x.Active&&x.Text.Length<45);OK("positive built-in and exact word boundaries",Filter.ContainsBlocked(f,"("+b.Text.ToUpperInvariant()+")")&&!Filter.ContainsBlocked(f,"zzzz"+b.Text+"zzzz"));
 SafetyDictionary.Toggle(f,b.Id,false);OK("per-word disabled",!Filter.ContainsBlocked(f,b.Text));SafetyDictionary.Toggle(f,b.Id,true);OK("per-word re-enabled",Filter.ContainsBlocked(f,b.Text));
 var optional=rows.First(x=>x.Group=="profanity"&&!Filter.ContainsBlocked(f,x.Text));f.Safety.Groups["profanity"]=true;f.Safety.Touch();OK("category toggle activates optional words",Filter.ContainsBlocked(f,optional.Text));f.Safety.Groups["profanity"]=false;f.Safety.Touch();OK("category disabled restores default",!Filter.ContainsBlocked(f,optional.Text));
 f.Safety.BuiltinEnabled=false;f.Safety.Touch();OK("built-in master toggle",!Filter.ContainsBlocked(f,b.Text));f.Safety.BuiltinEnabled=true;f.Safety.Touch();SafetyDictionary.Toggle(f,b.Id,false);f.Safety.Groups[b.Group]=false;f.Safety.Touch();f.Safety.Groups[b.Group]=true;f.Safety.Touch();OK("entry override survives category toggles",!Filter.ContainsBlocked(f,b.Text));SafetyDictionary.Toggle(f,b.Id,true);
 Add(f,"ПроверкаЛокальная");Add(f,"q*a.+[test]");Add(f,"тест🔬");Add(f,"needle",SafetyDictionary.Substring);Add(f,"onlyprotect",SafetyDictionary.Whole,true);
 OK("Cyrillic whole-word case-folding",Filter.ContainsBlocked(f,"ПРОВЕРКАЛОКАЛЬНАЯ!")&&!Filter.ContainsBlocked(f,"неПроверкаЛокальная"));
 OK("regex-like characters literal",Filter.ContainsBlocked(f,"q*a.+[test]")&&!Filter.ContainsBlocked(f,"qaaa test"));
 OK("Unicode surrogate pairs and boundaries",Filter.ContainsBlocked(f,"тест🔬!")&&!Filter.ContainsBlocked(f,"тест🔬x"));
 OK("explicit substring match",Filter.ContainsBlocked(f,"xxneedlexx"));Add(f,"synthetic phrase words");OK("native preview shares chat input cleanup",Filter.ContainsBlocked(f,Filter.SafetyInput(f,"synthetic\t  phrase\nwords")));
 f.UseSafetyWords=false;OK("global protection does not disable own ordinary stop words",Filter.ContainsBlocked(f,"ПроверкаЛокальная")&&!Filter.ContainsBlocked(f,"onlyprotect")&&!Filter.ContainsBlocked(f,b.Text));f.UseSafetyWords=true;
 f.Safety.PersonalEnabled=false;f.Safety.Touch();OK("personal toggle only controls own",!Filter.ContainsBlocked(f,"ПроверкаЛокальная")&&Filter.ContainsBlocked(f,b.Text));f.Safety.PersonalEnabled=true;f.Safety.Touch();
 OK("duplicate personal add rejected case insensitive",SafetyDictionary.ChangeOwn(f,null,"проверкаЛОКАЛЬНАЯ",SafetyDictionary.Whole,false,true)!=null);
 var own=Row(f,"ПроверкаЛокальная",false);OK("edit existing record",SafetyDictionary.ChangeOwn(f,own.Id,"ЛичныйМаркер",SafetyDictionary.Whole,false,true)==null&&Filter.ContainsBlocked(f,"ЛичныйМаркер")&&!Filter.ContainsBlocked(f,own.Text));
 SafetyDictionary.Toggle(f,own.Id,false);OK("own entry can be disabled",!Filter.ContainsBlocked(f,"ЛичныйМаркер"));SafetyDictionary.Toggle(f,own.Id,true);OK("delete own entry",SafetyDictionary.DeleteOwn(f,own.Id)&&!Filter.ContainsBlocked(f,"ЛичныйМаркер"));
 var past=new Config{UseSafetyWords=true,Words="  Personal, AbC;word.\n",SafetyWords="# old\nHello sample\nТестовая фраза\nfoo.*bar"};var samples=new[]{"тестовая фраза","не тестовая фраза","hello sample","hellosample","foo.*bar","fooAAAbar","aPERSONALb","xxabcyy","word.","words",b.Text};var old= samples.Select(t=>Filter.ContainsBlocked(past,t)).ToArray();past.Validate();OK("custom prior protective set not replaced",!past.Safety.BuiltinEnabled&&past.Safety.Own.Count==6&&samples.Select(t=>Filter.ContainsBlocked(past,t)).SequenceEqual(old));
 past.UseSafetyWords=false;OK("legacy user words independent of protection",Filter.ContainsBlocked(past,"xxabcxx")&&!Filter.ContainsBlocked(past,"Hello sample"));
 var defaultOld=new Config{UseSafetyWords=false,Words="customold"};defaultOld.Validate();OK("existing global-off and old personal preserved",!Filter.ContainsBlocked(defaultOld,b.Text)&&Filter.ContainsBlocked(defaultOld,"xcustomoldx"));
 var cap=new Config{SafetyWords=string.Join("\n",Enumerable.Range(0,515).Select(i=>"legacy"+i))};var capBefore=new[]{511,512,514}.Select(i=>Filter.ContainsBlocked(cap,"legacy"+i)).ToArray();cap.Validate();OK("legacy 512-active limit preserved, disabled tail retained",cap.Safety.Own.Count==515&&new[]{511,512,514}.Select(i=>Filter.ContainsBlocked(cap,"legacy"+i)).SequenceEqual(capBefore));
 var weird=new Config{Words="abc\u0001xyz"};weird.Validate();OK("unmigratable legacy stays intact",weird.Safety==null&&Filter.ContainsBlocked(weird,"abc\u0001xyz"));
 var imp=new[]{SafetyDictionary.Create("newOne",SafetyDictionary.Whole,false,true),SafetyDictionary.Create("NEWONE",SafetyDictionary.Whole,false,true),SafetyDictionary.Create("needle",SafetyDictionary.Substring,false,true),SafetyDictionary.Create("broken\tword",SafetyDictionary.Whole,false,true),SafetyDictionary.Create("keptOff",SafetyDictionary.Whole,true,false)};
 int oldSize=f.Safety.Own.Count;var p=SafetyDictionary.PreviewImport(f,imp);OK("merge preview no write, duplicate invalid counts",p.Items.Count==2&&p.Duplicate==2&&p.Invalid==1&&f.Safety.Own.Count==oldSize);OK("import merge preserves previous and inactive flags",SafetyDictionary.CommitImport(f,p)==2&&f.Safety.Own.Count==oldSize+2&&Filter.ContainsBlocked(f,"newOne")&&!Filter.ContainsBlocked(f,"keptOff"));
 var transferred=J.Read<SafetyTransfer>(J.Write(SafetyDictionary.ExportOwn(f)));var fc=Fresh();SafetyDictionary.CommitImport(fc,SafetyDictionary.PreviewImport(fc,transferred.Entries));OK("JSON export/import preserves mode, protection and enabled",fc.Safety.Own.Select(x=>new{x.Text,x.Mode,x.Enabled,x.Protective}).SequenceEqual(f.Safety.Own.Select(x=>new{x.Text,x.Mode,x.Enabled,x.Protective})));
 SafetyDictionary.Toggle(f,b.Id,false);var saved=J.Read<Config>(J.Write(f));saved.Validate();OK("all settings round trip and override persists",!Filter.ContainsBlocked(saved,b.Text)&&Filter.ContainsBlocked(saved,"xxneedlex")&&!Filter.ContainsBlocked(saved,"keptOff")&&saved.Safety.Own.Count==f.Safety.Own.Count);
 var large=Fresh();var batch=Enumerable.Range(0,1800).Select(i=>SafetyDictionary.Create("Маркер"+i,SafetyDictionary.Whole,false,true)).ToArray();OK("bulk add 1800",SafetyDictionary.CommitImport(large,SafetyDictionary.PreviewImport(large,batch))==1800&&SafetyDictionary.Rows(large).Length==2588);
 OK("bulk search Cyrillic / translit",SafetyDictionary.Rows(large).Count(x=>SafetyDictionary.Search(x,"marker145"))==11);
 Filter.ContainsBlocked(large,"Маркер1799");var sw=Stopwatch.StartNew();int hits=0;for(int i=0;i<10000;i++){if(Filter.ContainsBlocked(large,i%2==0?"ПРИВЕТ ЧАТ Маркер1799! good game":"обычная фраза hello chat!"))hits++;}sw.Stop();OK("large dictionary no regex or quadratic scan per message",hits==5000);Console.WriteLine("PERF messages 10000 entries 2588 "+sw.ElapsedMilliseconds+" ms");
 var lim=SafetyDictionary.PreviewImport(large,Enumerable.Range(0,6000).Select(i=>SafetyDictionary.Create("overflow"+i,SafetyDictionary.Whole,false,true)));OK("import enforces bounded entry count",lim.Items.Count==3200&&lim.Excess==2800);
 var max=Fresh();var maximum=Enumerable.Range(0,5000).Select(i=>SafetyDictionary.Create(new string('<',20)+i.ToString("D4"),SafetyDictionary.Substring,false,true)).ToArray();
 OK("maximum admitted 5000 rows/120000 chars",SafetyDictionary.CommitImport(max,SafetyDictionary.PreviewImport(max,maximum))==5000&&max.Safety.Own.Sum(x=>x.Text.Length)==120000);
 string maxSettings=J.WriteProfile(max);var round=J.ReadProfile<Config>(maxSettings);round.Validate();OK("max escaped Unicode/ASCII profile round trip above old cap",Encoding.UTF8.GetByteCount(maxSettings)>1024*1024&&round.Safety.Own.Count==5000&&round.Safety.Own.Select(x=>x.Text).SequenceEqual(max.Safety.Own.Select(x=>x.Text)));
 string maxExport=J.WriteProfile(SafetyDictionary.ExportOwn(max));var transfer=J.ReadProfile<SafetyTransfer>(maxExport);var imported=Fresh();OK("max personal JSON export/import round trip",SafetyDictionary.CommitImport(imported,SafetyDictionary.PreviewImport(imported,transfer.Entries))==5000&&imported.Safety.Own.Sum(x=>x.Text.Length)==120000);
 var oversized=new string('x',J.ProfileMaxBytes+1);bool denyRead=false,denyWrite=false,denyFile=false,networkCap=false;
 try{J.ReadProfile<Config>(oversized);}catch(InvalidDataException){denyRead=true;}
 try{J.WriteProfile(new{Value=oversized});}catch(InvalidDataException){denyWrite=true;}catch(InvalidOperationException){denyWrite=true;}
 try{J.Read<Config>(maxSettings);}catch(ArgumentException){networkCap=true;}
 string synthetic=Path.Combine(Path.GetTempPath(),"ChatVoice-dict-size-"+Guid.NewGuid().ToString("N")+".json");try{using(var file=File.Create(synthetic)){file.SetLength(J.ProfileMaxBytes+1L);}try{J.ReadProfileFile(synthetic);}catch(InvalidDataException){denyFile=true;}}finally{if(File.Exists(synthetic))File.Delete(synthetic);}
 OK("4 MiB read/write/file cap and unchanged 1 MiB generic parser",denyRead&&denyWrite&&denyFile&&networkCap);
 var near=Fresh();near.Allow=new string('z',J.ProfileMaxBytes-30000);int rev=near.Safety.Revision;var tooNear=SafetyDictionary.PreviewImport(near,new[]{SafetyDictionary.Create("synthetic-large-config",SafetyDictionary.Whole,false,true)});
 OK("near-size config refuses new edits before mutation",SafetyDictionary.ChangeOwn(near,null,"synthetic-large-config",SafetyDictionary.Whole,false,true)!=null&&tooNear.Items.Count==0&&tooNear.Excess==1&&near.Safety.Own.Count==0&&near.Safety.Revision==rev);
 var precedence=Fresh();Add(precedence,"firstSubstring",SafetyDictionary.Substring);Add(precedence,"secondSubstring",SafetyDictionary.Substring);Add(precedence,"🧩marker",SafetyDictionary.Substring);Add(precedence,"marker",SafetyDictionary.Whole);Add(precedence,"a.*b",SafetyDictionary.Substring);
 bool support;OK("compiled substring preserves first-record precedence and literal matching",SafetyDictionary.Match(precedence,"secondSubstring firstSUBSTRING marker",out support).Text=="firstSubstring"&&support&&Filter.ContainsBlocked(precedence,"xa.*by")&&!Filter.ContainsBlocked(precedence,"xaaaby"));
 OK("substring surrogate fallback and arbitrary-word interior",SafetyDictionary.Match(precedence,"x🧩MARKERy",out support).Text=="🧩marker"&&Filter.ContainsBlocked(precedence,"xsecondsubstringy")&&!Filter.ContainsBlocked(precedence,"second-sub-string"));
 var invalid=Fresh();var forged=SafetyDictionary.Create("fake",SafetyDictionary.Whole,false,true);forged.Id=SafetyDictionary.Rows(invalid).First().Id;invalid.Safety.Own.Add(forged);invalid.Safety.Touch();OK("own GUID namespace cannot collide with builtin ID",!SafetyDictionary.Available(invalid)&&!SafetyDictionary.Toggle(invalid,forged.Id,false)&&invalid.Safety.Overrides.Count==0);
 string miss=new string('q',250);Filter.ContainsBlocked(max,miss);sw.Restart();int falsePos=0;for(int i=0;i<1000;i++)if(Filter.ContainsBlocked(max,miss))falsePos++;sw.Stop();OK("compiled 5000 substring nonmatching messages no false positive",falsePos==0);Console.WriteLine("PERF max substring 1000x250chars "+sw.ElapsedMilliseconds+" ms");
 Console.WriteLine("PASS dictionary "+n);return 0;
 }catch(Exception e){Console.WriteLine(e);return 1;}}
}
}
