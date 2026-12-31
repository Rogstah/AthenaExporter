using System.Text;

namespace AthenaExporter;

internal sealed class Psk
{
    private sealed class Chunk
    {
        public byte[] Id;
        public int Flags;
        public int Size;
        public int Count;
        public byte[] Data;
        public string Name => Encoding.ASCII.GetString(Id).TrimEnd('\0', ' ');
    }

    private readonly List<Chunk> chunks = new();

    public static Psk Load(string path)
    {
        var psk = new Psk();
        using var reader = new BinaryReader(File.OpenRead(path));
        while (reader.BaseStream.Position + 32 <= reader.BaseStream.Length)
        {
            var chunk = new Chunk
            {
                Id = reader.ReadBytes(20),
                Flags = reader.ReadInt32(),
                Size = reader.ReadInt32(),
                Count = reader.ReadInt32()
            };
            chunk.Data = reader.ReadBytes(chunk.Size * chunk.Count);
            psk.chunks.Add(chunk);
        }

        return psk;
    }

    private Chunk Materials => chunks.FirstOrDefault(c => c.Name == "MATT0000");

    private Chunk Faces => chunks.FirstOrDefault(c => c.Name is "FACE0000" or "FACE3200");

    public List<string> MaterialNames()
    {
        var matt = Materials;
        if (matt == null) return new List<string>();
        return Enumerable.Range(0, matt.Count)
            .Select(i => Encoding.ASCII.GetString(matt.Data, i * matt.Size, 64).Split('\0')[0].Trim())
            .ToList();
    }

    public void Rename(int index, string name)
    {
        var matt = Materials;
        var bytes = new byte[64];
        Encoding.ASCII.GetBytes(name, 0, Math.Min(name.Length, 63), bytes, 0);
        bytes.CopyTo(matt.Data, index * matt.Size);
    }

    public bool RemoveFaces(ICollection<int> materialIndices)
    {
        var faces = Faces;
        if (faces == null) return false;
        var offset = faces.Name == "FACE3200" ? 12 : 6;
        using var kept = new MemoryStream();
        var count = 0;
        for (var i = 0; i < faces.Count; i++)
        {
            if (materialIndices.Contains(faces.Data[i * faces.Size + offset])) continue;
            kept.Write(faces.Data, i * faces.Size, faces.Size);
            count++;
        }

        if (count == 0) return false;
        faces.Data = kept.ToArray();
        faces.Count = count;
        return true;
    }

    public int AnimationLength()
    {
        var info = chunks.FirstOrDefault(c => c.Name == "ANIMINFO");
        return info == null || info.Data.Length < 168 ? 0 : BitConverter.ToInt32(info.Data, 164) - 1;
    }

    public void Save(string path)
    {
        using var writer = new BinaryWriter(File.Create(path));
        foreach (var chunk in chunks)
        {
            writer.Write(chunk.Id);
            writer.Write(chunk.Flags);
            writer.Write(chunk.Size);
            writer.Write(chunk.Count);
            writer.Write(chunk.Data);
        }
    }
}
