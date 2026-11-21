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
        Check(items.Length==24,"24 distinct catalog entries");
        Check(items.Select(x=>x.GetProperty("id").GetString()).Distinct().Count()==24,"unique IDs");
        Check(items.Count(x=>x.GetProperty("group").GetString()=="Type A")==4,"Type A retained");
        Check(items.Count(x=>x.GetProperty("group").GetString()=="Type B")==4,"Type B retained");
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
            Check(mesh.Indices.Length/3==(id.StartsWith("WARDROBE")?40000:20000),"triangle budget "+id);
            Check(mesh.Indices.All(i=>i>=0&&i<mesh.VertexCount),"index range "+id);
            Check(item.GetProperty("widthMm").GetInt32()>0&&item.GetProperty("depthMm").GetInt32()>0&&item.GetProperty("heightMm").GetInt32()>0,"positive units "+id);
        }
        Check(meshCount==14,"14 visual models, no unrelated Type A/B replacement");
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
        Console.WriteLine("PASS: "+checks+" checks; 14 binary meshes, product identity, original datasets, invalid input handling.");return 0;
    }
}
