using System.Reflection.PortableExecutable;

namespace Starter;

record Platform(Version Release,string Bits,string Bin)
{
    public string Source {get;init;}="";
    public bool Thick {get;init;}
    public bool Thin {get;init;}
    public string Clients=>Thick?(Thin?"Оба":"Толстый"):"Тонкий";
    public string PathTo(bool thin)=>Path.Combine(Bin,thin?"1cv8c.exe":"1cv8.exe");
    public static List<Platform> Installed()=>PlatformCatalog.Current.Clients;
    public static IEnumerable<Platform> Matching(Base b,IEnumerable<Platform> all)=>
        all.Where(x=>(x.Release+".").StartsWith(b.Version+".",StringComparison.Ordinal) && (b.Bits=="Авто" || x.Bits==b.Bits))
           .OrderByDescending(x=>x.Release).ThenBy(x=>x.Bits=="x64"?0:1);

    public static Platform Choose(Base b,IEnumerable<Platform> all)=>Matching(b,all).FirstOrDefault()
        ?? throw new InvalidOperationException($"Не найдена платформа {b.Version} ({b.Bits}). Откройте «Сервис → Установленные платформы» и проверьте путь, версию и разрядность.");

    public static (Platform Platform,string Path) SelectClient(Base b,List<Platform> all,bool designer)
    {
        if(designer)b.RequireDirect();
        bool thin=!designer && (b.IsWeb || b.Client=="Тонкий клиент");
        bool auto=!designer && b.Client=="Авто";
        _=Choose(b,all);
        var candidates=Matching(b,all);
        foreach(var p in candidates)
        {
            if(!thin && p.Thick && File.Exists(p.PathTo(false)))return (p,p.PathTo(false));
            if((thin || auto) && p.Thin && File.Exists(p.PathTo(true)))return (p,p.PathTo(true));
        }
        string wanted=designer?"Конфигуратор (1cv8.exe)":auto?"клиент 1С":thin?"тонкий клиент (1cv8c.exe)":"толстый клиент (1cv8.exe)";
        throw new FileNotFoundException($"Для {b.Version} ({b.Bits}) недоступен {wanted}. Проверьте состав установки и обновите список платформ.");
    }

    internal static string Architecture(string path)
    {
        using var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        using var pe=new PEReader(stream);
        return pe.PEHeaders.CoffHeader.Machine switch
        {
            Machine.I386=>"x86",Machine.Amd64=>"x64",Machine.Arm64=>"ARM64",
            _=>throw new InvalidDataException("Неизвестная архитектура приложения.")
        };
    }
}

record PlatformSource(string Path,string Origin,bool Manual,string Status);
record PlatformCatalog(List<Platform> Clients,List<PlatformSource> Sources)
{
    static string Config=>Path.Combine(Data,"platforms.json");
    static readonly StringComparer PathsEqual=StringComparer.OrdinalIgnoreCase;
    static Task<PlatformCatalog>? cached;
    static readonly PathProbe directories=new(5),systemPaths=new(3);
    internal static PlatformCatalog? LastScan {get;private set;}
    internal static DateTime? LastScanAt {get;private set;}
    static void Remember(PlatformCatalog result)
    {
        LastScan=result;
        LastScanAt=DateTime.Now;
    }
    static string? cachedRoot;
    static readonly object Sync=new();
    static string Normalize(string s)=>Path.TrimEndingDirectorySeparator(Full(s.Trim().Trim('"')));
    internal static string[] Manual()=>File.Exists(Config)?JsonSerializer.Deserialize<string[]>(File.ReadAllText(Config))??[]:[];
    internal static void Apply(string[] paths,PlatformCatalog value)
    {
        lock(Sync)
        {
            ProfileRecovery.Write(Config,JsonSerializer.Serialize(paths,Json));
            cachedRoot=Root;
            cached=Task.FromResult(value);
            Remember(value);
        }
    }
    public static PlatformCatalog Current=>LoadAsync().GetAwaiter().GetResult();
    public static Task<PlatformCatalog> LoadAsync()
    {
        lock(Sync)
        {
            if(cached==null || cached.IsFaulted || cachedRoot!=Root)
            {
                cachedRoot=Root;
                var work=Task.Run(()=>Scan(Manual()));
                cached=work;
                _=work.ContinueWith(t=>{
                    if(t.IsCompletedSuccessfully){lock(Sync)if(cached==t)Remember(t.Result);}
                    else _=t.Exception;
                },TaskScheduler.Default);
            }
            return cached;
        }
    }
    public static void Invalidate(){lock(Sync)cached=null;}

