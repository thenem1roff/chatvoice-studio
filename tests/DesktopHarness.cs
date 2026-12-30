// Launch the real GUI on a newly-created private desktop. No SwitchDesktop, keyboard simulation or screen capture of any other application.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
class DesktopHarness{
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Startup{public int cb;public string reserved,desktop,title;public int x,y,xs,ys,xc,yc,fill,flags;public short show,r2;public IntPtr p2,input,output,error;}
 [StructLayout(LayoutKind.Sequential)]struct Proc{public IntPtr process,thread;public uint pid,tid;}
 [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateDesktop(string name,string device,IntPtr mode,uint flags,uint access,IntPtr sec);
 [DllImport("user32.dll",SetLastError=true)]static extern bool CloseDesktop(IntPtr h);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcess(string app,StringBuilder cmd,IntPtr sa,IntPtr ta,bool inherit,uint flags,IntPtr env,string cwd,ref Startup si,out Proc p);
 [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(IntPtr h,uint ms);
 [DllImport("kernel32.dll")]static extern bool GetExitCodeProcess(IntPtr h,out uint code);
 [DllImport("kernel32.dll")]static extern bool TerminateProcess(IntPtr h,uint code);
 [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
 public static int Main(string[] a){if(a.Length!=2)return 2;string exe=Path.GetFullPath(a[0]),outDir=Path.GetFullPath(a[1]);Directory.CreateDirectory(outDir);string unique="ChatVoiceQA"+Guid.NewGuid().ToString("N");var desk=CreateDesktop(unique,null,IntPtr.Zero,0,0x01ff,IntPtr.Zero);if(desk==IntPtr.Zero){Console.WriteLine("CreateDesktop failed: "+Marshal.GetLastWin32Error());return 2;}try{Startup st=new Startup{cb=Marshal.SizeOf(typeof(Startup)),desktop=unique};Proc p;var cmd=new StringBuilder("\""+exe+"\" --desktop-qa --result \""+Path.Combine(outDir,"windows-acceptance.txt")+"\" --output \""+outDir+"\"");if(!CreateProcess(exe,cmd,IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,Path.GetDirectoryName(exe),ref st,out p)){Console.WriteLine("CreateProcess failed: "+Marshal.GetLastWin32Error());return 2;}try{if(WaitForSingleObject(p.process,45000)!=0){TerminateProcess(p.process,3);Console.WriteLine("child timed out");return 3;}uint code;GetExitCodeProcess(p.process,out code);return (int)code;}finally{CloseHandle(p.thread);CloseHandle(p.process);}}finally{CloseDesktop(desk);}}
}