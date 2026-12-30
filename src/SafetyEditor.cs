using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace ChatVoice {
internal sealed class SafetyEditor:Form {
 readonly Config c;readonly SafetyProfile p;readonly Action save;
 readonly ListView list=new ListView();readonly TextBox search=new TextBox(),sample=new TextBox();
 readonly ComboBox origin=new ComboBox(),category=new ComboBox(),language=new ComboBox(),status=new ComboBox();
 readonly Label count=new Label(),result=new Label();readonly Button edit=new Button(),remove=new Button();
 readonly System.Windows.Forms.Timer debounce=new System.Windows.Forms.Timer{Interval=140};
 readonly Color paper,ink,muted,activeColor;bool loading,dirty;readonly string[] groups=SafetyDictionary.Groups;
 static readonly string[] categoryLabels={"Все категории","Дискриминационные оскорбления","Угрозы и призывы к вреду","Мат и грубость","Откровенная лексика","Свои слова"};
 public SafetyEditor(Config config,Action commit) {
  c=config;p=c.Safety;save=commit;
  Text="Защитный словарь · ChatVoice Studio";StartPosition=FormStartPosition.CenterParent;AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
  ClientSize=new Size(1015,710);MinimumSize=new Size(760,570);Font=new Font("Segoe UI",10);ShowInTaskbar=false;ShowIcon=false;
  paper=c.Dark?Color.FromArgb(34,34,47):Color.FromArgb(247,248,251);ink=c.Dark?Color.WhiteSmoke:Color.FromArgb(30,34,48);muted=c.Dark?Color.FromArgb(176,177,192):Color.FromArgb(95,99,112);activeColor=c.Dark?Color.FromArgb(141,236,227):Color.FromArgb(0,100,92);
  BackColor=paper;ForeColor=ink;
  var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=8};
  layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  for(int i=0;i<8;i++)layout.RowStyles.Add(new RowStyle(i==4?SizeType.Percent:SizeType.AutoSize,i==4?100:0));
  Controls.Add(layout);
  var title=new Label{Text="Слова и фразы, которые не будут озвучены",AutoSize=true,Font=new Font("Segoe UI Semibold",13f,FontStyle.Bold),Margin=new Padding(3,0,3,3)};
  layout.Controls.Add(title,0,0);
  var top=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,RowCount=2,Margin=new Padding(0,1,0,3)};
  var switches=Flow();switches.Controls.Add(Check("Встроенный список",p.BuiltinEnabled,x=>p.BuiltinEnabled=x));switches.Controls.Add(Check("Мои слова",p.PersonalEnabled,x=>p.PersonalEnabled=x));switches.Controls.Add(Check("Защита RU / EN",c.UseSafetyWords,x=>c.UseSafetyWords=x));
  top.Controls.Add(switches,0,0);
  var g=Flow();foreach(string id in groups){string key=id;g.Controls.Add(Check(SafetyDictionary.GroupName(key),SafetyDictionary.GroupEnabled(p,key),x=>p.Groups[key]=x));}top.Controls.Add(g,0,1);
  layout.Controls.Add(top,0,1);
  var find=Flow();find.Controls.Add(Caption("Поиск"));search.Name="DictionarySearch";search.Width=215;search.Margin=new Padding(3,3,8,2);find.Controls.Add(search);
  AddCombo(find,origin,"Все источники","Встроенные","Мои");AddCombo(find,category,categoryLabels);category.Width=220;
  AddCombo(find,language,"Все языки","Русский / транслит","English","Смешанный","Другой");AddCombo(find,status,"Любой статус","Активны","Неактивны");
  layout.Controls.Add(find,0,2);
  count.AutoSize=true;count.ForeColor=muted;count.Margin=new Padding(3,2,3,5);layout.Controls.Add(count,0,3);
  list.Name="DictionaryEntries";list.Dock=DockStyle.Fill;list.View=View.Details;list.FullRowSelect=true;list.HideSelection=false;list.MultiSelect=false;list.CheckBoxes=true;list.HeaderStyle=ColumnHeaderStyle.Clickable;list.BackColor=c.Dark?Color.FromArgb(43,43,59):Color.White;list.ForeColor=ink;list.BorderStyle=BorderStyle.FixedSingle;
  list.Columns.Add("Слово / фраза",245);list.Columns.Add("Категория",220);list.Columns.Add("Язык",75);list.Columns.Add("Статус",130);list.Columns.Add("Источник",130);list.Columns.Add("Совпадение",165);
  layout.Controls.Add(list,0,4);list.Margin=new Padding(0);
  var actions=Flow();ActionButton(actions,"Добавить",()=>EditEntry(null));Decorate(edit,"Изменить моё слово");actions.Controls.Add(edit);edit.Click+=(s,e)=>{var r=Selected();if(r!=null&&!r.Builtin)EditEntry(r);};Decorate(remove,"Удалить моё слово");actions.Controls.Add(remove);remove.Click+=(s,e)=>{var r=Selected();if(r!=null&&!r.Builtin&&MessageBox.Show(this,"Удалить выбранную запись?","Мои слова",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes){SafetyDictionary.DeleteOwn(c,r.Id);Changed();Reload(null);}};
  ActionButton(actions,"Импорт",ImportOwn);ActionButton(actions,"Экспорт моих",ExportOwn);ActionButton(actions,"Справка",Help);layout.Controls.Add(actions,0,5);
  var preview=new TableLayoutPanel{ColumnCount=3,RowCount=2,AutoSize=true,Dock=DockStyle.Top,Margin=new Padding(0,5,0,0)};
  preview.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));preview.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
  preview.Controls.Add(Caption("Проверить фразу"),0,0);sample.Name="DictionarySample";sample.Dock=DockStyle.Fill;sample.MaxLength=1500;preview.Controls.Add(sample,1,0);var check=new Button();Decorate(check,"Проверить");check.Click+=(s,e)=>Test();preview.Controls.Add(check,2,0);
  result.AutoSize=true;result.Margin=new Padding(3,1,3,0);result.ForeColor=muted;result.Text="Проверка локальная, ничего не озвучивает.";preview.Controls.Add(result,0,1);preview.SetColumnSpan(result,3);layout.Controls.Add(preview,0,6);
  var bottom=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Top,ColumnCount=2,Margin=new Padding(0,4,0,0)};bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
  var notice=new Label{AutoSize=true,Text="Не официальный и не полный список Twitch. Контекст важен; возможны пропуски и ложные совпадения.",ForeColor=muted,Anchor=AnchorStyles.Left,Margin=new Padding(3,4,3,0)};bottom.Controls.Add(notice,0,0);
  var done=new Button{DialogResult=DialogResult.OK};Decorate(done,"Готово");bottom.Controls.Add(done,1,0);layout.Controls.Add(bottom,0,7);CancelButton=done;
  search.TextChanged+=(s,e)=>{debounce.Stop();debounce.Start();};debounce.Tick+=(s,e)=>{debounce.Stop();Reload(SelectedId());};
  foreach(var box in new[]{origin,category,language,status})box.SelectedIndexChanged+=(s,e)=>Reload(SelectedId());
  list.ItemChecked+=(s,e)=>{if(loading)return;var r=(SafetyRow)e.Item.Tag;if(r==null||r.Enabled==e.Item.Checked)return;SafetyDictionary.Toggle(c,r.Id,e.Item.Checked);Changed();string id=r.Id;BeginInvoke((Action)(()=>{if(!IsDisposed)Reload(id);}));};
  list.SelectedIndexChanged+=(s,e)=>Buttons();list.DoubleClick+=(s,e)=>{var r=Selected();if(r!=null&&!r.Builtin)EditEntry(r);};
  list.ColumnClick+=(s,e)=>{sortColumn=e.Column==sortColumn?sortColumn:e.Column;descending=e.Column==previousColumn?!descending:false;previousColumn=e.Column;Reload(SelectedId());};
  Shown+=(s,e)=>{var work=Screen.FromControl(this).WorkingArea;MinimumSize=new Size(Math.Min(MinimumSize.Width,work.Width),Math.Min(MinimumSize.Height,work.Height));Size=new Size(Math.Min(Width,work.Width),Math.Min(Height,work.Height));Location=new Point(Math.Max(work.Left,Math.Min(Left,work.Right-Width)),Math.Max(work.Top,Math.Min(Top,work.Bottom-Height)));FitColumns();Reload(null);search.Focus();};Resize+=(s,e)=>FitColumns();FormClosed+=(s,e)=>{debounce.Stop();if(dirty&&save!=null)save();};
 }
 int sortColumn=0,previousColumn=0;bool descending;
 FlowLayoutPanel Flow(){return new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,FlowDirection=FlowDirection.LeftToRight,Margin=new Padding(0)};}
 Label Caption(string text){return new Label{Text=text,AutoSize=true,Margin=new Padding(3,9,3,2),ForeColor=ink};}
 CheckBox Check(string text,bool value,Action<bool> apply){var box=new CheckBox{Text=text,AutoSize=true,Checked=value,ForeColor=ink,Margin=new Padding(3,4,12,4)};box.CheckedChanged+=(s,e)=>{apply(box.Checked);p.Touch();Changed();Reload(SelectedId());};return box;}
 void AddCombo(FlowLayoutPanel row,ComboBox box,params string[] items){box.DropDownStyle=ComboBoxStyle.DropDownList;box.Items.AddRange(items);box.Width=132;box.SelectedIndex=0;box.Margin=new Padding(3,3,3,2);row.Controls.Add(box);}
 void Decorate(Button b,string text){b.Text=text;b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=c.Dark?Color.FromArgb(92,88,122):Color.FromArgb(184,184,199);b.BackColor=c.Dark?Color.FromArgb(51,48,73):Color.White;b.ForeColor=ink;b.AutoSize=true;b.MinimumSize=new Size(76,31);b.Padding=new Padding(3,0,3,0);b.Margin=new Padding(3,4,4,3);}
 void ActionButton(FlowLayoutPanel row,string text,Action action){var b=new Button();Decorate(b,text);b.Click+=(s,e)=>action();row.Controls.Add(b);}
 SafetyRow Selected(){return list.SelectedItems.Count==1?(SafetyRow)list.SelectedItems[0].Tag:null;}string SelectedId(){var r=Selected();return r==null?null:r.Id;}
 void Buttons(){var r=Selected();edit.Enabled=remove.Enabled=r!=null&&!r.Builtin;}
 void Changed(){dirty=true;result.Text="Список изменён. Проверить фразу заново.";}
 string Lang(SafetyRow r){return r.Language=="ru"?"RU":r.Language=="en"?"EN":r.Language=="mix"?"RU/EN":"—";}
 string State(SafetyRow r){if(r.Active)return "Активно";if(!r.Enabled)return "Выключено";if(r.Protective&&!c.UseSafetyWords)return "Защита выкл.";if(r.Builtin&&!p.BuiltinEnabled||!r.Builtin&&!p.PersonalEnabled)return "Список выкл.";return "Категория выкл.";}
 string Cell(SafetyRow r,int col){switch(col){case 1:return SafetyDictionary.GroupName(r.Group);case 2:return Lang(r);case 3:return State(r);case 4:return SafetyDictionary.SourceName(r.Source);case 5:return SafetyDictionary.ModeName(r.Mode);default:return r.Text;}}
 void FitColumns(){if(list.ClientSize.Width<=0)return;float scale=Font.Size/10f;int width=list.ClientSize.Width-24;int fixedWidth=(int)(525*scale);list.Columns[0].Width=Math.Max((int)(158*scale),(width-fixedWidth)/2);list.Columns[1].Width=Math.Max((int)(160*scale),width-fixedWidth-list.Columns[0].Width);list.Columns[2].Width=(int)(57*scale);list.Columns[3].Width=(int)(128*scale);list.Columns[4].Width=(int)(156*scale);list.Columns[5].Width=(int)(184*scale);}
 void Reload(string selected){
  if(loading||IsDisposed||!list.IsHandleCreated)return;loading=true;list.BeginUpdate();
  try{var all=SafetyDictionary.Rows(c);string query=search.Text;int ncat=category.SelectedIndex;int lang=language.SelectedIndex;int ori=origin.SelectedIndex;int state=status.SelectedIndex;
   var rows=all.Where(r=>(ori<=0||(ori==1)==r.Builtin)&&(ncat<=0||(ncat<=groups.Length?r.Group==groups[ncat-1]:!r.Builtin))&&(lang<=0||r.Language==new[]{"","ru","en","mix","other"}[lang])&&(state<=0||(state==1)==r.Active)&&SafetyDictionary.Search(r,query));
   rows=descending?rows.OrderByDescending(r=>Cell(r,sortColumn),StringComparer.CurrentCultureIgnoreCase):rows.OrderBy(r=>Cell(r,sortColumn),StringComparer.CurrentCultureIgnoreCase);
   var data=rows.ToArray();var top=list.TopItem==null?null:((SafetyRow)list.TopItem.Tag).Id;list.Items.Clear();
   var items=new List<ListViewItem>(data.Length);ListViewItem sel=null,anchor=null;
   foreach(var r in data){var item=new ListViewItem(new[]{r.Text,SafetyDictionary.GroupName(r.Group),Lang(r),State(r),SafetyDictionary.SourceName(r.Source),SafetyDictionary.ModeName(r.Mode)}){Tag=r,Checked=r.Enabled,ForeColor=r.Active?ink:muted};if(r.Active)item.SubItems[3].ForeColor=activeColor;items.Add(item);if(r.Id==selected)sel=item;if(r.Id==top)anchor=item;}
   list.Items.AddRange(items.ToArray());if(anchor!=null)try{list.TopItem=anchor;}catch(InvalidOperationException){}if(sel!=null){sel.Selected=true;sel.Focused=true;sel.EnsureVisible();}
   count.Text="Показано "+data.Length+" из "+all.Length+"     ·     активно "+all.Count(x=>x.Active)+"     ·     своих "+p.Own.Count+"     ·     встроенных "+SafetyDictionary.BuiltinCount;
  }finally{list.EndUpdate();loading=false;Buttons();}
 }
 void EditEntry(SafetyRow row){
  using(var f=new Form{Text=row==null?"Добавить своё слово":"Изменить своё слово",StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,AutoScaleMode=AutoScaleMode.Dpi,ClientSize=new Size(514,248),Font=Font,BackColor=paper,ForeColor=ink}){
   var panel=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=1,RowCount=6};f.Controls.Add(panel);
   panel.Controls.Add(Caption("Слово или фраза (без регулярных выражений)"));
   var word=new TextBox{Dock=DockStyle.Top,Text=row==null?"":row.Text,MaxLength=row!=null&&row.Mode!=SafetyDictionary.Whole?1500:SafetyDictionary.MaxText};panel.Controls.Add(word);
   var mode=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Top};mode.Items.AddRange(new[]{"Целое слово / фраза","Подстрока (внутри любого слова)"});if(row!=null&&row.Mode==SafetyDictionary.LegacyWhole)mode.Items.Add("Слово / фраза (прежний список)");mode.SelectedIndex=row==null?0:row.Mode==SafetyDictionary.Substring?1:row.Mode==SafetyDictionary.LegacyWhole?2:0;panel.Controls.Add(mode);
   var protect=new CheckBox{AutoSize=true,Text="Только если включена защита RU / EN",Checked=row!=null&&row.Protective};panel.Controls.Add(protect);
   var enabled=new CheckBox{AutoSize=true,Text="Использовать запись",Checked=row==null||row.Enabled};panel.Controls.Add(enabled);
   var buttons=Flow();var ok=new Button();Decorate(ok,"Сохранить");var cancel=new Button{DialogResult=DialogResult.Cancel};Decorate(cancel,"Отмена");buttons.Controls.Add(ok);buttons.Controls.Add(cancel);panel.Controls.Add(buttons);f.AcceptButton=ok;f.CancelButton=cancel;
   ok.Click+=(s,e)=>{string m=mode.SelectedIndex==1?SafetyDictionary.Substring:mode.SelectedIndex==2?SafetyDictionary.LegacyWhole:SafetyDictionary.Whole;string err=SafetyDictionary.ChangeOwn(c,row==null?null:row.Id,word.Text,m,protect.Checked,enabled.Checked);if(err!=null){MessageBox.Show(f,err,"Словарь");return;}f.DialogResult=DialogResult.OK;};
   if(f.ShowDialog(this)==DialogResult.OK){Changed();origin.SelectedIndex=2;category.SelectedIndex=0;language.SelectedIndex=0;status.SelectedIndex=0;search.Clear();debounce.Stop();Reload(row==null?p.Own.Last().Id:row.Id);}
  }
 }
 void Test(){if(string.IsNullOrWhiteSpace(sample.Text)){result.Text="Введите слово или фразу для проверки.";return;}bool usable;var hit=SafetyDictionary.Match(c,Filter.SafetyInput(c,sample.Text),out usable);result.ForeColor=hit==null?activeColor:ink;result.Text=usable?(hit==null?"Нет совпадения. Это не гарантия соответствия правилам Twitch.":"Будет пропущено: «"+Filter.Clip(hit.Text,80)+"» · "+SafetyDictionary.GroupName(hit.Group)):"Новый словарь недоступен. Прежние фильтры сохранены.";}
 void ImportOwn(){using(var dlg=new OpenFileDialog{Filter="Словарь JSON или текст|*.json;*.txt|JSON|*.json|UTF-8 текст|*.txt",CheckFileExists=true}){
  if(dlg.ShowDialog(this)!=DialogResult.OK)return;try{string text=J.ReadProfileFile(dlg.FileName);IEnumerable<SafetyUserEntry> entries;
   if(Path.GetExtension(dlg.FileName).Equals(".json",StringComparison.OrdinalIgnoreCase)){var data=J.ReadProfile<SafetyTransfer>(text);if(data==null||data.Version!=1||data.Entries==null)throw new IOException("Неизвестный формат словаря.");entries=data.Entries;}
   else entries=text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x!=""&&!x.StartsWith("#")).Select(x=>SafetyDictionary.Create(x,SafetyDictionary.Whole,false,true));
   var report=SafetyDictionary.PreviewImport(c,entries);string note="Добавить: "+report.Items.Count+"\nПовторяются: "+report.Duplicate+"\nНекорректны: "+report.Invalid+"\nСверх лимита: "+report.Excess+"\n\nСуществующие записи и настройки не изменятся.";
   if(report.Items.Count==0){MessageBox.Show(this,note,"Импорт");return;}if(MessageBox.Show(this,note+"\nПродолжить?","Импорт",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
   SafetyDictionary.CommitImport(c,report);Changed();Reload(null);
  }catch(Exception e){MessageBox.Show(this,Engine.Safe(e),"Не удалось импортировать");}
 }}
 void ExportOwn(){using(var dlg=new SaveFileDialog{Filter="Мои слова JSON|*.json",FileName="ChatVoice-words.json",OverwritePrompt=true}){if(dlg.ShowDialog(this)!=DialogResult.OK)return;try{File.WriteAllText(dlg.FileName,J.WriteProfile(SafetyDictionary.ExportOwn(c)),new UTF8Encoding(false));}catch(Exception e){MessageBox.Show(this,Engine.Safe(e),"Не удалось экспортировать");}}}
 void Help(){MessageBox.Show(this,"Галочка в строке управляет конкретной записью. Если категория либо защита отключена, её записи не действуют, но галочки сохраняются.\n\nМои слова можно добавлять, менять и удалять. Строки встроенного списка можно отключать. Поиск понимает кириллицу, латиницу и распространённый транслит. Совпадения проверяются буквально; подстрока — только если выбрана явно.\n\nМат и откровенная лексика не приравниваются к универсальному запрету Twitch и выключены по умолчанию. Twitch не предоставляет полного перечня запрещённых слов. Источники и лицензии — docs/DEPENDENCIES.md.","Как работает словарь",MessageBoxButtons.OK,MessageBoxIcon.Information);}
 protected override void Dispose(bool disposing){if(disposing)debounce.Dispose();base.Dispose(disposing);}
 internal void CheckNative(string output,Action<string> report){
  if(!Visible||!list.Visible||list.Items.Count<500)throw new Exception("native dictionary list unavailable");
  int activeBuiltins=SafetyDictionary.Rows(c).Count(x=>x.Builtin&&x.Active);if(activeBuiltins!=312||p.Overrides.Count!=0)throw new Exception("native initial built-in checkbox state: "+activeBuiltins+" / overrides "+p.Overrides.Count);
  report("PASS dictionary initial category state: "+activeBuiltins+" active built-ins, no implicit overrides");
  var initial=Size;float prior=1f;
  try{
   var fixture=Enumerable.Range(0,800).Select(i=>SafetyDictionary.Create("Маркер"+i,SafetyDictionary.Whole,false,true));
   SafetyDictionary.CommitImport(c,SafetyDictionary.PreviewImport(c,fixture));origin.SelectedIndex=2;Reload(null);
   if(list.Items.Count!=800)throw new Exception("native dictionary 800 count");
   var sw=System.Diagnostics.Stopwatch.StartNew();QaSearch("Маркер55");if(list.Items.Count!=11)throw new Exception("Cyrillic native search");QaSearch("marker55");if(list.Items.Count!=11)throw new Exception("Latin native search");sw.Stop();report("PASS native 800-row dictionary, Cyrillic / translit search "+sw.ElapsedMilliseconds+" ms");
   QaSearch("Маркер55");string word=list.Items[0].Text;QaSample(word);if(!result.Text.StartsWith("Будет пропущено"))throw new Exception("preview expected match");QaToggleFirst(false);Application.DoEvents();QaSample(word);if(!result.Text.StartsWith("Нет совпадения"))throw new Exception("preview checkbox disable");QaToggleFirst(true);Application.DoEvents();QaSample(word);if(!result.Text.StartsWith("Будет пропущено"))throw new Exception("preview checkbox enable");report("PASS native row checkbox and live silent phrase preview");
   // Exercise actual add/edit dialog via button click, using only a synthetic entry.
   QaSearch("");var add=AllControls(this).OfType<Button>().Single(z=>z.Text=="Добавить");
   Exception dialogError=null;bool entered=false;
   using(var t=new Timer{Interval=80}){t.Tick+=(sender,e)=>{var child=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x.Visible&&x.Text=="Добавить своё слово");if(child==null)return;t.Stop();try{AllControls(child).OfType<TextBox>().Single().Text="СинтетическоеСлово";AllControls(child).OfType<Button>().Single(x=>x.Text=="Сохранить").PerformClick();entered=true;}catch(Exception ex){dialogError=ex;child.DialogResult=DialogResult.Cancel;}};t.Start();add.PerformClick();t.Stop();}
   if(dialogError!=null)throw dialogError;if(!entered||!p.Own.Any(x=>x.Text=="СинтетическоеСлово"))throw new Exception("native add");
   QaSearch("СинтетическоеСлово");if(list.Items.Count!=1)throw new Exception("native find own word");list.Items[0].Selected=true;list.Items[0].Focused=true;
   entered=false;using(var t=new Timer{Interval=80}){t.Tick+=(sender,e)=>{var child=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x.Visible&&x.Text=="Изменить своё слово");if(child==null)return;t.Stop();try{AllControls(child).OfType<TextBox>().Single().Text="СинтетическоеНовое";AllControls(child).OfType<Button>().Single(x=>x.Text=="Сохранить").PerformClick();entered=true;}catch(Exception ex){dialogError=ex;child.DialogResult=DialogResult.Cancel;}};t.Start();edit.PerformClick();t.Stop();}
   if(dialogError!=null)throw dialogError;if(!entered||!p.Own.Any(x=>x.Text=="СинтетическоеНовое")||p.Own.Any(x=>x.Text=="СинтетическоеСлово"))throw new Exception("native edit");report("PASS native add/edit dialog via actual buttons");
   if(SafetyDictionary.Rows(c).Count(x=>x.Builtin&&x.Active)!=312||p.Overrides.Count!=0)throw new Exception("native reload changed built-in state: "+p.Overrides.Count);
   QaSearch("");Size=new Size(780,600);PerformLayout();if(list.Height<100||!sample.Visible)throw new Exception("compact dictionary bounds");Size=initial;PerformLayout();for(int scaleIndex=0;scaleIndex<3;scaleIndex++){float scale=new[]{1f,1.25f,1.5f}[scaleIndex];if(scale!=prior){float ratio=scale/prior;Scale(new SizeF(ratio,ratio));}prior=scale;PerformLayout();if(list.Height<100||list.Width<460||!list.Visible||!search.Visible||!sample.Visible)throw new Exception("dictionary scaling layout");
    if(output!=null){using(var image=new Bitmap(Width,Height)){DrawToBitmap(image,new Rectangle(Point.Empty,Size));image.Save(Path.Combine(output,"ChatVoice-dictionary-"+(int)(100*scale)+".png"));}}
   }report("PASS native dictionary layout at 100%, 125%, 150% WinForms scaling (synthetic scale)");
  }finally{if(prior!=1f)Scale(new SizeF(1f/prior,1f/prior));Size=initial;}
 }
 static IEnumerable<Control> AllControls(Control parent){foreach(Control ch in parent.Controls){yield return ch;foreach(Control nested in AllControls(ch))yield return nested;}}
 internal string[] QaRows(){return list.Items.Cast<ListViewItem>().Select(x=>x.Text).ToArray();}
 internal void QaSearch(string value){search.Text=value;debounce.Stop();Reload(null);}
 internal void QaFilter(int source,int group,int lang,int active){origin.SelectedIndex=source;category.SelectedIndex=group;language.SelectedIndex=lang;status.SelectedIndex=active;}
 internal void QaSample(string value){sample.Text=value;Test();}
 internal string QaResult{get{return result.Text;}}
 internal void QaToggleFirst(bool value){if(list.Items.Count>0)list.Items[0].Checked=value;}
}
}
