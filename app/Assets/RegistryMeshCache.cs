using System;
using System.IO;
using System.Security.Cryptography;

public static class RegistryMeshCache
{
    static readonly object writeLock = new object();
    public const int MaxMeshBytes = 18000012;
    public static bool ValidHash(string hash)
    {
        if (hash == null || hash.Length != 64) return false;
        foreach (char c in hash) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
        return true;
    }

    static string MeshPath(string root, string hash)
    {
        if (!ValidHash(hash)) throw new InvalidDataException("모델 식별자가 잘못되었습니다.");
        return Path.Combine(root, "registry-meshes", hash + ".rmv");
    }

    public static void Verify(byte[] bytes, string hash)
    {
        using var sha = SHA256.Create();
        string actual = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        if (actual != hash) throw new InvalidDataException("받은 3D 모델이 등록된 파일과 다릅니다.");
    }

    public static byte[] Read(string root, string hash)
    {
        string path = MeshPath(root, hash);
        if (new FileInfo(path).Length > MaxMeshBytes) throw new InvalidDataException("모델 파일이 너무 큽니다.");
        return File.ReadAllBytes(path);
    }

    public static bool Contains(string root, string hash)
    {
        try { Verify(Read(root, hash), hash); return true; }
        catch (IOException) { return false; }
        catch (InvalidDataException) { return false; }
    }

    public static void Store(string root, string hash, byte[] bytes)
    {
        string path = MeshPath(root, hash);
        Verify(bytes, hash);
        VisualMeshBinary.Read(bytes);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp = path + "." + Guid.NewGuid().ToString("N");
        try {
            File.WriteAllBytes(temp, bytes);
            lock (writeLock) {
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
        } finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
