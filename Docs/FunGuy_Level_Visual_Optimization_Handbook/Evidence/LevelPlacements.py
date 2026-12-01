import subprocess,re,json
from pathlib import Path
p=Path(__file__).parent
a=json.loads((p/"MainAudit.json").read_text())
def get(path):
 b=subprocess.check_output(["git","show","main:"+path])
 m=re.search(rb"oid sha256:([0-9a-f]+)",b)
 if m:
  h=m[1].decode();b=(Path(".git/lfs/objects")/h[:2]/h[2:4]/h).read_bytes()
 return b.decode("utf-8-sig",errors="replace")
paths=set()
for n in ["Level_1","Level_2"]:
 paths.update(a["scenes"][n]["prefab_instances"])
lookup={re.search(r"(?m)^guid: ([0-9a-f]+)",get(f+".meta"))[1]:f for f in paths}
for n in ["Level_1","Level_2"]:
 print(n)
 s=get(f"Assets/_Game/Scenes/{n}.unity")
 for block in re.split(r"(?m)^--- !u!\d+ &-?\d+(?: stripped)?\s*\n",s):
  if not block.startswith("PrefabInstance:"):continue
  m=re.search(r"m_SourcePrefab:.*guid: ([0-9a-f]+)",block)
  if not m or m[1] not in lookup:continue
  f=lookup[m[1]]
  if "/Environment/" not in f or f.endswith("Other.prefab"):continue
  mods=re.findall(r"propertyPath: ([^\n]+)\n\s*value:([^\n]*)",block)
  z=[v.strip() for k,v in mods if k=="m_LocalPosition.z"]
  active=[v.strip() for k,v in mods if k=="m_IsActive"]
  print(f.split("/")[-1],"Z",z,"parent",re.search(r"m_TransformParent: \{fileID: (-?\d+)\}",block)[1],"activation overrides",len(active),"on",active.count("1"),"off",active.count("0"))
 print("block parent lines")
 for m in re.finditer(r"(?m)^--- !u!4 &1133339271\s*\n",s):
  print(s[m.end():s.find("\n---",m.end())][:1800])
