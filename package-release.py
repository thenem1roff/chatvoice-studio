#!/usr/bin/env python3
"""Developer packaging. Only explicitly listed public inputs; never include private QA data."""
import hashlib, json, os, pathlib, re, subprocess, sys, zipfile
import prepare_assets
root=pathlib.Path(__file__).resolve().parent
def sha(p):
 h=hashlib.sha256()
 with p.open('rb') as f:
  for b in iter(lambda:f.read(1024*1024),b''):h.update(b)
 return h.hexdigest()
tag=re.search(r'PublishedTag="(v[0-9.]+(?:-rc\.[0-9]+)?)"',(root/"src/Updates.cs").read_text()).group(1)
files={n:root/n for n in ["README.md","START-HERE.txt","CHANGELOG.md","LICENSE"]}
files["ChatVoiceStudio.exe"]=root/"dist/ChatVoiceStudio.exe"
if os.name!="nt": raise SystemExit("Package only after the native Windows build")
# Read actual assembly metadata, without running the binary; never package QA_NEXT under the public tag.
version=re.fullmatch(r"v(\d+)\.(\d+)\.(\d+)(?:-rc\.(\d+))?",tag)
expected=".".join([*version.groups()[:3],version.group(4) or "0"])
env=dict(os.environ,CVS_PACKAGE_EXE=str(files["ChatVoiceStudio.exe"]))
# ReflectionOnlyLoadFrom and CustomAttributeData inspect metadata without invoking assembly code.
ps="[Reflection.AssemblyName]::GetAssemblyName($env:CVS_PACKAGE_EXE).Version.ToString(); ([Reflection.Assembly]::ReflectionOnlyLoadFrom($env:CVS_PACKAGE_EXE).GetCustomAttributesData() | Where-Object { $_.AttributeType.FullName -eq 'System.Reflection.AssemblyConfigurationAttribute' }).ConstructorArguments.Value"
actual=subprocess.check_output(["powershell.exe","-NoProfile","-NonInteractive","-Command",ps],env=env,text=True).strip().splitlines()
if actual!=[expected,"Release"]: raise SystemExit("Build assembly version/configuration does not match release tag")
# The optimized multi-architecture native artifact is mandatory for a public RC11.
# A baseline ZIP is explicitly named development-only and must never be published.
lock_path=root/"assets/qwen-native-lock.json"
lock=json.loads(lock_path.read_text(encoding="utf-8"))
baseline="--development-baseline" in sys.argv[1:]
if not any(a["kind"]=="native-zip" for a in lock["assets"]) and not baseline:
 raise SystemExit("RC11 public package blocked: optimized attested native artifact lock not yet installed")
# UI-only releases retain the exact publicly verified RC11 managed worker. This
# is independent of the old compiler's non-deterministic timestamp/MVID.
worker_pin="4404a3f6ca78c178d9da741dfe58a74424dbc7da81d0d2cf56e2f2fb81fa81ed"
for path,expected in {"assets/qwen-worker-rc11.exe":worker_pin,"dist/QwenWorker.exe":worker_pin,
                     "src/QwenNativeAbi.cs":"c95f8631569aaf0f55e896e0ce6af76a993ec6b19a7db6340e6e68a2f2dd2849","src/QwenNativeWorker.cs":"98bcfad177b6135497c1e7db8b591dbdc3c9cb09d1607c1f9a19b2fd82363700"}.items():
 if sha(root/path)!=expected: raise SystemExit("Pinned worker source/artifact mismatch: "+path)
# Inspect embedded resources via reflection-only metadata loading, not by executing the app.
ps_resources="$a=[Reflection.Assembly]::ReflectionOnlyLoadFrom($env:CVS_PACKAGE_EXE); foreach($n in @('ChatVoice.Assets.QwenWorker.exe','ChatVoice.Assets.QwenNativeLock.json')){$s=$a.GetManifestResourceStream($n); if(!$s){throw 'Missing resource'};try{$h=[Security.Cryptography.SHA256]::Create();try{[BitConverter]::ToString($h.ComputeHash($s)).Replace('-','').ToLowerInvariant()}finally{$h.Dispose()}}finally{$s.Dispose()}}"
resource_hashes=subprocess.check_output(["powershell.exe","-NoProfile","-NonInteractive","-Command",ps_resources],env=env,text=True).strip().splitlines()
if resource_hashes!=[sha(root/"dist/QwenWorker.exe"),sha(lock_path)]:
 raise SystemExit("Embedded Qwen worker / manifest binary mismatch")
binary=files["ChatVoiceStudio.exe"].read_bytes()
for test_marker in ("CHATVOICE_INSTALLER_QA_ID","InstallerTest","QaActive","TestTransport","QA - NEVER DISTRIBUTE"):
 if test_marker.encode("ascii") in binary or test_marker.encode("utf-16le") in binary:
  raise SystemExit("QA-only marker found in release executable")

for n,expected in prepare_assets.DLLS.items():
 p=root/"lib"/n
 assert sha(p)==expected,n
 files[n]=p
for n,expected in prepare_assets.FILES.items():
 path="voices/Supertonic3/"+n;p=root/path
 assert sha(p)==expected,n
 files[path]=p
for n in ["cpu.conf","README.md","LICENSE"]:
 path="voices/Supertonic3/"+n;files[path]=root/path
assert sha(files["voices/Supertonic3/cpu.conf"])=="b6e0ebd4e6bc24fc8d27a9c3c12e375c11dd2080509fff1a0bc13c8e208e02ba"
for n in ["DEPENDENCIES.md","DEVELOPMENT.md","LOCAL-ENGINE.md","QA-PUBLIC.md","SETUP.md","UPDATES.md","VOICES-AND-COSTS.md","VOICE-CORPUS.txt"]:
 files["docs/"+n]=root/"docs"/n
for n in ["ONNXRUNTIME-MIT.txt","ONNXRUNTIME-ThirdPartyNotices.txt","SHERPA-APACHE-2.0.txt","SUPERTONE-Code-MIT.txt","SUPERTONIC-OpenRAIL-M.txt","TERMS-SUPERTONIC-RU.md"]:
 files["licenses/"+n]=root/"licenses"/n
manifest="".join(sha(p)+"  "+n+"\n" for n,p in sorted(files.items()))
out=root/"dist"/("ChatVoice-Studio-"+tag+("-DEVELOPMENT-BASELINE" if baseline else "")+"-Windows-x64.zip")
with zipfile.ZipFile(out,"w",compression=zipfile.ZIP_DEFLATED,compresslevel=5,allowZip64=False) as z:
 for name,p in sorted(files.items()):z.write(p,name)
 z.writestr("SHA256SUMS.txt",manifest)
with zipfile.ZipFile(out) as z:
 assert z.testzip() is None
 assert z.read("SHA256SUMS.txt").decode()==manifest
 for name,p in files.items():assert hashlib.sha256(z.read(name)).hexdigest()==sha(p),name
(out.parent/(out.name+".sha256")).write_text(sha(out)+"  "+out.name+"\n",encoding="ascii")
print(out.name,out.stat().st_size,sha(out))
