namespace Starter;

static class Import
{
    public static IEnumerable<Base> Read(string file,string? settings=null)=>FromList(V8List.Open(file),settings);
    public static IEnumerable<Base> FromList(V8List doc,string? settings=null)
    {
        foreach(var b in doc.Bases)b.FromCommonList=doc.External.Contains(b.Id);
        if(settings!=null && File.Exists(settings))
        {
            var favorites=IniPart.Read(File.ReadAllText(settings)).Where(p=>p.Yes("Favorite") && Guid.TryParse(p.Name,out _))
                .Select(p=>Guid.Parse(p.Name)).ToHashSet();
            foreach(var b in doc.Bases)b.Favorite=favorites.Contains(b.Id);
        }
        return doc.Bases;
    }

    public static List<Base> Scan(string root, CancellationToken token, out int skipped)
    {
        var found = new List<Base>();
        var pending = new Stack<string>();
        pending.Push(root);
        skipped = 0;
        while (pending.TryPop(out var path))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) continue;
                if (File.Exists(Path.Combine(path,"1Cv8.1CD")))
                    found.Add(new Base { Name = new DirectoryInfo(path).Name, Folder = path });
                foreach (var sub in Directory.EnumerateDirectories(path)) pending.Push(sub);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
        }
        return found;
    }
    public static List<Base> Missing(Library list, IEnumerable<Base> input)
    {
        var keys = list.Bases.Select(b=>b.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ids = list.Bases.Select(b=>b.Id).ToHashSet();
        return input.Where(b=>!ids.Contains(b.Id) && keys.Add(b.Key) && ids.Add(b.Id)).ToList();
    }
}
