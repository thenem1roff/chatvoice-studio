using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ChatVoice {
internal sealed class VoiceManager:Form {
 readonly Config c; readonly Action save;readonly Func<VoiceCatalogClient> clientFactory;
 readonly ListView available=new ListView(),installed=new ListView();readonly TabControl tabs=new TabControl();
 readonly Button refresh=new Button(),download=new Button(),select=new Button(),remove=new Button(),cancel=new Button(),done=new Button();
 readonly Label status=new Label(),details=new Label();readonly ToolTip provenance=new ToolTip{AutoPopDelay=20000,InitialDelay=350,ReshowDelay=100};
 readonly Color paper,ink,muted;VoiceCatalogDocument catalog;CancellationTokenSource active;bool closeAfter,loading;
 public VoiceManager(Config config,Action commit,Func<VoiceCatalogClient> client=null){
  c=config;save=commit;clientFactory=client??(()=>new VoiceCatalogClient());
  Text="Дополнительные голоса · Supertonic 3";StartPosition=FormStartPosition.CenterParent;AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);ClientSize=new Size(870,580);MinimumSize=new Size(650,485);Font=new Font("Segoe UI",10);ShowInTaskbar=false;ShowIcon=false;
  paper=c.Dark?Color.FromArgb(34,34,47):Color.FromArgb(247,248,251);ink=c.Dark?Color.WhiteSmoke:Color.FromArgb(30,34,48);muted=c.Dark?Color.FromArgb(176,177,192):Color.FromArgb(95,99,112);BackColor=paper;ForeColor=ink;
  var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=6};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  for(int i=0;i<6;i++)layout.RowStyles.Add(new RowStyle(i==2?SizeType.Percent:SizeType.AutoSize,i==2?100:0));Controls.Add(layout);
  var title=new Label{Text="Голоса из GitHub",AutoSize=true,Font=new Font("Segoe UI Semibold",13f,FontStyle.Bold),Margin=new Padding(3,0,3,2)};layout.Controls.Add(title,0,0);
  var note=new Label{AutoSize=true,Text="Только совместимые профили для установленной модели. После загрузки работают офлайн.",ForeColor=muted,Margin=new Padding(3,3,3,6)};layout.Controls.Add(note,0,1);
  tabs.Dock=DockStyle.Fill;tabs.TabPages.Add(new TabPage("Доступные голоса"){BackColor=paper,ForeColor=ink});tabs.TabPages.Add(new TabPage("Установленные"){BackColor=paper,ForeColor=ink});
  Configure(available,"AvailableVoices");Configure(installed,"InstalledVoices");tabs.TabPages[0].Controls.Add(available);tabs.TabPages[1].Controls.Add(installed);layout.Controls.Add(tabs,0,2);
  var actions=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,FlowDirection=FlowDirection.LeftToRight,WrapContents=true,Margin=new Padding(0,4,0,0)};
  foreach(var pair in new[]{Tuple.Create(refresh,"Обновить список GitHub"),Tuple.Create(download,"Скачать"),Tuple.Create(select,"Выбрать голос"),Tuple.Create(remove,"Удалить скачанный"),Tuple.Create(cancel,"Отменить загрузку")}){Decorate(pair.Item1,pair.Item2);actions.Controls.Add(pair.Item1);}layout.Controls.Add(actions,0,3);
  details.Dock=DockStyle.Top;details.AutoSize=false;details.Height=90;details.Margin=new Padding(3,4,3,0);details.ForeColor=muted;details.Text="Выберите голос, чтобы увидеть происхождение, автора и условия распространения.";layout.Controls.Add(details,0,4);
  var bottom=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Top,ColumnCount=2,Margin=new Padding(0,3,0,0)};bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
  status.AutoSize=true;status.Margin=new Padding(3,6,3,2);status.ForeColor=ink;status.Text="Для проверки доступных голосов нажмите «Обновить список GitHub».";
  bottom.Controls.Add(status,0,0);Decorate(done,"Готово");bottom.Controls.Add(done,1,0);layout.Controls.Add(bottom,0,5);
  refresh.Click+=async(s,e)=>await RefreshCatalog();download.Click+=async(s,e)=>await DownloadSelected();select.Click+=(s,e)=>SelectInstalled();remove.Click+=(s,e)=>RemoveInstalled();cancel.Click+=(s,e)=>{if(active!=null)active.Cancel();};done.Click+=(s,e)=>Close();
  tabs.SelectedIndexChanged+=(s,e)=>UpdateButtons();available.SelectedIndexChanged+=(s,e)=>UpdateButtons();installed.SelectedIndexChanged+=(s,e)=>UpdateButtons();installed.DoubleClick+=(s,e)=>{if(select.Enabled)SelectInstalled();};
  FormClosing+=(s,e)=>{if(active!=null){e.Cancel=true;closeAfter=true;active.Cancel();}};FormClosed+=(s,e)=>{if(active!=null)active.Cancel();};
  Shown+=(s,e)=>{var work=Screen.FromControl(this).WorkingArea;MinimumSize=new Size(Math.Min(MinimumSize.Width,work.Width),Math.Min(MinimumSize.Height,work.Height));Size=new Size(Math.Min(Width,work.Width),Math.Min(Height,work.Height));Location=new Point(Math.Max(work.Left,Math.Min(Left,work.Right-Width)),Math.Max(work.Top,Math.Min(Top,work.Bottom-Height)));RefreshRows(null);};Resize+=(s,e)=>FitColumns();
 }
 void Decorate(Button b,string text){b.Text=text;b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=c.Dark?Color.FromArgb(92,88,122):Color.FromArgb(184,184,199);b.BackColor=c.Dark?Color.FromArgb(51,48,73):Color.White;b.ForeColor=ink;b.AutoSize=true;b.MinimumSize=new Size(80,31);b.Padding=new Padding(3,0,3,0);b.Margin=new Padding(3,3,4,3);}
 void Configure(ListView v,string name){v.Name=name;v.Dock=DockStyle.Fill;v.View=View.Details;v.FullRowSelect=true;v.HideSelection=false;v.MultiSelect=false;v.BackColor=c.Dark?Color.FromArgb(43,43,59):Color.White;v.ForeColor=ink;v.HeaderStyle=ColumnHeaderStyle.Nonclickable;v.Columns.Add("Голос",260);v.Columns.Add("Язык",90);v.Columns.Add("Состояние",135);v.Columns.Add("ID",160);}
 void FitColumns(){foreach(var v in new[]{available,installed}){if(v.ClientSize.Width<=0)continue;int w=Math.Max(450,v.ClientSize.Width-24);v.Columns[0].Width=Math.Max(155,w-390);v.Columns[1].Width=85;v.Columns[2].Width=150;v.Columns[3].Width=155;}}
 static string Language(VoiceCatalogEntry e){return e.Language=="ru"?"Русский":e.Language=="en"?"English":"RU / EN";}
 static VoiceCatalogEntry SelectedAvailable(ListView v){return v.SelectedItems.Count==1?(VoiceCatalogEntry)v.SelectedItems[0].Tag:null;}
 static InstalledVoice SelectedInstalled(ListView v){return v.SelectedItems.Count==1?(InstalledVoice)v.SelectedItems[0].Tag:null;}
 void RefreshRows(string selectId){
  loading=true;available.BeginUpdate();installed.BeginUpdate();
  try{
   var all=VoiceStore.Installed();available.Items.Clear();installed.Items.Clear();
   if(catalog!=null)foreach(var e in catalog.Voices.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase)){var present=all.FirstOrDefault(x=>x.Entry.Id==e.Id);string state=present==null?"Доступен":!present.Available?"Переустановить":present.Entry.Sha256!=e.Sha256?"Есть обновление":"Установлен";var item=new ListViewItem(new[]{e.Name,Language(e),state,e.Id}){Tag=e};available.Items.Add(item);if(e.Id==selectId)item.Selected=true;}
   foreach(var row in all.OrderBy(x=>x.Entry.Name,StringComparer.CurrentCultureIgnoreCase)){var e=row.Entry;string state=!row.Available?"Повреждён / нет файла":c.NeuralVoiceProfile==e.Id?"Выбран":"Установлен";var item=new ListViewItem(new[]{e.Name,Language(e),state,e.Id}){Tag=row,ForeColor=row.Available?ink:muted};installed.Items.Add(item);if(e.Id==selectId)item.Selected=true;}
   tabs.TabPages[0].Text="Доступные голоса"+(catalog==null?"":" ("+catalog.Voices.Count+")");tabs.TabPages[1].Text="Установленные ("+all.Length+")";
   if(VoiceStore.Problem!=null)status.Text=VoiceStore.Problem;
  }finally{installed.EndUpdate();available.EndUpdate();loading=false;UpdateButtons();FitColumns();}
 }
 void UpdateButtons(){
  if(loading||IsDisposed)return;bool busy=active!=null;var a=SelectedAvailable(available);var i=SelectedInstalled(installed);bool isAvailable=tabs.SelectedIndex==0;refresh.Enabled=!busy;done.Enabled=!busy;cancel.Enabled=busy;
  var existing=a==null?null:VoiceStore.Get(a.Id);
  download.Enabled=!busy&&isAvailable&&a!=null&&c.NeuralTermsAccepted&&VoiceStore.Problem==null;
  download.Text=existing!=null?(existing.Sha256==a.Sha256?"Скачать заново":"Обновить голос"):"Скачать";
  select.Enabled=!busy&&!isAvailable&&i!=null&&i.Available&&c.NeuralTermsAccepted;
  remove.Enabled=!busy&&!isAvailable&&i!=null&&VoiceStore.Problem==null;
  var e=isAvailable?a:i==null?null:i.Entry;
  if(e==null){details.Text="Выберите голос, чтобы увидеть происхождение и автора. Все голоса синтетические; действуют условия OpenRAIL-M.";provenance.SetToolTip(details,"");}
  else {string origin=e.Origin=="original"?"Авторский профиль":e.Origin=="consented"?"Разрешено владельцем голоса":"Лицензированный профиль";details.Text=e.Name+" · "+Language(e)+" · По данным каталога: "+origin+"\nИсточник: "+Filter.Clip(e.Source,140)+" · Авторство: "+Filter.Clip(e.Attribution,140)+"\nOpenRAIL-M · Синтетический голос · ID для переопределений: "+VoiceCatalog.Token(e.Id);
   provenance.SetToolTip(details,"По данным каталога: "+origin+"\nИсточник: "+e.Source+"\nАвторство: "+e.Attribution+"\nOpenRAIL-M. Разрешение на распространение указано владельцем каталога, не подтверждается приложением независимо.");}
  if(!c.NeuralTermsAccepted&&!busy)status.Text="Перед скачиванием и использованием активируйте Supertonic и примите OpenRAIL-M в разделе «Голоса».";
 }
 void Begin(string text){active=new CancellationTokenSource();status.Text=text;UpdateButtons();}
 void End(){var token=active;active=null;if(token!=null)token.Dispose();if(closeAfter){Close();return;}UpdateButtons();}
 string Error(Exception e){if(e is InvalidDataException||e is System.IO.IOException){string m=e.Message??"";if(m.StartsWith("Голоса:",StringComparison.Ordinal))return m;}return "Не удалось получить или проверить голос. Проверьте соединение и совместимость каталога.";}
 async Task RefreshCatalog(){if(active!=null)return;Begin("Проверяем каталог GitHub…");try{using(var client=clientFactory()){var result=await client.Fetch(active.Token);catalog=result;}tabs.SelectedIndex=0;RefreshRows(null);status.Text=catalog.Voices.Count==0?"Каталог пока пуст. Новые голоса появятся здесь после публикации.":"Найдено "+catalog.Voices.Count+" совместимых голосов. Выберите нужный.";}catch(OperationCanceledException){status.Text="Проверка отменена, установленные голоса не изменены.";}catch(Exception e){status.Text=Error(e)+" Установленные работают офлайн.";}finally{End();}}
 async Task DownloadSelected(){var entry=SelectedAvailable(available);if(entry==null||!c.NeuralTermsAccepted||active!=null)return;Begin("Скачиваем и проверяем профиль…");var token=active.Token;try{byte[] bytes;using(var client=clientFactory())bytes=await client.FetchProfile(entry,token);await Task.Run(()=>VoiceStore.Install(entry,bytes,token),token);tabs.SelectedIndex=1;RefreshRows(entry.Id);status.Text="Голос установлен. Нажмите «Выбрать голос» или выберите его в разделе «Голоса».";}catch(OperationCanceledException){status.Text="Загрузка отменена; прежние установленные голоса сохранены.";}catch(Exception e){status.Text=Error(e);}finally{End();}}
 void SelectInstalled(){var i=SelectedInstalled(installed);if(i==null||!i.Available||!c.NeuralTermsAccepted||active!=null)return;c.NeuralVoiceProfile=i.Entry.Id;save();RefreshRows(i.Entry.Id);status.Text="Выбран голос «"+i.Entry.Name+"». Проверьте фразу в разделе «Голоса».";}
 void RemoveInstalled(){var i=SelectedInstalled(installed);if(i==null||active!=null)return;var entry=i.Entry;if(MessageBox.Show(this,"Удалить скачанный профиль «"+entry.Name+"»? Встроенные голоса останутся. Если он выбран основным, будет возвращён предыдущий встроенный. Переопределения с этим ID нужно изменить отдельно.","Дополнительные голоса",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
  try{if(VoiceStore.Remove(entry.Id)){if(c.NeuralVoiceProfile==entry.Id){c.NeuralVoiceProfile="";save();}RefreshRows(null);status.Text="Скачанный профиль удалён.";}}catch(Exception e){status.Text=Error(e);}
 }
 protected override void Dispose(bool disposing){if(disposing)provenance.Dispose();base.Dispose(disposing);}
 internal async Task CheckNative(VoiceCatalogEntry fixture,string output,Action<string> report){
  if(!Visible||catalog!=null||available.Items.Count!=0||installed.Items.Count!=0||!refresh.Enabled||download.Enabled)throw new Exception("voice manager initial no-network layout");
  report("PASS native voice manager opens empty, explicit refresh required");
  refresh.PerformClick();await WaitNative(()=>active==null&&catalog!=null);if(available.Items.Count!=1||available.Items[0].Text!=fixture.Name)throw new Exception("voice catalog display");
  available.Items[0].Selected=true;available.Items[0].Focused=true;UpdateButtons();if(!download.Enabled||!details.Text.Contains(VoiceCatalog.Token(fixture.Id)))throw new Exception("voice download or attribution");
  if(output!=null)Snapshot(output,"ChatVoice-voices-available.png");
  download.PerformClick();await WaitNative(()=>active==null&&installed.Items.Count==1);if(tabs.SelectedIndex!=1||!select.Enabled)throw new Exception("installed tab/choose");
  select.PerformClick();if(c.NeuralVoiceProfile!=fixture.Id)throw new Exception("native select installed voice");report("PASS native explicit catalog refresh, selected download, installed tab and chosen profile via actual buttons (mock transport)");
  Size initial=Size;float prev=1f;
  try{Size=new Size(680,500);PerformLayout();if(installed.Height<80||!status.Visible)throw new Exception("compact voice manager layout");Size=initial;
   foreach(float level in new[]{1f,1.25f,1.5f}){if(level!=prev){float ratio=level/prev;Scale(new SizeF(ratio,ratio));}prev=level;PerformLayout();if(installed.Width<350||installed.Height<75||!details.Visible||!done.Visible)throw new Exception("voice manager DPI");if(output!=null)Snapshot(output,"ChatVoice-voices-installed-"+(int)(level*100)+".png");}
   report("PASS native voice manager compact layout and 100/125/150% synthetic WinForms scaling");
  }finally{if(prev!=1f)Scale(new SizeF(1f/prev,1f/prev));Size=initial;}
 }
 async Task WaitNative(Func<bool> done){DateTime end=DateTime.UtcNow.AddSeconds(5);while(!done()&&DateTime.UtcNow<end)await Task.Delay(20);if(!done())throw new TimeoutException("native voice manager test timeout");}
 void Snapshot(string directory,string name){using(var b=new Bitmap(Width,Height)){DrawToBitmap(b,new Rectangle(Point.Empty,Size));b.Save(Path.Combine(directory,name));}}

}
}
