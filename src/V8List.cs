using System.IO.Compression;
namespace Starter;

// Keep original lines for sections and fields outside the exchange.
sealed class IniPart(string name)
{
    public string Name=name;
    public readonly List<string> Lines=[];
    public string Get(string key)
    {
        foreach(var line in Lines)
        {
            int at=line.IndexOf('=');
            if(at>0 && line[..at].Trim().Equals(key,StringComparison.OrdinalIgnoreCase))return line[(at+1)..].Trim();
        }
        return "";
    }
    public bool Yes(string key)=>Get(key) is "1" or "true" or "True";
    public void Set(string key,string value)
    {
        int i=Lines.FindIndex(s=>s.Contains('=') && s[..s.IndexOf('=')].Trim().Equals(key,StringComparison.OrdinalIgnoreCase));
        if(i>=0)Lines[i]=key+"="+value;
        else Lines.Insert(Lines.FindLastIndex(s=>s.Length>0)+1,key+"="+value);
    }
    public Guid Id=>Guid.TryParse(Get("ID"),out var id)?id:Guid.Empty;
    public string Group=>Get("Folder").Replace('/','\\').Trim('\\');
    public bool IsGroup=>Get("Connect")=="" && Lines.Any(x=>x.TrimStart().StartsWith("Folder=",StringComparison.OrdinalIgnoreCase));
    public string GroupPath=>(Group+"\\"+Name).Trim('\\');

    public static List<IniPart> Read(string text)
    {
        var current=new IniPart("");
        var parts=new List<IniPart>{current};
        foreach(var line in text.TrimStart('\uFEFF').Replace("\r\n","\n").Split('\n'))
        {
            var trimmed=line.Trim();
            if(trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length>2)
            {
                current=new IniPart(trimmed[1..^1]);
                parts.Add(current);
            }
            current.Lines.Add(line);
        }
        return parts;
    }
}

sealed class V8List
{
    readonly byte[] bytes;
    readonly bool bom;
    readonly string newline;
    readonly List<IniPart> sections;
    readonly HashSet<Guid> seen=[];
    readonly bool writable;
    readonly bool existed;
    internal readonly string FileName;
    internal readonly List<Base> Bases=[];
    internal readonly List<string> Groups=[];
    internal readonly HashSet<Guid> Blocked=[];
    internal readonly HashSet<Guid> External=[];
    internal readonly HashSet<Guid> Generated=[];
    internal readonly Dictionary<Guid,string> LaunchOptions=[];
    internal readonly List<string> Warnings=[];

    public static V8List Open(string file,bool writable=false)
    {
        if(Path.GetExtension(file).Equals(".v8sx",StringComparison.OrdinalIgnoreCase))
        {
            if(writable)throw new InvalidOperationException("Снимок доступен только для чтения.");
            using var zip=ZipFile.OpenRead(file);
            return FromBytes(ReadEntry(zip,"ibases.v8i"));
        }
        try{return new(file,File.ReadAllBytes(file),writable,true);}
        catch(Exception e) when(writable && e is FileNotFoundException or DirectoryNotFoundException)
        {return new(file,[],true,false);}
    }
    public static V8List FromBytes(byte[] data)=>new("",data,false,true);

    internal static byte[] ReadEntry(ZipArchive zip,string key)
    {
        var entry=zip.GetEntry(key)??throw new InvalidDataException("В копии StartManager нет "+key);
        if(entry.Length>16*1024*1024)throw new InvalidDataException("Слишком большой файл "+key);
        using var input=entry.Open();
        var buffer=new byte[checked((int)entry.Length)];
        input.ReadExactly(buffer);
        return buffer;
    }

    V8List(string file,byte[] data,bool writable,bool existed)
    {
        FileName=file;
        bytes=data;
        this.writable=writable;
        this.existed=existed;
        bom=data.Length==0 || data.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        var text=new UTF8Encoding(false,true).GetString(data).TrimStart('\uFEFF');
        if(text.Contains('\0'))throw new InvalidDataException("Ожидается текстовый файл .v8i в UTF-8.");
        newline=text.Contains("\r\n")||text.Length==0?"\r\n":"\n";
        sections=IniPart.Read(text);
        foreach(var part in sections.Skip(1))
        {
            if(part.Id!=Guid.Empty && !seen.Add(part.Id))Blocked.Add(part.Id);
            if(part.IsGroup)
            {
                Groups.Add(part.GroupPath);
                Blocked.Add(part.Id);
                continue;
            }
            Base? item;
            try {item=ParseBase(part);}
            catch(InvalidDataException ex)
            {
                Blocked.Add(part.Id);
                Warnings.Add($"Пропущено «{part.Name}» — {ex.Message}");
                continue;
            }
            if(item==null)
            {
                Blocked.Add(part.Id);
                Warnings.Add($"Пропущено «{part.Name}» — формат подключения или версия не поддерживаются.");
                continue;
            }
            if(part.Id==Guid.Empty)
            {
                Generated.Add(item.Id);
                if(!seen.Add(item.Id))Blocked.Add(item.Id);
            }
            LaunchOptions[item.Id]=part.Get("AdditionalParameters");
            if(part.Yes("External") || part.Get("WebCommonInfoBaseURL")!="")External.Add(item.Id);
            Bases.Add(item);
        }
        foreach(var id in Blocked.Where(id=>Bases.Any(b=>b.Id==id)))
            Warnings.Add("Неоднозначный ID в списке: "+id);
        Bases.RemoveAll(b=>Blocked.Contains(b.Id));
    }

