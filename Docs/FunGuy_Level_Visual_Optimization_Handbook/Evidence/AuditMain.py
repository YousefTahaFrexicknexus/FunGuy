import subprocess,re,hashlib,json
from pathlib import Path
from collections import Counter,defaultdict
base=Path(__file__).resolve().parent
ROOT=Path.cwd()
def git(*a):return subprocess.check_output(["git",*a])
tree={}
for row in git("ls-tree","-r","-z","main").split(b"\0"):
 if not row:continue
 x,p=row.split(b"\t",1);tree[p.decode("utf8")]=x.split()[2].decode()
proc=subprocess.Popen(["git","cat-file","--batch"],stdin=subprocess.PIPE,stdout=subprocess.PIPE)
def blob(sha):
 proc.stdin.write((sha+"\n").encode());proc.stdin.flush()
 h=proc.stdout.readline().split()
 if len(h)!=3:raise RuntimeError(h)
 b=proc.stdout.read(int(h[2]));proc.stdout.read(1);return b
def resolve(path):
 if path not in tree:return None
 b=blob(tree[path])
 if b.startswith(b"version https://git-lfs.github.com/spec/v1"):
  h=re.search(rb"oid sha256:([0-9a-f]+)",b)[1].decode()
  f=ROOT/".git/lfs/objects"/h[:2]/h[2:4]/h
  if not f.is_file():return None
  b=f.read_bytes()
  assert hashlib.sha256(b).hexdigest()==h
 return b.decode("utf-8-sig",errors="replace")
guid={}
# Meta map from actual main tree, not current checkout. All asset metas are small Git blobs.
for p,sha in tree.items():
 if not p.startswith("Assets/") or not p.endswith(".meta"):continue
 b=blob(sha)
 m=re.search(rb"(?m)^guid: ([0-9a-f]{32})",b)
 if m:guid[m[1].decode()]=p[:-5]
def asset(g):return guid.get(g,g)
def fget(b,k):
 m=re.search(r"(?m)^  "+re.escape(k)+r":\s*(.*)$",b)
 return m[1].strip() if m else None
def docs(s):
 matches=list(re.finditer(r"(?m)^--- !u!(\d+) &(-?\d+)(?: stripped)?\s*\n",s))
 return [(int(m[1]),m[2],s[m.end():matches[i+1].start() if i+1<len(matches) else len(s)]) for i,m in enumerate(matches)]
def ref(x):
 m=re.search(r"guid: ([0-9a-f]{32})",x or "")
 return asset(m[1]) if m else x
types={1:"GameObject",4:"Transform",20:"Camera",23:"MeshRenderer",33:"MeshFilter",54:"Rigidbody",64:"MeshCollider",65:"BoxCollider",81:"AudioListener",82:"AudioSource",95:"Animator",108:"Light",114:"MonoBehaviour",135:"SphereCollider",136:"CapsuleCollider",137:"SkinnedMeshRenderer",198:"ParticleSystem",199:"ParticleSystemRenderer",205:"LODGroup",1001:"PrefabInstance"}
def audit(path,s,branch="main"):
 if s is None:return {"missing":True}
 ds=docs(s);objs={i:fget(b,"m_Name") for c,i,b in ds if c==1}
 def name(b):
  g=fget(b,"m_GameObject") or "";m=re.search(r"fileID: (-?\d+)",g)
  return objs.get(m[1],g) if m else "unknown"
 counts=Counter(types.get(c,str(c)) for c,i,b in ds)
 out={"path":path,"branch":branch,"direct_yaml_components":dict(counts),"prefab_instances":{},"lights":[],"cameras":[],"volumes":[],"scripts":[],"renderer_cast_flags":dict(Counter(fget(b,"m_CastShadows") or "unspecified" for c,i,b in ds if c in (23,137,199))),"override_counts":{},"render_settings":{},"direct_root_names":[]}
 refs=Counter()
 for c,i,b in ds:
  if c==1001:
   x=fget(b,"m_SourcePrefab")
   if x:refs[ref(x)]+=1
  elif c==108:
   out["lights"].append(dict(name=name(b),**{k:fget(b,k) for k in ["m_Enabled","m_Type","m_Color","m_Intensity","m_Range","m_Lightmapping","m_BounceIntensity","m_Shadows"]}))
  elif c==20:
   out["cameras"].append(dict(name=name(b),**{k:fget(b,k) for k in ["m_Enabled","m_Depth","m_CullingMask","near clip plane","far clip plane","field of view","m_HDR","m_AllowMSAA","m_TargetTexture","m_RenderingPath"]}))
  elif c==114:
   script=ref(fget(b,"m_Script"))
   if script is None:continue
   if "Volume" in str(script) or "sharedProfile:" in b or "m_IsGlobal:" in b:
    out["volumes"].append(dict(name=name(b),script=script,**{k:ref(fget(b,k)) if "Profile" in k else fget(b,k) for k in ["m_IsGlobal","isGlobal","priority","blendDistance","weight","sharedProfile","m_SharedProfile","m_Enabled"]}))
   fields={k:fget(b,k) for k in ["m_RenderPostProcessing","m_Antialiasing","m_AntialiasingQuality","m_RendererIndex","m_RequiresDepthTextureOption","m_RequiresOpaqueTextureOption","m_VolumeLayerMask","m_VolumeTrigger","m_CameraType","generationProfile","profile","environmentProfile","blockLength","blocksAhead","blocksBehind","maxDistance","spawnAheadDistance","despawnBehindDistance"]}
   out["scripts"].append(dict(name=name(b),script=script,fields={k:v for k,v in fields.items() if v is not None}))
  elif c==104:
   out["render_settings"]={k:ref(fget(b,k)) if k in ["m_SkyboxMaterial","m_Sun"] else fget(b,k) for k in ["m_Fog","m_FogColor","m_FogMode","m_FogDensity","m_LinearFogStart","m_LinearFogEnd","m_AmbientMode","m_AmbientSkyColor","m_AmbientEquatorColor","m_AmbientGroundColor","m_AmbientIntensity","m_SkyboxMaterial","m_Sun","m_ReflectionIntensity"]}
  elif c==4 and fget(b,"m_Father")=="{fileID: 0}":
   out["direct_root_names"].append(name(b))
 out["prefab_instances"]=dict(refs)
 overrides=Counter(re.findall(r"(?m)^\s*propertyPath: (.+)$",s))
 out["override_counts"]=dict(overrides.most_common(40))
 return out
