using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

[Serializable] public class FurnitureData { public string catalogId, registeredMeshSha256; public int registeredWidthMm, registeredDepthMm, registeredHeightMm; public string id=Guid.NewGuid().ToString(), name="책상", type="책상"; public float w=1.2f,d=.6f,h=.75f,x=1,z=1,yaw; public bool removed; }
[Serializable] public class RoomData { public int schemaVersion=1,layoutRevision=1,arRevision; public string projectId=Guid.NewGuid().ToString(),name="내 방",roomInput="manual",planImageBase64="",planImageName="",selectedPlanRoom=""; public float w=4,d=3,h=2.4f; public bool planScaleConfirmed; public AnalyzedFloorplan floorplan; public List<FurnitureData> furniture=new(); }
public partial class RoomPrototype:MonoBehaviour {
 RoomData data=new(); VisualElement root,body; Label status; Transform world; Camera cam; int screen=1,selected; bool dirty,top; string message="치수를 입력해 방을 만들어 보세요."; readonly List<GameObject> models=new();
 string PathName=>Path.Combine(Application.persistentDataPath,data.projectId+".json");
 [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] static void Boot(){new GameObject("Room Prototype").AddComponent<RoomPrototype>();}
 bool Save()
 {
  if(string.IsNullOrWhiteSpace(data.name)){message="프로젝트명을 입력하세요.";return false;}
  int revision=data.layoutRevision;
  try {
   if(dirty)data.layoutRevision++;
   var json=JsonUtility.ToJson(data,true);
   File.WriteAllText(PathName+".tmp",json);
   if(File.Exists(PathName))File.Copy(PathName,PathName+".bak",true);
   if(File.Exists(PathName))File.Replace(PathName+".tmp",PathName,null);
   else File.Move(PathName+".tmp",PathName);
   dirty=false;message="기기에 저장했습니다.";return true;
  } catch(Exception e) {
   // A failed write must not make a saved layout/AR revision appear outdated.
   data.layoutRevision=revision;
   Debug.LogException(e);message="저장 실패. 편집 내용을 유지했습니다.";return false;
  }
 }
 readonly List<int> modelIndices=new();
 Material furnitureMaterial;
 void Rebuild()
 {
  EndPreviewGesture();
  if(world==null)return;
  foreach(Transform child in world) { child.gameObject.SetActive(false); Destroy(child.gameObject); }
  models.Clear(); modelIndices.Clear();
  bool singleAR=ShowingSingleFurniture && ar.HasSingleAnchor;
  bool showAR=singleAR || screen==8 && ARCanEdit;
  world.SetParent(showAR?ar.Placement:null,false);
  world.localPosition=Vector3.zero;world.localRotation=Quaternion.identity;world.localScale=Vector3.one;
  world.gameObject.SetActive(showAR||preview!=null);cam.enabled=preview!=null&&!ARLive;
  if(ARLive && !showAR)return;
  furnitureMaterial ??= Resources.Load<Material>("FurnitureMaterial");
  if(!showAR){if(HasAnalyzedPlan)BuildAnalyzedPlan();else{Cube(world,new Vector3(data.w/2,-.06f,data.d/2),new Vector3(data.w,.1f,data.d),new Color(.78f,.76f,.70f));AddPlanSurface();}}
  for(int index=0;index<data.furniture.Count;index++) {
   var f=data.furniture[index];
   if(f.removed || singleAR && index!=selected)continue;
   var g=new GameObject(f.name);g.transform.SetParent(world,false);
   g.transform.localPosition=singleAR?Vector3.zero:new Vector3(f.x,0,f.z);
   g.transform.localRotation=Quaternion.Euler(0,singleAR?singleFurnitureYaw:f.yaw,0);
   models.Add(g);modelIndices.Add(index);
   var col=f==data.furniture[Mathf.Clamp(selected,0,data.furniture.Count-1)]?new Color(.66f,.49f,.30f):new Color(.55f,.57f,.53f);
   var product=PlacedProduct(f);
   if(FurnitureVisualMeshes.TryAttach(g.transform,f,product,furnitureMaterial,col,out var error))continue;
   if(product!=null&&product.HasVisualMesh)message=f.name+": 3D 모델을 불러오지 못해 기본 형상으로 표시합니다.";
   foreach(var part in FurniturePart.Shape(f))Cube(g.transform,part.center,part.size,col,part.round);
  }
  UpdatePreviewCamera(); ResizePreview();
 }
 void Cube(Transform parent,Vector3 pos,Vector3 size,Color color,bool round=false)
 {
  var g=GameObject.CreatePrimitive(round?PrimitiveType.Cylinder:PrimitiveType.Cube);if(round)size.y*=.5f;
  g.transform.SetParent(parent,false);g.transform.localPosition=pos;g.transform.localRotation=Quaternion.identity;g.transform.localScale=size;
  // Built-in primitives create colliders automatically. These previews are visual-only.
  var collider=g.GetComponent<Collider>();
  if(collider!=null){collider.enabled=false;if(Application.isPlaying)Destroy(collider);else DestroyImmediate(collider);}
  furnitureMaterial ??= Resources.Load<Material>("FurnitureMaterial");
  FurnitureVisualMeshes.ApplyMaterial(g.GetComponent<Renderer>(),furnitureMaterial,color);
 }
 string Review(){var issues=new List<string>();foreach(var f in data.furniture){if(f.removed)continue;float a=f.yaw*Mathf.Deg2Rad;float x=(Mathf.Abs(Mathf.Cos(a))*f.w+Mathf.Abs(Mathf.Sin(a))*f.d)/2;float z=(Mathf.Abs(Mathf.Sin(a))*f.w+Mathf.Abs(Mathf.Cos(a))*f.d)/2;if(f.x-x<0||f.z-z<0||f.x+x>data.w||f.z+z>data.d)issues.Add(f.name+": 방 경계 이탈");}issues.Add("형상·치수: AI 생성 메시 또는 기본 형상 / 추정 치수는 실측 확인 필요");issues.Add("부위 충돌·문·통로·착석 공간: 아직 자동 검사하지 않음");return string.Join("\n",issues);}
}


