using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ChatVoice {
public partial class MainWin {
 static readonly string[] modelNames={"Supertonic · CPU","Qwen3 · GPU · Q4 (быстрее)","Qwen3 · GPU · Q8 (качество)","Windows · системный голос","Яндекс SpeechKit · облако"};
 bool extraVoice, previewReady, hasYandexKey;
 const string modelLabel="Модель озвучки";
 ComboBox modelPick; Button extraToggle;
 string ActiveModel(){return modelNames[c.Provider=="Qwen3 GPU"?(c.QwenQuant=="Q8_0"?2:1):c.Provider=="Windows"?3:c.Provider=="Yandex"?4:0];}
 void RedrawVoice(string focus){UI(()=>{if(nav.SelectedIndex!=2)return;DrawPage();var control=flow.Controls.Cast<Control>().FirstOrDefault(x=>x.AccessibleName==focus);if(control!=null)control.Focus();});}
 void PickModel(string value){
  int i=Array.IndexOf(modelNames,value);if(i<0||ActiveModel()==value)return;
  string provider=i==0?"Supertonic":i<3?"Qwen3 GPU":i==3?"Windows":"Yandex";
  if(qwenOperation!=null){modelPick.SelectedItem=ActiveModel();return;}
  if(c.Provider!=provider&&(provider=="Qwen3 GPU"||provider=="Supertonic"&&c.Backup=="Yandex"))c.Backup="Нет";
  eng.Skip();QwenTts.RequestUnload();c.Provider=provider;if(i==1||i==2)c.QwenQuant=i==2?"Q8_0":"Q4_K_M";
  qwenNote="";extraVoice=false;RedrawVoice(modelLabel);
 }
 void Voices(){
  previewReady=true;hasYandexKey=false;modelPick=Select(modelLabel,modelNames,ActiveModel(),PickModel);modelPick.Enabled=qwenOperation==null;
  if(c.Provider=="Qwen3 GPU")QwenPage();
  else if(c.Provider=="Supertonic")SupertonicVoice(false);
  else if(c.Provider=="Windows"){
   const string system="Системный по умолчанию";var options=new List<string>{system};try{options.AddRange(Sys.Voices());}catch{}
   Select("Голос",options,string.IsNullOrEmpty(c.SystemVoice)?system:c.SystemVoice,x=>c.SystemVoice=x==system?"":x);
   L("Использует голоса, установленные в Windows. Интернет не нужен.");
  }else if(c.Provider=="Yandex"){
   Select("Голос",new[]{"marina","filipp","jane","ermil","omazh","zahar","john"},c.YandexVoice,x=>{c.YandexVoice=x;c.YandexLang=x=="john"?"en-US":"ru-RU";c.YandexEmotion="";RedrawVoice("Голос");});
   try{hasYandexKey=!string.IsNullOrEmpty(Vault.Get("Yandex"));}catch{}
   bool key=hasYandexKey;previewReady=key&&c.DailyLimit>0&&c.MonthlyLimit>0;
   L(!key?"Нужен ключ SpeechKit.":c.DailyLimit==0||c.MonthlyLimit==0?"Ключ сохранён. Платная озвучка заблокирована нулевым лимитом.":"Ключ сохранён. Синтез через интернет расходует ваш лимит.");
   var yr=Row();if(!key)Accent(Btn(yr,"Добавить ключ",EditYandexKey));var limits=Btn(yr,"Лимиты расходов",()=>Open(10));if(key&&!previewReady)Accent(limits);
  }
  var listen=Row();var preview=Btn(listen,"Послушать фразу",Test);preview.Enabled=previewReady;if(previewReady)Accent(preview);notice=L("");notice.Visible=false;
  extraToggle=Btn(Row(),extraVoice?"▾ Скрыть настройки":"▸ Дополнительные настройки",()=>{extraVoice=!extraVoice;DrawPage();extraToggle.Focus();});
  if(!extraVoice)return;
  if(c.Provider=="Qwen3 GPU"&&qwenOperation!=null){L("Параметры GPU доступны после окончания операции.");return;}
  if(c.Provider=="Qwen3 GPU")QwenTools();
  if(c.Provider=="Supertonic")SupertonicTools();
  if(c.Provider=="Windows")L("Русский голос можно добавить в компонентах речи Windows. В списке доступны только голоса SAPI.");
  if(c.Provider=="Yandex"){
   var styles=Speech.YStyles(c.YandexVoice);if(styles.Length>0)Select("Амплуа (пусто = по умолчанию)",new[]{""}.Concat(styles),c.YandexEmotion,x=>c.YandexEmotion=x);
   if(hasYandexKey){var keys=Row();Btn(keys,"Ввести / заменить ключ",EditYandexKey);Btn(keys,"Удалить ключ",()=>{if(MessageBox.Show(this,"Удалить сохранённый ключ SpeechKit?","Яндекс SpeechKit",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes){Vault.Set("Yandex","");DrawPage();Say("Ключ удалён.");}});}
  }
  L("Общие параметры",true);Num("Скорость речи, %",c.Speed,50,175,x=>c.Speed=x);
  Select("Резерв при сбое до начала звука",c.Provider=="Qwen3 GPU"?new[]{"Нет","Supertonic","Windows"}:new[]{"Нет","Supertonic","Windows","Yandex"},c.Backup,x=>{c.Backup=x;RedrawVoice("Резерв при сбое до начала звука");});
  if(c.Backup=="Supertonic"&&c.Provider!="Supertonic"){L("Резервный Supertonic",true);SupertonicVoice(true);SupertonicTools();}
 }
 Button[] VoiceButtons(){return flow.Controls.OfType<FlowLayoutPanel>().SelectMany(r=>r.Controls.OfType<Button>()).ToArray();}
 void CheckVoiceSwitchQA(string[] args,string evidence){
  var old=Size;int oldSpeed=c.Speed;string oldSystem=c.SystemVoice;int oldNeural=c.NeuralVoice;string oldBackup=c.Backup,oldQuant=c.QwenQuant;bool oldExtra=extraVoice;
  try{
   foreach(var size in new[]{new Size(850,590),new Size(1040,746)}){
    Size=size;PerformLayout();for(int i=0;i<modelNames.Length;i++){
     var picker=modelPick;picker.Focus();picker.SelectedIndex=i;
     // Ask the real WinForms control to process the native committed-selection notification.
     SendMessage(picker.Parent.Handle,0x111,(IntPtr)(9<<16),picker.Handle);Application.DoEvents();
     var saved=J.LoadProfile(Paths.FileOf("settings.json"),()=>new Config());
     if(ActiveModel()!=modelNames[i]||modelPick.SelectedItem.ToString()!=modelNames[i]||eng.C.Provider!=c.Provider||saved.Provider!=c.Provider||saved.QwenQuant!=c.QwenQuant||!modelPick.Focused)throw new Exception("model picker "+i);
     var fields=flow.Controls.OfType<ComboBox>().ToArray();if(fields.Length<2||fields[0]!=modelPick||fields[1].AccessibleName!="Голос"||fields[1].Top<modelPick.Bottom)throw new Exception("voice picker order");
     if(VoiceButtons().Count(x=>x.Text=="Послушать фразу")!=1||VoiceButtons().Any(x=>x.Text=="Разгрузить GPU")||qwenOperation!=null||QwenTts.GpuName!="")throw new Exception("implicit setup or duplicate voice action");
     if(c.Provider=="Qwen3 GPU"&&(!VoiceButtons().Any(x=>x.Text=="Импортировать голос")||!VoiceButtons().Any(x=>x.Text=="Голоса с GitHub")))throw new Exception("missing import");
     if(c.Provider!="Qwen3 GPU"&&VoiceButtons().Any(x=>x.Text.Contains("GPU")||x.Text=="Импортировать голос"))throw new Exception("foreign actions");
     if(i==4){extraToggle.PerformClick();if(VoiceButtons().Count(x=>x.Text.Contains("ключ"))!=1||VoiceButtons().Any(x=>x.Text=="Удалить ключ"))throw new Exception("duplicate/missing-key actions");extraToggle.PerformClick();}
     if(i==2){using(var pending=new CancellationTokenSource()){qwenOperation=pending;try{DrawPage();PickModel(modelNames[0]);if(modelPick.Enabled||flow.Controls.OfType<ComboBox>().ElementAt(1).Enabled||pending.IsCancellationRequested||!VoiceButtons().Any(b=>b.Text=="Отменить операцию"&&b.Enabled))throw new Exception("in-flight operation disturbed");}finally{qwenOperation=null;DrawPage();}}}
     if(i==1){Snapshot(evidence,size.Width==850?"ChatVoice-qwen-compact.png":"ChatVoice-qwen.png");extraToggle.PerformClick();if(!VoiceButtons().Any(x=>x.Text=="Разгрузить GPU")||!VoiceButtons().Any(x=>x.Text=="Проверить GPU")||flow.Controls.OfType<ComboBox>().Any(z=>z.Items.Contains("Нет")&&z.Items.Contains("Yandex")))throw new Exception("GPU settings");extraToggle.PerformClick();}
     var focus=flow.Controls.OfType<ComboBox>().ElementAt(1);SelectNextControl(modelPick,true,true,true,false);if(!focus.Focused)throw new Exception("Tab model to voice"); 
    }
   }
   if(c.Speed!=oldSpeed||c.SystemVoice!=oldSystem||c.NeuralVoice!=oldNeural)throw new Exception("voice preferences changed unexpectedly");
   Program.Report(args,"PASS native committed selector: Supertonic, Q4, Q8, Windows, Yandex; immediate engine+disk persistence, unchanged voice settings, keyboard/model focus, collapsed and expanded controls, compact and standard window; no initiated GPU work.");
  }finally{Size=old;c.Provider="Qwen3 GPU";c.QwenQuant=oldQuant;c.Backup=oldBackup;extraVoice=oldExtra;Save();DrawPage();}
 }
 void EditYandexKey(){var val=DialogText("Ключ SpeechKit","Ключ хранится только у текущего пользователя Windows. Не вводите его в чат.","",true);if(!string.IsNullOrEmpty(val)){Vault.Set("Yandex",val);DrawPage();Say("Ключ сохранён.");}}
 void SupertonicVoice(bool backup){
  var choices=new Dictionary<string,string>();foreach(int i in Enumerable.Range(0,10))choices[NeuralPack.VoiceName(i)]=NeuralPack.VoiceName(i);
  foreach(var row in VoiceStore.Installed().Where(z=>z.Available))choices[VoiceCatalog.Label(row.Entry)]=VoiceCatalog.Token(row.Entry.Id);
  string chosen=NeuralPack.VoiceName(c.NeuralVoice);if(Config.ValidNeuralProfileId(c.NeuralVoiceProfile)){var token=VoiceCatalog.Token(c.NeuralVoiceProfile);chosen=choices.FirstOrDefault(z=>z.Value==token).Key??("Недоступен · "+c.NeuralVoiceProfile);if(!choices.ContainsKey(chosen))choices[chosen]=token;}
  Select(backup?"Голос резерва":"Голос",choices.Keys,chosen,x=>{string value=choices[x];string id=VoiceCatalog.DecodeToken(value);if(id!=null)c.NeuralVoiceProfile=id;else{c.NeuralVoiceProfile="";c.NeuralVoice=NeuralPack.VoiceId(c,value);}});
  bool packPresent=NeuralPack.Present();if(!backup)previewReady=packPresent&&c.NeuralTermsAccepted&&!chosen.StartsWith("Недоступен · ",StringComparison.Ordinal);
  L(packPresent?"Голосовой комплект найден · Quality (8 шагов) · без интернета.":"Комплект не найден. Распакуйте приложение вместе с папкой voices.");
  var actions=Row();if(!c.NeuralTermsAccepted)Accent(Btn(actions,"Активировать Supertonic",Terms));Btn(actions,"Дополнительные голоса GitHub",()=>{using(var manager=new VoiceManager(c,Save)){manager.ShowDialog(this);}DrawPage();});
 }
 void SupertonicTools(){
  Select("Язык речи",new[]{"auto","ru","en"},c.NeuralLanguage,x=>c.NeuralLanguage=x);Num("Потоки CPU",c.NeuralThreads,1,4,x=>c.NeuralThreads=x);
  neuralStatus=L("");L("Условия в папке licenses. Укажите на стриме, что чат озвучивает синтетический голос.");
 }
 void QwenPage(){
  var profiles=QwenProfiles.List();var names=new Dictionary<string,string>{{"Не выбран",""}};foreach(var v in profiles.OrderByDescending(x=>x.Id==QwenVoiceCatalog.LocalId(x.Name))){
   string label=v.Id==QwenVoiceCatalog.LocalId(v.Name)?v.Name:v.Name+" · "+v.Id.Substring(0,8);while(names.ContainsKey(label))label+=" · "+v.Id.Substring(0,8);names[label]=v.Id;
  }
  string chosen=names.FirstOrDefault(x=>x.Value==c.QwenProfileId).Key??"Не выбран";if(chosen=="Не выбран"&&!string.IsNullOrEmpty(c.QwenProfileId)){chosen="Недоступен · "+c.QwenProfileId.Substring(0,8);names[chosen]=c.QwenProfileId;}
  var qvoice=Select("Голос",names.Keys,chosen,x=>{if(qwenOperation!=null)return;eng.Skip();c.QwenProfileId=names[x];RedrawVoice("Голос");});qvoice.Enabled=qwenOperation==null;
  bool installed=QwenPack.LooksInstalled(c),hasVoice=profiles.Any(v=>v.Id==c.QwenProfileId);
  previewReady=installed&&hasVoice&&qwenOperation==null;
  L((installed?"Комплект найден; целостность проверяется перед запуском.":"Нужна установка или проверка, недостающие файлы до "+(QwenPack.DownloadBytesFor(c)/1000000000.0).ToString("0.00",CultureInfo.InvariantCulture)+" ГБ.")+(hasVoice?" Голос выбран.":" Скачайте или импортируйте голос."));
  if(QwenProfiles.Problem!=null)L(QwenProfiles.Problem);
  var actions=Row();
  if(!installed)Accent(Btn(actions,"Установить / восстановить…",InstallQwen)).Enabled=qwenOperation==null;
  Btn(actions,"Голоса с GitHub",OpenQwenCatalog).Enabled=qwenOperation==null;
  var import=Btn(actions,"Импортировать голос",ImportQwenVoice);import.Enabled=qwenOperation==null;if(installed&&!hasVoice)Accent(import);
  if(installed&&hasVoice)Btn(actions,"Подготовить GPU (без звука)",PrepareQwen).Enabled=qwenOperation==null;
  if(qwenOperation!=null)L("Смена модели и голоса доступна после завершения или отмены операции.");
  if(qwenOperation!=null)Btn(actions,"Отменить операцию",()=>{if(qwenOperation!=null)qwenOperation.Cancel();});
  qwenProgress=L(qwenNote);qwenProgress.Visible=qwenNote!="";
 }
 void OpenQwenCatalog(){
  StartQwenOperation("Загрузка каталога голосов",async ct=>{
   using(var client=new VoiceCatalogClient()){
    var entries=await QwenVoiceCatalog.Fetch(client,ct);ct.ThrowIfCancellationRequested();
    if(entries.Length==0){qwenNote="В каталоге пока нет голосов.";return;}
    if(nav.SelectedIndex!=2||IsDisposed||Disposing)return;
    string name=Pick("Синтетические голоса Qwen",entries.Select(e=>e.Name).ToArray(),"Скачать и выбрать",this);
    if(name==null){qwenNote="";return;}
    var selected=entries.Single(e=>e.Name==name);qwenNote="Загрузка: "+name;
    string id=await QwenVoiceCatalog.Install(client,selected,ct);ct.ThrowIfCancellationRequested();
    if(IsDisposed||Disposing)return;
    eng.Skip();c.QwenProfileId=id;QwenTts.RequestUnload();Save();qwenNote="Выбран голос: "+name;
   }
  });
 }
 void PrepareQwen(){var snapshot=J.ReadProfile<Config>(J.WriteProfile(c));StartQwenOperation("Подготовка голоса",ct=>QwenTts.Prepare(snapshot,ct));}
 void InstallQwen(){
  var snapshot=J.ReadProfile<Config>(J.WriteProfile(c));if(MessageBox.Show(this,"Проверить комплект и при необходимости загрузить только недостающие или повреждённые файлы (до "+(QwenPack.DownloadBytesFor(snapshot)/1000000000.0).ToString("0.00",CultureInfo.InvariantCulture)+" ГБ)? Исправные файлы сохраняются. Лицензии Apache-2.0, MIT и NVIDIA в папке комплекта.","Установка GPU",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
  eng.Skip();StartQwenOperation("Проверяет комплект",ct=>QwenTts.Maintain(()=>QwenPack.Setup(snapshot,p=>{qwenNote=p.Stage+(p.Total>0?" · "+(p.Completed*100/p.Total)+"%":"");},ct),ct));
 }
 void QwenTools(){
  L("Параметры GPU",true);
  Select("Язык",new[]{"auto","ru","en"},c.QwenLanguage,x=>c.QwenLanguage=x);Select("Запас свободной VRAM, МБ",new[]{"512","1024","1536","2048","3072","4096"},c.QwenReserveMiB.ToString(),x=>{eng.Skip();c.QwenReserveMiB=Int32.Parse(x);QwenTts.RequestUnload();});
  var action=Row();Btn(action,"Проверить GPU",()=>{var snapshot=J.ReadProfile<Config>(J.WriteProfile(c));StartQwenOperation("Проверяет GPU",async ct=>{var g=await Task.Run(()=>QwenGpu.Probe(snapshot.QwenReserveMiB,snapshot.QwenQuant),ct);qwenNote=g.Name+" · доступно "+g.FreeMiB+"/"+g.TotalMiB+" МБ · compute capability "+g.Capability;});});
  Btn(action,"Разгрузить GPU",()=>{eng.Skip();if(qwenOperation!=null)qwenOperation.Cancel();QwenTts.RequestUnload();qwenNote="Модель загрузится при следующей фразе.";});qwenStatus=L("");
  string root;try{root=QwenPack.RootFor(c);}catch{root="Выберите локальную папку NTFS.";}L("Папка комплекта: "+root);
  var pack=Row();Btn(pack,"Выбрать папку…",()=>{if(qwenOperation!=null){Say("Дождитесь окончания операции.");return;}using(var f=new FolderBrowserDialog{Description="Выберите существующую папку на локальном NTFS; внутри будет создан ChatVoice-Qwen-GPU."}){if(f.ShowDialog(this)!=DialogResult.OK)return;var snapshot=J.ReadProfile<Config>(J.WriteProfile(c));snapshot.QwenPackParent=f.SelectedPath;QwenPack.RootFor(snapshot);eng.Skip();QwenTts.RequestUnload();c.QwenPackParent=f.SelectedPath;Save();DrawPage();}});
  if(QwenPack.LooksInstalled(c))Btn(pack,"Проверить / восстановить комплект…",InstallQwen);
  Btn(pack,"Удалить комплект…",()=>{var snapshot=J.ReadProfile<Config>(J.WriteProfile(c));if(MessageBox.Show(this,"Удалить только файлы текущего GPU-комплекта? Приватные голоса и настройки сохранятся.","Удаление GPU-комплекта",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;eng.Skip();StartQwenOperation("Удаляет комплект",ct=>QwenTts.Maintain(()=>Task.Run(()=>QwenPack.Uninstall(snapshot),ct),ct));});
  Btn(Row(),"Удалить выбранный голос…",()=>{if(qwenOperation!=null||c.QwenProfileId=="")return;if(MessageBox.Show(this,"Удалить выбранную приватную копию и её кэш? Исходный файл не изменится.","Удаление голоса",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;eng.Skip();QwenTts.RequestUnload();string id=c.QwenProfileId;try{QwenProfiles.Remove(id);}finally{if(QwenProfiles.Info(id)==null){c.QwenProfileId="";Save();DrawPage();}}}).Enabled=!string.IsNullOrEmpty(c.QwenProfileId)&&qwenOperation==null;
  L("Первая подготовка может занять больше минуты. Профиль хранится локально. Автоматической замены на CPU нет.");
 }
}
}
