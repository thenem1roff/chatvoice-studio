// Test-only Windows process harness on a new private desktop. No SwitchDesktop or global input.
using System;using System.IO;using System.Runtime.InteropServices;using System.Text;using System.Diagnostics;using System.Threading;
class InstallerProcessQA{
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Startup{public int cb;public string reserved,desktop,title;public int x,y,xs,ys,xc,yc,fill,flags;public short show,r2;public IntPtr p2,input,output,error;}
 [StructLayout(LayoutKind.Sequential)]struct Proc{public IntPtr process,thread;public uint pid,tid;}
 [StructLayout(LayoutKind.Sequential)]struct Basic{public long perProcess,perJob;public uint flags;public UIntPtr min,max;public uint active;public UIntPtr affinity;public uint priority,scheduling;}
 [StructLayout(LayoutKind.Sequential)]struct Counters{public ulong readOps,writeOps,otherOps,readBytes,writeBytes,otherBytes;}
 [StructLayout(LayoutKind.Sequential)]struct Extended{public Basic basic;public Counters counters;public UIntPtr processMemory,jobMemory,peakProcess,peakJob;}
 [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateDesktop(string n,string d,IntPtr mode,uint flags,uint access,IntPtr sec);
 [DllImport("user32.dll")]static extern bool CloseDesktop(IntPtr h);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcess(string app,StringBuilder cmd,IntPtr sa,IntPtr ta,bool inherit,uint flags,IntPtr env,string cwd,ref Startup si,out Proc p);
 [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr CreateJobObject(IntPtr attrs,string name);
 [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetInformationJobObject(IntPtr job,int info,ref Extended data,int size);
 [DllImport("kernel32.dll",SetLastError=true)]static extern bool AssignProcessToJobObject(IntPtr job,IntPtr p);
 [DllImport("kernel32.dll")]static extern uint ResumeThread(IntPtr thread);
 [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(IntPtr h,uint ms);
 [DllImport("kernel32.dll")]static extern bool TerminateProcess(IntPtr h,uint code);
 [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
 static string ReadResult(string path){try{return File.ReadAllText(path);}catch{return "";}}
 static void Check(bool v,string reason){if(!v)throw new Exception(reason+" Win32 "+Marshal.GetLastWin32Error());}
 public static int Main(string[] a){
  if(a.Length!=4)return 2;string exe=Path.GetFullPath(a[0]),root=Path.GetFullPath(a[1]),scenario=a[2],id=a[3];
  Environment.SetEnvironmentVariable("CHATVOICE_INSTALLER_QA_ROOT",root);Environment.SetEnvironmentVariable("CHATVOICE_INSTALLER_QA_ID",id);Environment.SetEnvironmentVariable("CHATVOICE_INSTALLER_QA_SCENARIO",scenario);
  string unique="ChatVoiceInstallerQA"+Guid.NewGuid().ToString("N");var desk=CreateDesktop(unique,null,IntPtr.Zero,0,0x01ff,IntPtr.Zero);var job=CreateJobObject(IntPtr.Zero,null);
  try{
   Check(desk!=IntPtr.Zero&&job!=IntPtr.Zero,"desktop/job");var data=new Extended{basic=new Basic{flags=0x2000}};Check(SetInformationJobObject(job,9,ref data,Marshal.SizeOf(typeof(Extended))),"job limit");
   var si=new Startup{cb=Marshal.SizeOf(typeof(Startup)),desktop=unique};Proc p;var cmd=new StringBuilder("\""+exe+"\""+(scenario=="recovery"?"":" --installer-qa"));
   Check(CreateProcess(exe,cmd,IntPtr.Zero,IntPtr.Zero,false,4,IntPtr.Zero,Path.GetDirectoryName(exe),ref si,out p),"create QA process");
   try{if(!AssignProcessToJobObject(job,p.process)){TerminateProcess(p.process,3);throw new Exception("could not isolate child job");}Check(ResumeThread(p.thread)!=uint.MaxValue,"resume");
    string log=Path.Combine(root,"result.txt");var watch=Stopwatch.StartNew();while(watch.Elapsed.TotalSeconds<150){string report=ReadResult(log);if(report.Contains("RESTART_TEST_DONE")){Console.WriteLine(report);Check(WaitForSingleObject(p.process,5000)==0,"old process fully exited");bool correct=scenario=="success"?report.Contains("CACHED_ZIP_VERIFIED_IN_UI")&&report.Contains("HELPER_COMMITTED")&&report.Contains("GUI_RESTARTED v1.0.0-rc.15"):report.Contains("HELPER_RESTORED True")&&report.Contains("GUI_ROLLBACK v1.0.0-rc.14");Check(correct,"wrong restart result");return 0;}if(report.Contains("PREPARE_FAILED")||(report.Contains("APP_ERROR")&&scenario!="wrong-version"))throw new Exception(report);Thread.Sleep(250);}
    throw new Exception("test timeout: "+ReadResult(log));
   }finally{CloseHandle(p.thread);CloseHandle(p.process);}
  }catch(Exception e){Console.WriteLine(e.Message);return 1;}finally{if(job!=IntPtr.Zero)CloseHandle(job);if(desk!=IntPtr.Zero)CloseDesktop(desk);}
 }
}
