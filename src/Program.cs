using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using System.Reflection;
using System.Runtime.InteropServices;
[assembly:AssemblyTitle("ChatVoice Studio")]
[assembly:AssemblyDescription("Русский клиент Twitch Chat TTS для Windows")]
[assembly:AssemblyCompany("ChatVoice Studio")]
#if QA
[assembly:AssemblyConfiguration("QA - NEVER DISTRIBUTE")]
#else
[assembly:AssemblyConfiguration("Release")]
#endif
#if QA_NEXT
[assembly:AssemblyVersion("1.0.0.15")]
#else
[assembly:AssemblyVersion("1.0.0.14")]
#endif
namespace ChatVoice {
class Program{
 [STAThread]static int Main(string[] args){if(Environment.OSVersion.Platform!=PlatformID.Win32NT)return 2;
#if QA
 Installer.QaProfile();
#endif
 if(args.Length==2&&(args[0]=="--apply-update"||args[0]=="--recover-update")){ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;return Installer.RunHelper(args[0],args[1]);}
 ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
 bool bootRequested=args.Length==2&&args[0]=="--update-start";Installer.Boot boot=null;
 bool isolated=Array.IndexOf(args,"--self-test")>=0||Array.IndexOf(args,"--ui-smoke")>=0||Array.IndexOf(args,"--voice-samples")>=0||Array.IndexOf(args,"--desktop-qa")>=0;
 if(isolated)Paths.Root=Path.Combine(Path.GetTempPath(),"ChatVoice-QA-"+Guid.NewGuid().ToString("N"));
 if(!bootRequested&&Installer.Busy()){if(!isolated)MessageBox.Show("Обновление ChatVoice уже выполняется. Дождитесь перезапуска.","ChatVoice");return 2;}
 bool own;using(var mutex=new Mutex(true,isolated?"Local\\ChatVoice-QA-"+Guid.NewGuid():Installer.AppMutex,out own)){if(!own){MessageBox.Show("ChatVoice уже работает. Откройте его из области уведомлений.","ChatVoice");return 0;}
 try{if(bootRequested){boot=new Installer.Boot(Installer.CurrentInstall,args[1]);}else if(!isolated&&Installer.StartRecoveryIfNeeded(Installer.CurrentInstall))return 0;else if(isolated&&File.Exists(Installer.MarkerPath(Installer.CurrentInstall)))return 2;Directory.CreateDirectory(Paths.Root);string settings=Paths.FileOf("settings.json");bool fresh=!File.Exists(settings)&&!File.Exists(settings+".bak");var c=J.LoadProfile(settings,()=>new Config());if(fresh&&!isolated&&NeuralPack.Present())c.Provider="Supertonic";c.Validate();
 if(Array.IndexOf(args,"--self-test")>=0)return SelfTest(args);if(Array.IndexOf(args,"--voice-samples")>=0)return Samples(args);
 using(var e=Engine.ForUi(c,Paths.FileOf("usage.json")))using(var ui=new MainWin(c,e,!isolated&&Array.IndexOf(args,"--tray")>=0,()=>{if(boot==null||boot.Committed)J.Atomic(settings,J.WriteProfile(c));})){if(boot!=null){ui.DeferStartupConnect=true;ui.Enabled=false;ui.Shown+=async (sender,ev)=>{try{
#if QA
 if(Installer.QaActive&&Environment.GetEnvironmentVariable("CHATVOICE_INSTALLER_QA_SCENARIO")=="timeout"){Installer.QaReport("NEW_PROCESS_HANG_SIMULATED");return;}
#endif
 if(!ui.Visible||!await boot.Shown()){ui.ExitForUpdate();return;}ui.ResumeAfterUpdate();
#if QA
 if(Installer.QaActive){Installer.QaReport("GUI_RESTARTED "+ReleaseUpdater.CurrentTag);await System.Threading.Tasks.Task.Delay(3000);ui.ExitForUpdate();Installer.QaReport("RESTART_TEST_DONE");}
#endif
 }catch{ui.ExitForUpdate();}};}bool smoke=Array.IndexOf(args,"--ui-smoke")>=0;if(smoke){ui.Opacity=0;ui.ShowInTaskbar=false;ui.SuppressFocus=true;}if(smoke)ui.Shown+=(s,a)=>ui.BeginInvoke((Action)(()=>ui.Smoke(args)));if(Array.IndexOf(args,"--desktop-qa")>=0)ui.Shown+=(s,a)=>ui.BeginInvoke((Action)(()=>ui.DesktopTest(args)));
#if QA
 if(Installer.QaActive&&!bootRequested){if(Array.IndexOf(args,"--installer-qa")>=0)ui.Shown+=(s,a)=>ui.BeginInvoke((Action)ui.InstallerTest);else ui.Shown+=(s,a)=>ui.BeginInvoke((Action)(()=>{Installer.QaReport("GUI_ROLLBACK "+ReleaseUpdater.CurrentTag);ui.ExitForUpdate();Installer.QaReport("RESTART_TEST_DONE");}));}
#endif
 Application.Run(ui);}return Environment.ExitCode;}
 catch(Exception ex){
#if QA
 if(Installer.QaActive){Installer.QaReport("APP_ERROR "+ex.GetType().Name+" "+ex.Message);return 1;}
#endif
 if(!isolated)MessageBox.Show("ChatVoice не запущен: "+Engine.Safe(ex)+"\nНастройки не перезаписаны.","ChatVoice Studio");else Report(args,"FAIL "+ex.GetType().Name);return 1;}finally{if(boot!=null)boot.Dispose();if(isolated)try{Directory.Delete(Paths.Root,true);}catch{}}}}
 static int Samples(string[] args){int i=Array.IndexOf(args,"--output");if(i<0||i+1>=args.Length)return 2;string dir=args[i+1];Directory.CreateDirectory(dir);int got=0;using(var synth=new System.Speech.Synthesis.SpeechSynthesizer()){var voices=synth.GetInstalledVoices();foreach(string lang in new[]{"ru","en"}){System.Speech.Synthesis.InstalledVoice match=null;foreach(var v in voices)if(v.Enabled&&v.VoiceInfo.Culture.TwoLetterISOLanguageName==lang){match=v;break;}if(match==null){Report(args,lang+": not installed");continue;}synth.SelectVoice(match.VoiceInfo.Name);string f=Path.Combine(dir,"Windows-"+lang+".wav");synth.SetOutputToWaveFile(f);var timer=System.Diagnostics.Stopwatch.StartNew();synth.Speak(lang=="ru"?"Привет, чат! Один раунд до финала. На таймере две минуты.":"Hi, chat! One round until the final. The timer shows two minutes.");synth.SetOutputToNull();if(new FileInfo(f).Length<=44)throw new IOException();Report(args,lang+" synthetic phrase -> WAV; "+match.VoiceInfo.Name+"; generation_ms="+timer.ElapsedMilliseconds+" bytes="+new FileInfo(f).Length);got++;}}return got>0?0:3;}
 static int SelfTest(string[] args){Vault.Set("diagnostic-only","synthetic-value");bool ok=Vault.Get("diagnostic-only")=="synthetic-value"&&!File.ReadAllText(Paths.FileOf("vault.dat")).Contains("synthetic-value");var d=Wave.Devices();var v=Sys.Voices();Report(args,(ok?"PASS":"FAIL")+" DPAPI synthetic roundtrip; waveOut endpoints="+d.Length+" SAPI voices="+v.Length+"; process x64="+Environment.Is64BitProcess);return ok?0:1;}
 public static void Report(string[] args,string line){int n=Array.IndexOf(args,"--result");if(n>=0&&n+1<args.Length)File.AppendAllText(args[n+1],line+Environment.NewLine);}
}}
