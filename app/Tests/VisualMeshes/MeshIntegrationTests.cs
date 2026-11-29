using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;

public static class MeshIntegrationTests
{
    static int checks;
    static void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
    static void Reject(byte[] bytes, string label) {
        try { VisualMeshBinary.Read(bytes); } catch (InvalidDataException) { checks++; return; }
        throw new Exception("Accepted corrupt mesh: " + label);
    }
    public static int Main(string[] args) {
        string app = Path.GetFullPath(args[0]);
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(app,"Assets/Resources/FurnitureCatalog.json")));
        var items=document.RootElement.GetProperty("products").EnumerateArray().ToArray();
        Check(items.Length>=60,"expanded catalog entries");
        Check(items.Select(x=>x.GetProperty("id").GetString()).Distinct().Count()==items.Length,"unique IDs");
        Check(items.Count(x=>x.GetProperty("group").GetString()=="Type A")==4,"Type A retained");
        Check(items.Count(x=>x.GetProperty("group").GetString()=="Type B")==4,"Type B retained");
        var trellisIds = new HashSet<string>{"CHAIR-003","DESK-001","BED-003","WARDROBE-001"};
        var keys=new HashSet<string>();int meshCount=0;byte[] sample=null;
        foreach(var item in items) {
            string id=item.GetProperty("id").GetString();
            if(item.TryGetProperty("source",out var source)&&!string.IsNullOrEmpty(source.GetString())) {
                string key=FurnitureProductLinks.Key(source.GetString());Check(key!=null,"known source route "+id);Check(keys.Add(key),"unique source identity "+id);
                Check(FurnitureProductLinks.Key(source.GetString()+"?utm_source=qa#photo")==key,"query/fragment ignored "+id);
            }
            if(!item.TryGetProperty("visualMesh",out var resource))continue;
            meshCount++;
            var bytes=File.ReadAllBytes(Path.Combine(app,"Assets/Resources",resource.GetString()+".bytes"));sample=bytes;
            using var sha=SHA256.Create();Check(Convert.ToHexString(sha.ComputeHash(bytes)).ToLowerInvariant()==item.GetProperty("visualMeshSha256").GetString(),"asset hash "+id);
            var mesh=VisualMeshBinary.Read(bytes);
            bool trellis = trellisIds.Contains(id);
            int expectedFaces = trellis ? 18000 : id.StartsWith("WARDROBE") ? 40000 : 20000;
            bool design = item.TryGetProperty("modelCredit",out var credit) && !string.IsNullOrEmpty(credit.GetString());
            Check(design ? mesh.Indices.Length/3>0 && mesh.Indices.Length/3<=40000 : mesh.Indices.Length/3==expectedFaces,"triangle budget "+id);
            if (trellis) Check(item.GetProperty("visualMeshVersion").GetString()=="2026-11-23-trellis-v1","generation version "+id);
            if (trellis || design) {
                foreach (var pair in new[]{(0,"widthMm"), (1,"heightMm"), (2,"depthMm")}) {
                    var axis=mesh.Coordinates.Where((_,i)=>i%3==pair.Item1).ToArray();
                    float expected=item.GetProperty(pair.Item2).GetInt32()*.001f;
                    Check(Math.Abs(axis.Max()-axis.Min()-expected)<.0001f,"original published scale "+id+" "+pair.Item2);
                }
            }
            Check(mesh.Indices.All(i=>i>=0&&i<mesh.VertexCount),"index range "+id);
            Check(item.GetProperty("widthMm").GetInt32()>0&&item.GetProperty("depthMm").GetInt32()>0&&item.GetProperty("heightMm").GetInt32()>0,"positive units "+id);
        }
        foreach (string category in new[] {"의자","책상","침대","옷장"})
            Check(items.Count(x=>x.GetProperty("type").GetString()==category && x.TryGetProperty("visualMesh",out _))>=15,"catalog coverage "+category);
        var bed=items.Single(x=>x.GetProperty("id").GetString()=="BED-001");Check(bed.GetProperty("heightMm").GetInt32()==270&&bed.GetProperty("visualHeightMm").GetInt32()>270,"frame/mattress heights distinct");
        Check(items.Single(x=>x.GetProperty("id").GetString()=="ohou-1858821").GetProperty("widthMm").GetInt32()==1020,"1020 mm wardrobe kept");
        Check(FurnitureProductLinks.Key(" https://WWW.IKEA.COM/us/en/p/renamed-title-80354276/?x=1 ")=="ikea:80354276","country and slug normalized");
        Check(FurnitureProductLinks.Key("https://www.ikea.com/kr/ko/p/desk-s09246408/")=="ikea:s09246408","combination article prefix retained");
        Check(FurnitureProductLinks.Key("https://store.ohou.se/goods/1916412?option=1")=="ohou:1916412","known non-IKEA catalog");
        foreach(var bad in new[]{"", "not a link", "file:///tmp/80354276", "ftp://www.ikea.com/kr/ko/p/a-80354276/", "https://www.ikea.com.evil.test/kr/ko/p/a-80354276/", "https://user:pass@www.ikea.com/kr/ko/p/a-80354276/", "https://www.ikea.com:444/kr/ko/p/a-80354276/", "https://www.ikea.com/kr/ko/search/?q=80354276", "https://store.ohou.se/goods/1916412/extra", "https://other.test/80354276"})Check(FurnitureProductLinks.Key(bad)==null,"reject invalid/foreign link");
        Reject(null,"null");Reject(new byte[11],"header");Reject(sample.Take(sample.Length-1).ToArray(),"truncated");Reject(sample.Concat(new byte[]{0}).ToArray(),"trailing bytes");
        var corrupt=(byte[])sample.Clone();corrupt[0]=0;Reject(corrupt,"magic");
        corrupt=(byte[])sample.Clone();Array.Copy(BitConverter.GetBytes(uint.MaxValue),0,corrupt,4,4);Reject(corrupt,"allocation overflow");
        corrupt=(byte[])sample.Clone();Array.Copy(BitConverter.GetBytes(float.NaN),0,corrupt,12,4);Reject(corrupt,"NaN vertex");
        corrupt=(byte[])sample.Clone();Array.Copy(BitConverter.GetBytes(uint.MaxValue),0,corrupt,corrupt.Length-4,4);Reject(corrupt,"index overflow");
        // Use the actual cached bytes after a restart and exercise a repair following a damaged download.
        string cacheRoot=Path.Combine(Path.GetTempPath(),"room-ar-cache-"+Guid.NewGuid().ToString("N"));
        string hash=Convert.ToHexString(SHA256.HashData(sample)).ToLowerInvariant();
        try {
            Check(!RegistryMeshCache.Contains(cacheRoot,hash),"unregistered cache entry is missing");
            RegistryMeshCache.Store(cacheRoot,hash,sample);
            Check(RegistryMeshCache.Contains(cacheRoot,hash),"saved mesh survives reload");
            Check(RegistryMeshCache.Read(cacheRoot,hash).SequenceEqual(sample),"cached content is pinned by digest");
            File.WriteAllBytes(Path.Combine(cacheRoot,"registry-meshes",hash+".rmv"),new byte[]{0,0});
            Check(!RegistryMeshCache.Contains(cacheRoot,hash),"bad cache detected");
            RegistryMeshCache.Store(cacheRoot,hash,sample);
            Check(RegistryMeshCache.Contains(cacheRoot,hash),"damaged file replaced on next lookup");
            Check(!RegistryMeshCache.ValidHash("../bad"),"cache key cannot introduce a file path");
            try { RegistryMeshCache.Store(cacheRoot,new string('0',64),sample); throw new Exception("bad digest accepted"); }
            catch (InvalidDataException) { checks++; }
        } finally { if (Directory.Exists(cacheRoot)) Directory.Delete(cacheRoot,true); }
        Console.WriteLine("PASS: "+checks+" checks; "+meshCount+" binary meshes, product identity, original datasets, invalid input handling.");return 0;
    }
}
