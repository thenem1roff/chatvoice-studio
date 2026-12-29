#!/usr/bin/env python3
"""Developer packaging. Only explicitly listed public inputs; never include private QA data."""
import hashlib, pathlib, re, zipfile
import prepare_assets
root=pathlib.Path(__file__).resolve().parent
def sha(p):
 h=hashlib.sha256()
 with p.open('rb') as f:
  for b in iter(lambda:f.read(1024*1024),b''):h.update(b)
 return h.hexdigest()
tag=re.search(r'CurrentTag="(v[0-9.]+(?:-rc\.[0-9]+)?)"',(root/"src/Updates.cs").read_text()).group(1)
files={n:root/n for n in ["README.md","START-HERE.txt","CHANGELOG.md","LICENSE"]}
files["ChatVoiceStudio.exe"]=root/"dist/ChatVoiceStudio.exe"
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
out=root/"dist"/("ChatVoice-Studio-"+tag+"-Windows-x64.zip")
with zipfile.ZipFile(out,"w",compression=zipfile.ZIP_DEFLATED,compresslevel=5,allowZip64=False) as z:
 for name,p in sorted(files.items()):z.write(p,name)
 z.writestr("SHA256SUMS.txt",manifest)
with zipfile.ZipFile(out) as z:
 assert z.testzip() is None
 assert z.read("SHA256SUMS.txt").decode()==manifest
 for name,p in files.items():assert hashlib.sha256(z.read(name)).hexdigest()==sha(p),name
(out.parent/(out.name+".sha256")).write_text(sha(out)+"  "+out.name+"\n",encoding="ascii")
print(out.name,out.stat().st_size,sha(out))
