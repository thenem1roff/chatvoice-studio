using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ChatVoice {
 // AppContainer with zero capability SIDs. No unsandboxed fallback. The restricted
 // token and job are verified before the first instruction and before sending voice/text.
 internal sealed class QwenSandbox:IDisposable {
  [StructLayout(LayoutKind.Sequential)]struct SecurityCapabilities{public IntPtr AppContainerSid,Capabilities;public uint CapabilityCount,Reserved;}
  [StructLayout(LayoutKind.Sequential)]struct SecurityAttributes{public int Length;public IntPtr Descriptor;[MarshalAs(UnmanagedType.Bool)]public bool Inherit;}
  [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Startup{public int cb;public string reserved,desktop,title;public int x,y,xs,ys,xc,yc,fill,flags;public short show,r2;public IntPtr p2,input,output,error;}
  [StructLayout(LayoutKind.Sequential)]struct StartupEx{public Startup si;public IntPtr attributes;}
  [StructLayout(LayoutKind.Sequential)]struct Proc{public IntPtr process,thread;public uint pid,tid;}
  [StructLayout(LayoutKind.Sequential)]struct BasicLimit{public long PerProcessUserTime,PerJobUserTime;public uint Flags;public UIntPtr MinWorking,MaxWorking;public uint ActiveProcessLimit;public UIntPtr Affinity;public uint PriorityClass,SchedulingClass;}
  [StructLayout(LayoutKind.Sequential)]struct IoCounters{public ulong ReadOperations,WriteOperations,OtherOperations,ReadBytes,WriteBytes,OtherBytes;}
  [StructLayout(LayoutKind.Sequential)]struct ExtendedLimit{public BasicLimit Basic;public IoCounters Io;public UIntPtr ProcessMemoryLimit,JobMemoryLimit,PeakProcessMemory,PeakJobMemory;}
  [DllImport("userenv.dll",CharSet=CharSet.Unicode)]static extern int CreateAppContainerProfile(string name,string display,string description,IntPtr capabilities,uint count,out IntPtr sid);
  [DllImport("userenv.dll",CharSet=CharSet.Unicode)]static extern int DeriveAppContainerSidFromAppContainerName(string name,out IntPtr sid);
  [DllImport("userenv.dll",CharSet=CharSet.Unicode)]static extern int DeleteAppContainerProfile(string name);
  [DllImport("userenv.dll",CharSet=CharSet.Unicode)]static extern int GetAppContainerFolderPath(string sid,out IntPtr path);
  [DllImport("advapi32.dll")]static extern IntPtr FreeSid(IntPtr sid);
  [DllImport("advapi32.dll",SetLastError=true)]static extern bool EqualSid(IntPtr a,IntPtr b);
  [DllImport("advapi32.dll",SetLastError=true)]static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
  [DllImport("advapi32.dll",SetLastError=true)]static extern bool GetTokenInformation(IntPtr token,int info,IntPtr buffer,uint size,out uint needed);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool InitializeProcThreadAttributeList(IntPtr list,int count,uint flags,ref IntPtr size);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool UpdateProcThreadAttribute(IntPtr list,uint flags,IntPtr attr,IntPtr value,IntPtr size,IntPtr prior,IntPtr returned);
  [DllImport("kernel32.dll")]static extern void DeleteProcThreadAttributeList(IntPtr list);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool CreatePipe(out IntPtr read,out IntPtr write,ref SecurityAttributes sa,uint size);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetHandleInformation(IntPtr handle,uint mask,uint flags);
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcessW(string app,StringBuilder cmd,IntPtr sa,IntPtr ta,[MarshalAs(UnmanagedType.Bool)]bool inherit,uint flags,IntPtr env,string cwd,ref StartupEx si,out Proc p);
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateJobObjectW(IntPtr sa,string name);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetInformationJobObject(IntPtr job,int info,IntPtr data,uint size);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool IsProcessInJob(IntPtr process,IntPtr job,out bool result);
  [DllImport("kernel32.dll",SetLastError=true)]static extern uint ResumeThread(IntPtr thread);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool TerminateProcess(IntPtr process,uint exitCode);
  [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(IntPtr h,uint ms);
  [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
  static IOException Denied(string action){return new IOException("Qwen3: не удалось обеспечить изолированный запуск ("+action+", Windows "+Marshal.GetLastWin32Error()+").");}
  static void Check(bool success,string action){if(!success)throw Denied(action);}
  static void Close(ref IntPtr handle){IntPtr h=System.Threading.Interlocked.Exchange(ref handle,IntPtr.Zero);if(h!=IntPtr.Zero)CloseHandle(h);}
  static void Free(ref IntPtr handle){if(handle!=IntPtr.Zero){Marshal.FreeHGlobal(handle);handle=IntPtr.Zero;}}
  static bool Within(string root,string path){root=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;return Path.GetFullPath(path).StartsWith(root,StringComparison.OrdinalIgnoreCase);}
  internal static void NoLinks(string path){for(string p=Path.GetFullPath(path);p!=null;){try{if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("Qwen3: путь содержит ссылку или junction.");}catch(FileNotFoundException){}catch(DirectoryNotFoundException){}string next=Path.GetDirectoryName(p);if(next==p)break;p=next;}}
  static string Hash(string s){using(var h=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-","").ToLowerInvariant();}
  internal static string Moniker(string pack){return "ChatVoiceQwen."+Hash(Path.GetFullPath(pack).ToLowerInvariant()).Substring(0,24);}
  static IntPtr Sid(string name){IntPtr sid;int hr=CreateAppContainerProfile(name,"ChatVoice Qwen local worker","Offline Qwen3 inference, no network capabilities",IntPtr.Zero,0,out sid);if(hr==unchecked((int)0x800700b7))hr=DeriveAppContainerSidFromAppContainerName(name,out sid);if(hr!=0||sid==IntPtr.Zero)throw new IOException("Qwen3: AppContainer недоступен ("+hr.ToString("X8")+").");return sid;}
  internal static void DeleteProfile(string pack){try{DeleteAppContainerProfile(Moniker(pack));}catch{}}
  static void ReadOnlyAcl(string path,SecurityIdentifier sid){NoLinks(path);var info=new DirectoryInfo(path);var acl=info.GetAccessControl();acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.ReadAndExecute,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));info.SetAccessControl(acl);}
  static string SandboxFolder(SecurityIdentifier sid){IntPtr path=IntPtr.Zero;try{int hr=GetAppContainerFolderPath(sid.Value,out path);if(hr!=0||path==IntPtr.Zero)throw new IOException("Qwen3: папка среды изоляции недоступна.");string value=Marshal.PtrToStringUni(path);if(String.IsNullOrEmpty(value))throw new IOException("Qwen3: пустая папка среды.");NoLinks(value);return value;}finally{if(path!=IntPtr.Zero)Marshal.FreeCoTaskMem(path);}}
  static IntPtr TokenInfo(IntPtr token,int type){uint size;GetTokenInformation(token,type,IntPtr.Zero,0,out size);if(size<4||size>1024*1024)throw Denied("token info size");var ptr=Marshal.AllocHGlobal((int)size);if(!GetTokenInformation(token,type,ptr,size,out size)){Marshal.FreeHGlobal(ptr);throw Denied("token info");}return ptr;}
  static void VerifyToken(IntPtr process,IntPtr sid){IntPtr token=IntPtr.Zero,app=IntPtr.Zero,caps=IntPtr.Zero,identity=IntPtr.Zero;try{Check(OpenProcessToken(process,0x0008,out token),"token");
    app=TokenInfo(token,29);caps=TokenInfo(token,30);identity=TokenInfo(token,31);
    if(Marshal.ReadInt32(app)!=1||Marshal.ReadInt32(caps)!=0||!EqualSid(Marshal.ReadIntPtr(identity),sid))throw new IOException("Qwen3: отказ запуска: токен не является AppContainer без capabilities.");
   }finally{Free(ref app);Free(ref caps);Free(ref identity);Close(ref token);}}
  static IntPtr NewJob(){var job=CreateJobObjectW(IntPtr.Zero,null);if(job==IntPtr.Zero)throw Denied("job");var info=new ExtendedLimit{Basic=new BasicLimit{Flags=0x2000}};IntPtr ptr=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(ExtendedLimit)));try{Marshal.StructureToPtr(info,ptr,false);if(!SetInformationJobObject(job,9,ptr,(uint)Marshal.SizeOf(typeof(ExtendedLimit))))throw Denied("kill-on-close");return job;}catch{CloseHandle(job);throw;}finally{Marshal.FreeHGlobal(ptr);}}
  static string Quote(string arg){if(arg==null||arg.IndexOf('\0')>=0||arg.IndexOf('"')>=0)throw new ArgumentException("Qwen3: недопустимый аргумент.");return "\""+arg.TrimEnd('\\')+(arg.EndsWith("\\",StringComparison.Ordinal)?"\\\\":"")+"\"";}
  static IntPtr EnvironmentBlock(string exe,string sandbox,bool nativeGpu,bool noGraphs,string gpuUuid){
   string win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);if(String.IsNullOrEmpty(win))throw new IOException("Qwen3: Windows path unavailable.");
   string temp=Path.Combine(sandbox,"Temp");Directory.CreateDirectory(temp);NoLinks(temp);
   var env=new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase){{"SystemRoot",win},{"WINDIR",win},{"PATH",Path.GetDirectoryName(exe)+";"+Path.Combine(win,"System32")},{"LOCALAPPDATA",sandbox},{"APPDATA",sandbox},{"USERPROFILE",sandbox},{"HOME",sandbox},{"TEMP",temp},{"TMP",temp},{"HF_HOME",Path.Combine(sandbox,"hf")},{"TORCH_HOME",Path.Combine(sandbox,"torch")},{"NUMBA_CACHE_DIR",Path.Combine(sandbox,"numba")},{"HF_HUB_OFFLINE","1"},{"TRANSFORMERS_OFFLINE","1"},{"HF_DATASETS_OFFLINE","1"},{"HF_HUB_DISABLE_TELEMETRY","1"},{"DO_NOT_TRACK","1"},{"GRADIO_ANALYTICS_ENABLED","False"},{"WANDB_MODE","disabled"},{"PYTHONNOUSERSITE","1"},{"PYTHONDONTWRITEBYTECODE","1"},{"TOKENIZERS_PARALLELISM","false"},{"OMP_NUM_THREADS","2"},{"MKL_NUM_THREADS","2"}};
   if(nativeGpu){env.Add("GGML_BACKEND","CUDA0");env.Add("QWENTTS_CPU_THREADS","2");if(gpuUuid!=null&&!System.Text.RegularExpressions.Regex.IsMatch(gpuUuid,@"\AGPU-[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z"))throw new IOException("Qwen3: неверный NVIDIA UUID.");env.Add("CUDA_DEVICE_ORDER","PCI_BUS_ID");env.Add("CUDA_VISIBLE_DEVICES",gpuUuid??"0");env.Add("CUDA_CACHE_DISABLE","1");if(noGraphs)env.Add("GGML_CUDA_DISABLE_GRAPHS","1");}
   return Marshal.StringToHGlobalUni(string.Join("\0",env.Select(x=>x.Key+"="+x.Value))+"\0\0");
  }
  IntPtr process,job;int disposed;public readonly Stream Input,Output,Error;public readonly uint Pid;
  QwenSandbox(Proc proc,IntPtr jobHandle,FileStream input,FileStream output,FileStream error){process=proc.process;job=jobHandle;Pid=proc.pid;Input=input;Output=output;Error=error;}
  public bool Alive{get{return process!=IntPtr.Zero&&WaitForSingleObject(process,0)==258;}}
  internal static QwenSandbox Launch(string pack,string exe,string[] args,bool nativeGpu=false,bool noGraphs=false,string gpuUuid=null){
   if(Environment.OSVersion.Platform!=PlatformID.Win32NT||!Environment.Is64BitProcess)throw new IOException("Qwen3: требуется Windows x64.");
   pack=Path.GetFullPath(pack);exe=Path.GetFullPath(exe);if(!Within(pack,exe)||!File.Exists(exe))throw new IOException("Qwen3: отсутствует проверенный runtime.");NoLinks(pack);NoLinks(exe);
   IntPtr sid=IntPtr.Zero,attributes=IntPtr.Zero,capPtr=IntPtr.Zero,handlesPtr=IntPtr.Zero,env=IntPtr.Zero,job=IntPtr.Zero,childIn=IntPtr.Zero,parentIn=IntPtr.Zero,parentOut=IntPtr.Zero,childOut=IntPtr.Zero,parentErr=IntPtr.Zero,childErr=IntPtr.Zero;
   Proc proc=new Proc();bool init=false;FileStream input=null,output=null,error=null;
   try{
    sid=Sid(Moniker(pack));var identity=new SecurityIdentifier(sid);ReadOnlyAcl(pack,identity);string folder=SandboxFolder(identity);env=EnvironmentBlock(exe,folder,nativeGpu,noGraphs,gpuUuid);
    var sa=new SecurityAttributes{Length=Marshal.SizeOf(typeof(SecurityAttributes)),Inherit=true};
    Check(CreatePipe(out childIn,out parentIn,ref sa,0),"stdin pipe");Check(CreatePipe(out parentOut,out childOut,ref sa,0),"stdout pipe");Check(CreatePipe(out parentErr,out childErr,ref sa,0),"stderr pipe");
    Check(SetHandleInformation(parentIn,1,0)&&SetHandleInformation(parentOut,1,0)&&SetHandleInformation(parentErr,1,0),"parent handles");
    IntPtr len=IntPtr.Zero;InitializeProcThreadAttributeList(IntPtr.Zero,2,0,ref len);if(len==IntPtr.Zero)throw Denied("attribute length");
    attributes=Marshal.AllocHGlobal(len);Check(InitializeProcThreadAttributeList(attributes,2,0,ref len),"attribute list");init=true;
    capPtr=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(SecurityCapabilities)));Marshal.StructureToPtr(new SecurityCapabilities{AppContainerSid=sid,CapabilityCount=0},capPtr,false);
    Check(UpdateProcThreadAttribute(attributes,0,new IntPtr(0x00020009),capPtr,new IntPtr(Marshal.SizeOf(typeof(SecurityCapabilities))),IntPtr.Zero,IntPtr.Zero),"security capabilities");
    handlesPtr=Marshal.AllocHGlobal(3*IntPtr.Size);Marshal.WriteIntPtr(handlesPtr,0,childIn);Marshal.WriteIntPtr(handlesPtr,IntPtr.Size,childOut);Marshal.WriteIntPtr(handlesPtr,2*IntPtr.Size,childErr);
    Check(UpdateProcThreadAttribute(attributes,0,new IntPtr(0x00020002),handlesPtr,new IntPtr(3*IntPtr.Size),IntPtr.Zero,IntPtr.Zero),"handle whitelist");
    var si=new StartupEx{si=new Startup{cb=Marshal.SizeOf(typeof(StartupEx)),flags=0x100,input=childIn,output=childOut,error=childErr},attributes=attributes};
    var cmd=new StringBuilder(Quote(exe)+" "+string.Join(" ",(args??new string[0]).Select(Quote)));
    Check(CreateProcessW(exe,cmd,IntPtr.Zero,IntPtr.Zero,true,0x00080000|0x08000000|0x00000400|4,env,Path.GetDirectoryName(exe),ref si,out proc),"CreateProcess");
    VerifyToken(proc.process,sid);job=NewJob();Check(AssignProcessToJobObject(job,proc.process),"assign job");bool inJob;Check(IsProcessInJob(proc.process,job,out inJob)&&inJob,"verify job");
    Close(ref childIn);Close(ref childOut);Close(ref childErr);
    input=new FileStream(new SafeFileHandle(parentIn,true),FileAccess.Write,4096,false);parentIn=IntPtr.Zero;
    output=new FileStream(new SafeFileHandle(parentOut,true),FileAccess.Read,4096,false);parentOut=IntPtr.Zero;
    error=new FileStream(new SafeFileHandle(parentErr,true),FileAccess.Read,4096,false);parentErr=IntPtr.Zero;
    if(ResumeThread(proc.thread)==UInt32.MaxValue)throw Denied("resume");Close(ref proc.thread);
    var result=new QwenSandbox(proc,job,input,output,error);proc.process=IntPtr.Zero;job=IntPtr.Zero;input=output=error=null;return result;
   }catch{if(proc.process!=IntPtr.Zero)TerminateProcess(proc.process,1);if(input!=null)input.Dispose();if(output!=null)output.Dispose();if(error!=null)error.Dispose();throw;}
   finally{Close(ref proc.thread);Close(ref proc.process);Close(ref job);Close(ref childIn);Close(ref parentIn);Close(ref parentOut);Close(ref childOut);Close(ref parentErr);Close(ref childErr);if(init)DeleteProcThreadAttributeList(attributes);Free(ref attributes);Free(ref capPtr);Free(ref handlesPtr);Free(ref env);if(sid!=IntPtr.Zero)FreeSid(sid);}
  }
  public void Terminate(){Close(ref job);}
  public void Dispose(){if(System.Threading.Interlocked.Exchange(ref disposed,1)!=0)return;Terminate();try{Input.Dispose();}catch{}try{Output.Dispose();}catch{}try{Error.Dispose();}catch{}if(process!=IntPtr.Zero){if(WaitForSingleObject(process,5000)!=0)throw new IOException("Qwen3: процесс GPU не подтвердил завершение. Закройте приложение, проверьте драйвер NVIDIA. Повторный запуск модели заблокирован.");Close(ref process);}}
 }
}