    static Base? ParseBase(IniPart part)
    {
        var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(Match match in Regex.Matches(part.Get("Connect"),@"(?:^|;)\s*(\w+)\s*=\s*(?:""((?:""""|[^""])*)""|([^;]*))"))
            fields[match.Groups[1].Value]=(match.Groups[2].Success?match.Groups[2].Value.Replace("\"\"","\""):match.Groups[3].Value).Trim();
        var folder=fields.GetValueOrDefault("File","");
        var server=fields.GetValueOrDefault("Srvr","");
        var catalog=fields.GetValueOrDefault("Ref","");
        var web=fields.GetValueOrDefault("ws");
        if(web!=null)
        {
            if(folder!="" || server!="" || catalog!="")throw new InvalidDataException("В одной записи смешаны разные типы подключения.");
            web=WebPublication.Parse(web).AbsoluteUri;
        }
        else if(folder=="" && (server=="" || catalog==""))return null;
        var version=part.Get("Version").TrimEnd('*','.');
        if(version is "" or "8")version=part.Get("DefaultVersion").TrimEnd('*','.');
        if(version is "" or "8")version="8.3";
        if(!Regex.IsMatch(version,@"^8\.(3|5)(\.\d+){0,2}$"))return null;
        var id=part.Id;
        if(id==Guid.Empty)
        {
            var seed=part.Name+"\n"+part.Group+"\n"+folder+"\n"+server+"\n"+catalog;
            if(web!=null)seed+="\n"+WebPublication.Key(web);
            id=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(seed)).AsSpan(0,16));
        }
        var arch=part.Get("AppArch");
        if(arch=="")arch=part.Get("ClientArchitecture");
        var b=new Base{Id=id,Name=part.Name,Group=part.Group,Remote=web==null && folder=="",WebUrl=web,Folder=folder,Server=server,Catalog=catalog,
            Version=version,Client=part.Get("App").ToLowerInvariant() switch{
                "webclient" when web!=null=>WebPublication.Browser,"thinclient"=>WebPublication.Thin,
                "thickclient" when web==null=>"Толстый клиент",_=>"Авто"},
            Bits=arch.ToLowerInvariant() switch{"x86_64" or "x64"=>"x64","x86" or "i386"=>"x86",_=>"Авто"}};
        try { b.Validate(); } catch(Exception e) when(e is ArgumentException or IOException or InvalidDataException or NotSupportedException){return null;}
        return b;
    }

    internal static string App(Base b)=>b.Browser?"WebClient":b.Client switch{"Тонкий клиент"=>"ThinClient","Авто"=>"Auto",_=>"ThickClient"};
    static string Quote(string value)=>"\""+value.Replace("\"","\"\"")+"\"";
    static void Clean(string value)
    {
        if(value.IndexOfAny(['\n','\r','\0'])>=0)throw new InvalidDataException("В одном из полей есть перенос строки.");
    }

    IniPart Append(string name,string group,Guid id)
    {
        if(name.IndexOfAny(['[',']'])>=0 || string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("Проверьте название базы или группы.");
        var part=new IniPart(name);
        part.Lines.Add("["+name+"]");
        part.Set("ID",id.ToString());
        part.Set("Folder","/"+group.Replace('\\','/'));
        part.Set("OrderInList","0");
        part.Set("OrderInTree","0");
        part.Set("External","0");
        sections.Add(part);
        return part;
    }
    void EnsureGroup(string group)
    {
        Clean(group);
        string parent="";
        foreach(var name in group.Split('\\',StringSplitOptions.RemoveEmptyEntries))
        {
            var path=(parent+"\\"+name).Trim('\\');
            if(!Groups.Contains(path,StringComparer.OrdinalIgnoreCase))
            {
                Append(name,parent,Guid.NewGuid());
                Groups.Add(path);
            }
            parent=path;
        }
    }
    void Put(Base item)
    {
        item.Validate();
        Clean(item.Name);Clean(item.Location());
        if(item.Name.IndexOfAny(['[',']'])>=0)throw new InvalidDataException("Уберите квадратные скобки из имени базы.");
        if(Blocked.Contains(item.Id)||External.Contains(item.Id)||Generated.Contains(item.Id))
            throw new InvalidOperationException("Эта запись недоступна для изменения в 1С.");
        var old=Bases.SingleOrDefault(b=>b.Id==item.Id);
        if(old!=null && !old.Key.Equals(item.Key,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("ID принадлежит другому подключению.");
        EnsureGroup(item.Group);
        if(sections.Any(p=>p.Id!=item.Id && !p.IsGroup && p.Name.Equals(item.Name,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"В 1С уже есть запись «{item.Name}». Задайте уникальное имя.");
        var part=old==null?Append(item.Name,item.Group,item.Id):sections.Single(p=>p.Id==item.Id);
        if(old==null)
        {
            part.Set("Connect",item.IsWeb?$"ws={Quote(item.WebUrl!)};":
                item.Remote?$"Srvr={Quote(item.Server)};Ref={Quote(item.Catalog)};":$"File={Quote(Full(item.Folder))};");
            part.Set("WA","1");
        }
        part.Name=item.Name;
        part.Lines[0]="["+item.Name+"]";
        if(item.Group!=old?.Group)part.Set("Folder","/"+item.Group.Replace('\\','/'));
        if(item.Version!=old?.Version)part.Set("Version",item.Version);
        if(old==null || App(old)!=App(item))part.Set("App",App(item));
        if((old?.Bits??"Авто")!=item.Bits)
        {
            string arch=item.Bits switch{"x64"=>"x86_64","x86"=>"x86",_=>""};
            part.Set("AppArch",arch);
            if(part.Get("ClientArchitecture")!="")part.Set("ClientArchitecture",arch);
        }
    }

    public string? Write(IEnumerable<Base> items,IEnumerable<string> folders)
    {
        if(!writable)throw new InvalidOperationException("Источник открыт только для чтения.");
        if(existed && File.GetAttributes(FileName).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Список 1С является ссылкой. Запись отменена.");
        foreach(var folder in folders)EnsureGroup(folder);
        foreach(var item in items)Put(item);
        var text=string.Join(newline,sections.SelectMany(x=>x.Lines));
        if(!text.EndsWith('\n'))text+=newline;
        byte[] data=Encoding.UTF8.GetBytes((bom?"\uFEFF":"")+text);
        if(bytes.SequenceEqual(data))return null;
        string dir=Path.GetDirectoryName(FileName)!;
        Directory.CreateDirectory(dir);
        var temp=Path.Combine(dir,".starter-"+Guid.NewGuid()+".tmp");
        try
        {
            File.WriteAllBytes(temp,data);
            if(!existed){File.Move(temp,FileName);return null;}
            using var guard=File.Open(FileName,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            if(guard.Length!=bytes.Length || !SHA256.HashData(guard).SequenceEqual(SHA256.HashData(bytes)))
                throw new IOException("Список 1С изменился после сравнения. Откройте сравнение заново.");
            var backup=FileName+"."+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"."+Guid.NewGuid().ToString("N")[..6]+".bak";
            File.Replace(temp,FileName,backup);
            return backup;
        }
        finally {File.Delete(temp);}
    }

    public static List<string> Common(IEnumerable<string>? configs=null)
    {
        var found=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending=new Queue<string>(configs??PlatformCatalog.StartFiles());
        while(pending.TryDequeue(out var cfg))
        {
            if(!visited.Add(cfg) || !File.Exists(cfg))continue;
            foreach(var line in File.ReadLines(cfg))
            {
                var parts=line.Split('=',2,StringSplitOptions.TrimEntries);
                if(parts.Length!=2 || parts[1]=="")continue;
                bool common=parts[0].Equals("CommonInfoBases",StringComparison.OrdinalIgnoreCase);
                if(!common && !parts[0].Equals("CommonCfgLocation",StringComparison.OrdinalIgnoreCase))continue;
                var value=Environment.ExpandEnvironmentVariables(parts[1].Trim('"'));
                if(value.Contains("://"))continue;
                var path=Path.GetFullPath(value,Path.GetDirectoryName(cfg)!);
                if(common)found.Add(path);
                else if(visited.Count<32)pending.Enqueue(path);
            }
        }
        return found.ToList();
    }
}
