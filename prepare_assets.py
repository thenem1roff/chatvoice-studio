#!/usr/bin/env python3
"""Developer-only: restore verified assets from the companion portable ZIP or the exact upstream archive."""
import argparse, hashlib, io, pathlib, tarfile, urllib.request, zipfile
ROOT=pathlib.Path(__file__).resolve().parent
DEST=ROOT/"voices"/"Supertonic3"
URL="https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/sherpa-onnx-supertonic-3-tts-int8-2026-05-11.tar.bz2"
ARCHIVE_HASH="82fa96f91c4ef8abaae3a14a3f4153facf88bed821d1f7331cec2700f432c427"
FILES={
"duration_predictor.int8.onnx":"c3eb91414d5ff8a7a239b7fe9e34e7e2bf8a8140d8375ffb14718b1c639325db",
"text_encoder.int8.onnx":"c7befd5ea8c3119769e8a6c1486c4edc6a3bc8365c67621c881bbb774b9902ff",
"vector_estimator.int8.onnx":"20cd86fa5c6effedfda0e7cffe5b0569ca401c440a0c3a1d72bf39286c0db3fd",
"vocoder.int8.onnx":"e923d60f53f95eb1ce235f1dc33ec56d9c057823c96fa6f8acf98f32b0da6152",
"unicode_indexer.bin":"8402ca48e5189a8950138580b0fff64db6f072f24ac07cd54ba8b2fbb9883b30",
"profiles/voice.bin":"67d5209b0ee8ce6c74105ffbe12fe6a7628aea3b4ba2fcb308a4a67938a93ce8",
"tts.json":"42078d3aef1cd43ab43021f3c54f47d2d75ceb4e75f627f118890128b06a0d09"
}
def sha(data): return hashlib.sha256(data).hexdigest()
def write(name,data):
 if sha(data)!=FILES[name]:raise ValueError("Invalid asset "+name)
 out=DEST/pathlib.PurePosixPath(name);out.parent.mkdir(parents=True,exist_ok=True);out.write_bytes(data)
 print("Verified",name,len(data))
DLLS={
 "sherpa-onnx.dll":"07d1ecb38c5fd1fe066f6070d3436007b2704167b766d1231bf7f52f6999946b",
 "sherpa-onnx-c-api.dll":"ed3560d8abd22766f97c873c00e51701fa92be2a2b9a20646e21a8cde681fb6a",
 "onnxruntime.dll":"7f66f939a881baf4f46a2216496798edf4a1429878b646d12674aa62f27d8a25"
}
PACKS=[
 ("org.k2fsa.sherpa.onnx",222100,"899d99b2d6dac47490771872c9317238077fd2a931b2df705d82620ee820687d",{"sherpa-onnx.dll":"lib/net45/sherpa-onnx.dll"}),
 ("org.k2fsa.sherpa.onnx.runtime.win-x64",9050858,"0be6ec94ff038281433a58a7f88d28f44efd33f6b2e7d72d2200e02df3f7d40d",{"sherpa-onnx-c-api.dll":"runtimes/win-x64/native/sherpa-onnx-c-api.dll","onnxruntime.dll":"runtimes/win-x64/native/onnxruntime.dll"})
]
def dll(name,data):
 if sha(data)!=DLLS[name]:raise ValueError("Invalid DLL "+name)
 out=ROOT/"lib"/name;out.parent.mkdir(parents=True,exist_ok=True);out.write_bytes(data)
 print("Verified",name,len(data))
def fetch(url,size,expected):
 with urllib.request.urlopen(url,timeout=120) as r:data=r.read(size+1)
 if len(data)!=size or sha(data)!=expected:raise ValueError("Wrong official archive/hash")
 return data
def main():
 ap=argparse.ArgumentParser();ap.add_argument("--portable",type=pathlib.Path,help="Use supplied portable ZIP instead of network");a=ap.parse_args()
 if a.portable:
  with zipfile.ZipFile(a.portable) as z:
   for n in FILES:write(n,z.read("voices/Supertonic3/"+n))
   for n in DLLS:dll(n,z.read(n))
 else:
  data=fetch(URL,128774318,ARCHIVE_HASH)
  with tarfile.open(fileobj=io.BytesIO(data),mode="r:bz2") as z:
   folder="sherpa-onnx-supertonic-3-tts-int8-2026-05-11"
   for n in FILES:
    item=z.getmember(folder+"/"+pathlib.PurePosixPath(n).name)
    if not item.isfile():raise ValueError("Not a regular asset")
    write(n,z.extractfile(item).read())
  for ident,size,expected,files in PACKS:
   url="https://api.nuget.org/v3-flatcontainer/"+ident+"/2.0.4/"+ident+".2.0.4.nupkg"
   with zipfile.ZipFile(io.BytesIO(fetch(url,size,expected))) as z:
    for name,member in files.items():dll(name,z.read(member))
if __name__=="__main__":main()

