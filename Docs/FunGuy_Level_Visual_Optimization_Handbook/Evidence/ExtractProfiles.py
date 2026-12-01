import subprocess,re,json
from pathlib import Path
out={}
for name in ["PC_PP_Profile","Mobile_PP_Profile"]:
 p=f"Assets/Toon Fantasy Nature/Post Processing/Used profiles/{name}.asset"
 s=subprocess.check_output(["git","show","main:"+p]).decode("utf-8-sig")
 print(name)
 out[name]={}
 for block in re.split(r"(?m)^--- !u!114 &-?\d+\s*\n",s)[1:]:
  m=re.search(r"(?m)^  m_Name: (.+)$",block);a=re.search(r"(?m)^  active: (\d)",block)
  if not m or not a:continue
  vals={x[1]:{"override":x[2],"value":x[3]} for x in re.finditer(r"(?m)^  (\w+):\s*\n    m_OverrideState: (\d)\s*\n    m_Value: ([^\n]*)",block) if x[3].strip()}
  out[name][m[1]]={"active":a[1],"values":vals}
  if m[1]!="ColorCurves":print(m[1],a[1],"; ".join(k+"="+v["value"]+(" [not override]" if v["override"]=="0" else "") for k,v in vals.items()))
(Path(__file__).parent/"MainProfiles.json").write_text(json.dumps(out,indent=2),encoding="utf8")