scenes=["Level_1","Level_2","MushroomRunnerGameplay","MushroomRunnerGameplay_Infinite","MainMenuPGC"]
report={}
for n in scenes:
 p=f"Assets/_Game/Scenes/{n}.unity";report[n]=audit(p,resolve(p))
p="Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity"
# Use current GUID map supplement from experiment metadata only (main does not contain these).
for f in Path("Assets/_Game/LightingExperiments").rglob("*.meta"):
 m=re.search(rb"(?m)^guid: ([0-9a-f]{32})",f.read_bytes())
 if m:guid.setdefault(m[1].decode(),f.as_posix()[:-5])
report["AuthoredPrototype"]=audit(p,Path(p).read_text(encoding="utf-8-sig"),"Test-Great-Look working tree")
# resolve unique root prefab references recursively; this is a serialized-source census, not actual expanded runtime counts.
prefabs={};vis=set()
def rec(path):
 if path in vis:return
 vis.add(path)
 if not path.endswith(".prefab"):return
 s=resolve(path)
 if s is None:prefabs[path]={"missing":True};return
 a=audit(path,s);prefabs[path]=a
 for q in a["prefab_instances"]:rec(q)
for n in scenes:
 for p in report[n]["prefab_instances"]:rec(p)
# also current main BlockSpawner and Grid profile explicit
for p in ["Assets/_Game/Prefab/Core/BlockSpawner.prefab","Assets/_Game/Funguy.MushroomRunner/Prefabs/GridCourseStreamer.prefab"]:rec(p)
(base/"MainAudit.json").write_text(json.dumps({"main_commit":git("rev-parse","main").decode().strip(),"scenes":report,"prefabs":prefabs},indent=2),encoding="utf8")
print("mapped",len(guid),"main metadata GUIDs; source prefabs",len(prefabs),"missing",sum(x.get("missing",False) for x in prefabs.values()))
for n,a in report.items():
 print("\nSCENE",n,a["direct_yaml_components"],"cast",a["renderer_cast_flags"])
 print("instances",a["prefab_instances"])
 print("cameras",a["cameras"])
 print("lights",a["lights"])
 print("volumes",a["volumes"])
 print("scripts",[(x["name"],x["script"],x["fields"]) for x in a["scripts"] if x["fields"] or any(k in x["script"] for k in ["BlockSpawner","GridCourse","GameplayManager","UniversalAdditional","RunFlow","Volume","Camera"])])
 print("render settings",a["render_settings"])
print("PREFABS with key behavior:")
for p,a in prefabs.items():
 if a.get("missing"):continue
 if "BlockSpawner" in p or "GridCourse" in p or a["volumes"] or a["cameras"] or a["lights"]:
  print(p,"lights",a["lights"],"cameras",a["cameras"],"volumes",a["volumes"],"scripts",[(x["name"],x["script"],x["fields"]) for x in a["scripts"] if x["fields"]])
proc.stdin.close();proc.wait()
