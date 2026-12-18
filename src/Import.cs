namespace Starter;

static class Import
{
    static string Field(string s,string key) => Regex.Match(s, @"(?:^|;)\s*"+key+@"\s*=\s*(?:""(?<value>[^""]*)""|(?<value>[^;]*))",RegexOptions.IgnoreCase).Groups["value"].Value.Trim();

    public static IEnumerable<Base> Read(string file, string? settings = null)
    {
        var favorites = new HashSet<Guid>();
        if (settings != null && File.Exists(settings))
        {
            Guid current = default;
            foreach (string line in File.ReadLines(settings))
            {
                if (line.StartsWith('[')) Guid.TryParse(line.Trim('[',']'),out current);
                if (line.Trim().Equals("Favorite=1",StringComparison.OrdinalIgnoreCase)) favorites.Add(current);
            }
        }
        foreach (var section in Regex.Split(File.ReadAllText(file), @"(?m)^\[").Skip(1))
        {
            var lines = section.Split('\n',StringSplitOptions.TrimEntries);
            var values = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                int i = line.IndexOf('=');
                if (i>0) values[line[..i]] = line[(i+1)..].Trim();
            }
            string Get(string name) => values.GetValueOrDefault(name,"");
            string c = Get("Connect"), folder = Field(c,"File"), server = Field(c,"Srvr"), db = Field(c,"Ref");
            if (folder == "" && (server == "" || db == "")) continue;
            string version = Get("Version").TrimEnd('*','.');
            if (version is "" or "8") version = Get("DefaultVersion").TrimEnd('*','.');
            if (version is "" or "8") version = "8.3";
            if (!Regex.IsMatch(version, @"^8\.(3|5)(\.\d+){0,2}$")) continue;
            Guid id = Guid.TryParse(Get("ID"),out var g) && g!=Guid.Empty ? g : Guid.NewGuid();
            yield return new Base { Id=id, Name=lines[0].TrimEnd(']'), Group=Get("Folder").Replace('/','\\').Trim('\\'),
                Folder=folder, Remote=folder=="", Server=server, Catalog=db, Favorite=favorites.Contains(id), Version=version,
                Client=Get("App") switch {"ThinClient"=>"Тонкий клиент","ThickClient"=>"Толстый клиент",_=>"Авто"},
                Bits=Get("ClientArchitecture") switch {"x86_64"=>"x64","x86"=>"x86",_=>"Авто"} };
        }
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