    static IEnumerable<string> StandardRoots()
    {
        foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86})
        {
            var dir=Environment.GetFolderPath(folder);
            if(dir!="")yield return Path.Combine(dir,"1cv8");
        }
    }
    internal static IEnumerable<string> StartFiles()
    {
        foreach(var folder in new[]{Environment.SpecialFolder.CommonApplicationData,Environment.SpecialFolder.ApplicationData})
        {
            var dir=Environment.GetFolderPath(folder);
            if(dir!="")yield return Path.Combine(dir,@"1C\1CEStart\1CEStart.cfg");
        }
        foreach(var dir in StandardRoots())yield return Path.Combine(dir,@"conf\1CEStart.cfg");
    }

    static bool CanSkip(Exception e)=>e is IOException or UnauthorizedAccessException or ArgumentException
        or BadImageFormatException or InvalidDataException or NotSupportedException or System.ComponentModel.Win32Exception;

    // A configured path may point to a client, bin, a release or a directory of releases.
    static IEnumerable<string> Bins(string path)
    {
        if(Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase))
        {
            if(!File.Exists(path))throw new FileNotFoundException("Файл недоступен.");
            if(!Regex.IsMatch(Path.GetFileName(path),@"^1cv8c?\.exe$",RegexOptions.IgnoreCase))
                throw new InvalidDataException("Выберите 1cv8.exe или 1cv8c.exe.");
            yield return Path.GetDirectoryName(path)!;
            yield break;
        }
        if(!Directory.Exists(path))throw new DirectoryNotFoundException("Каталог недоступен.");
        yield return path;
        yield return Path.Combine(path,"bin");
        foreach(var dir in Directory.EnumerateDirectories(path))
        {
            yield return Path.Combine(dir,"bin");
            yield return dir;
        }
    }

    internal static PlatformCatalog Scan(IEnumerable<string> manual,IEnumerable<string>? standard=null,IEnumerable<string>? configs=null)
    {
        return Collect(manual,standard??StandardRoots(),configs??StartFiles()).GetAwaiter().GetResult();
    }

    static async Task<PlatformCatalog> Collect(IEnumerable<string> manual,IEnumerable<string> standard,IEnumerable<string> configs)
    {
        var roots=new HashSet<string>(PathsEqual);
        var scans=new List<Task<PlatformCatalog>>();
        async Task<PlatformCatalog> Inspect(string input,string origin,bool user)
        {
            try
            {
                var pool=origin=="Windows"?systemPaths:directories;
                return await pool.Read(()=>ReadRoot(input,origin,user),5000).ConfigureAwait(false);
            }
            catch(TimeoutException e){return new([],[new(input,origin,user,e.Message)]);}
        }
        void Add(string input,string origin,bool user)
        {
            try {if(!roots.Add(Normalize(input)))return;}
            catch(Exception e) when(CanSkip(e)){scans.Add(Task.FromResult(new PlatformCatalog([],[new(input,origin,user,e.Message)])));return;}
            scans.Add(Inspect(input,origin,user));
        }
        foreach(var path in manual)Add(path,"Вручную",true);
        async Task<(string File,string[] Lines,string? Error)> ReadConfig(string path)
        {
            try {return (path,await directories.Read(()=>File.Exists(path)?File.ReadAllLines(path):Array.Empty<string>(),4000).ConfigureAwait(false),null);}
            catch(Exception e) when(CanSkip(e) || e is TimeoutException){return (path,[],e.Message);}
        }
        var inputs=await Task.WhenAll(configs.Select(ReadConfig)).ConfigureAwait(false);
        foreach(var config in inputs)
        {
            if(config.Error!=null)scans.Add(Task.FromResult(new PlatformCatalog([],[new(config.File,"1CEStart.cfg",false,config.Error)])));
            foreach(string line in config.Lines)
            {
                var parts=line.Split('=',2,StringSplitOptions.TrimEntries);
                if(parts.Length==2 && parts[0].Equals("InstalledLocation",StringComparison.OrdinalIgnoreCase) && parts[1]!="")
                    Add(parts[1],"1CEStart.cfg",false);
            }
        }
        foreach(var root in standard)Add(root,"Windows",false);
        var results=await Task.WhenAll(scans).ConfigureAwait(false);
        return new(results.SelectMany(r=>r.Clients).DistinctBy(p=>(p.Bin.ToUpperInvariant(),p.Release,p.Bits))
            .OrderByDescending(x=>x.Release).ThenBy(x=>x.Bits).ToList(),results.SelectMany(r=>r.Sources).ToList());
    }

    static PlatformCatalog ReadRoot(string input,string origin,bool user)
    {
        var clients=new List<Platform>();
        var sources=new List<PlatformSource>();
        var checkedBins=new Dictionary<string,int>(PathsEqual);
        int found=0;
        string? problem=null;
        try
        {
            var path=Normalize(input);
            foreach(var bin in Bins(path))
            {
                if(checkedBins.TryGetValue(bin,out int count)){found+=count;continue;}
                int start=clients.Count;
                foreach(string file in new[]{"1cv8.exe","1cv8c.exe"})
                {
                    string exe=Path.Combine(bin,file);
                    if(!File.Exists(exe))continue;
                    try
                    {
                        var info=FileVersionInfo.GetVersionInfo(exe);
                        var version=new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart,info.FilePrivatePart);
                        if(version.Major!=8 || version.Minor is not (3 or 5))
                            throw new InvalidDataException("Поддерживаются версии 8.3 и 8.5.");
                        var bits=Platform.Architecture(exe);
                        int index=clients.FindIndex(x=>PathsEqual.Equals(x.Bin,bin) && x.Release==version && x.Bits==bits);
                        if(index<0){index=clients.Count;clients.Add(new(version,bits,bin){Source=origin});}
                        var current=clients[index];
                        clients[index]=file=="1cv8.exe"?current with{Thick=true}:current with{Thin=true};
                    }
                    catch(Exception e) when(CanSkip(e)){problem=e.Message;}
                }
                checkedBins[bin]=clients.Count-start;
                found+=checkedBins[bin];
            }
        }
        catch(Exception e) when(CanSkip(e)){problem=e.Message;}
        if(found>0 || user || origin!="Windows")
            sources.Add(new(input,origin,user,found>0?$"Найдено: {found}":problem??"Нет клиентов 8.3 или 8.5"));
        return new(clients,sources);
    }
}
