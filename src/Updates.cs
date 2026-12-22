namespace Starter;

static class Updates
{
    public static Version Current => typeof(Updates).Assembly.GetName().Version!;
    static string Config => Path.Combine(Data,"updates.txt");
    public const string GitHub = "GitHub";
    public const string Preview = "GitHub:preview";
    internal static bool Online(string source)=>source is GitHub or Preview;
    internal static string Display(Version v)=>v.ToString(3)+(v.Revision>0?$"-rc.{v.Revision}":"");
    // Revision zero denotes the final build, newer than every RC of the same release.
    internal static bool Newer(Version next,Version current)
    {
        if(next.ToString(3)!=current.ToString(3))return next>current;
        return current.Revision>0 && (next.Revision==0 || next.Revision>current.Revision);
    }
    const string Releases = "https://github.com/Wdivin/1C-Starter/releases/";
    const string Index = "https://api.github.com/repos/Wdivin/1C-Starter/releases?per_page=100";
    static readonly object Sync = new();
    public static string Source
    {
        get => File.Exists(Config)?File.ReadAllText(Config).Trim():GitHub;
        set
        {
            var old=Source;
            Atomic(Config,value);
            if(old!=value)pending=null;
        }
    }
    sealed record Staged(string Exe,string Source,Version Version,CancellationToken Token);
    static volatile Staged? pending;
    static Staged? Ready=>pending is {Token.IsCancellationRequested:false} value?value:null;
    public static string? Pending=>Ready?.Exe;
    internal static Version? ReadyVersion=>Ready?.Version;
    public record Release(string Version,string Hash,string Signature);
    internal static Release Verify(string manifest, bool online=false)
    {
        var r=JsonSerializer.Deserialize<Release>(manifest) ?? throw new InvalidDataException("Пустое описание выпуска.");
        if(!Version.TryParse(r.Version,out var v) || v.Revision<0 || v.ToString()!=r.Version || r.Hash?.Length!=64)
            throw new InvalidDataException("Некорректное описание выпуска.");
        using var key=ECDsa.Create();
        foreach(string pub in online ? new[]{GitHubKey.Value} : new[]{GitHubKey.Value,PublicKey.Value})
        {
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(pub),out _);
            if(key.VerifyData(Encoding.UTF8.GetBytes(r.Version+"|"+r.Hash),Convert.FromBase64String(r.Signature),HashAlgorithmName.SHA256))
                return r;
        }
        throw new InvalidDataException("Неизвестная подпись обновления.");
    }
    static void Validate(string file,Release r)
    {
        using var stream=File.OpenRead(file);
        if(Convert.ToHexString(SHA256.HashData(stream))!=r.Hash || FileVersionInfo.GetVersionInfo(file).FileVersion!=r.Version)
            throw new InvalidDataException("Файл обновления не соответствует подписанной версии.");
    }
    internal static Version? FindPreview(string index,Version stable)
    {
        using var doc=JsonDocument.Parse(index);
        Version? selected=null;
        foreach(var item in doc.RootElement.EnumerateArray())
        {
            if(!item.TryGetProperty("prerelease",out var preview) || preview.ValueKind!=JsonValueKind.True ||
                !item.TryGetProperty("draft",out var draft) || draft.ValueKind!=JsonValueKind.False ||
                !item.TryGetProperty("tag_name",out var tag) || tag.ValueKind!=JsonValueKind.String)continue;
            var match=Regex.Match(tag.GetString()!,@"^v(\d{1,5}\.\d{1,5}\.\d{1,5})-rc\.([1-9]\d{0,4})$");
            if(!match.Success || !Version.TryParse(match.Groups[1].Value+"."+match.Groups[2].Value,out var v) ||
                v.Revision>65534 || "v"+Display(v)!=tag.GetString() || !Newer(v,selected??stable))continue;
            selected=v;
        }
        return selected;
    }

    internal static (string Manifest,Release Release) Fetch(string source,Func<string,int,string> read)
    {
        if(!Online(source))
        {
            var local=File.ReadAllText(Path.Combine(Full(source),"release.json"));
            return (local,Verify(local));
        }
        var manifest=read(Releases+"latest/download/release.json",16384);
        var release=Verify(manifest,true);
        var stable=Version.Parse(release.Version);
        if(stable.Revision!=0)throw new InvalidDataException("Ожидался стабильный выпуск.");
        if(source==Preview && FindPreview(read(Index,4_000_000),stable) is {} candidate)
        {
            manifest=read(Releases+"download/v"+Display(candidate)+"/release.json",16384);
            release=Verify(manifest,true);
            if(release.Version!=candidate.ToString())throw new InvalidDataException("Подписанная версия не совпадает с тестовым выпуском.");
        }
        return (manifest,release);
    }

    public static bool Check() => Check(Current);
    internal static bool Check(Version installed,CancellationToken token=default,IProgress<DownloadProgress>? progress=null,
        UpdateTransfer? transfer=null)
    {
        transfer??=UpdateTransfer.Default;
        string Text(string url,int limit)
        {
            using var data=new MemoryStream();
            transfer.Download(url,data,limit,token).GetAwaiter().GetResult();
            return Encoding.UTF8.GetString(data.ToArray());
        }
        lock(Sync)
        {
            token.ThrowIfCancellationRequested();
            string source=Source;
            if(source=="")return false;
            bool online=Online(source);
            var (manifest,r)=Fetch(source,Text);
            token.ThrowIfCancellationRequested();
            var version=Version.Parse(r.Version);
            if(Source!=source)return false;
            if(!Newer(version,installed)){pending=null;return false;}
            if(Ready is { } staged && staged.Source==source && staged.Version==version && File.Exists(staged.Exe))
            {
                try {Validate(staged.Exe,r);return true;}
                catch(InvalidDataException){pending=null;}
            }
            pending=null;
            string stage=Full(".update");
            Directory.CreateDirectory(stage);
            string exe=Path.Combine(stage,"Starter.exe");
            string temp=Path.Combine(stage,Guid.NewGuid()+".tmp");
            try
            {
                const long limit=250_000_000;
                progress?.Report(new(0,null));
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
                {
                    if(online)
                        transfer.Download(Releases+"download/v"+Display(version)+"/Starter.exe",file,limit,token,progress,true)
                            .GetAwaiter().GetResult();
                    else
                    {
                        using var input=new FileStream(Path.Combine(Full(source),"Starter.exe"),FileMode.Open,FileAccess.Read,FileShare.Read,81920,true);
                        UpdateTransfer.Copy(input,file,limit,input.Length,progress,token).GetAwaiter().GetResult();
                    }
                }
                token.ThrowIfCancellationRequested();
                Validate(temp,r);
                token.ThrowIfCancellationRequested();
                if(Source!=source)return false;
                File.Move(temp,exe,true);
            }
            finally { File.Delete(temp); }
            Atomic(Path.Combine(stage,"release.json"),manifest);
            pending=new(exe,source,version,token);
            token.ThrowIfCancellationRequested();
            if(Source!=source){pending=null;return false;}
            return true;
        }
    }
    public static void OnExit(bool restart=false)
    {
        if(Ready is not {} ready || ready.Source!=Source)return;
        string exe=ready.Exe;
        using var stream=File.OpenRead(exe);
        var manifest=Verify(File.ReadAllText(Path.Combine(Path.GetDirectoryName(exe)!,"release.json")),Online(ready.Source));
        if(manifest.Version!=ready.Version.ToString())throw new InvalidDataException("Отложенный выпуск изменился. Проверьте обновления ещё раз.");
        Validate(exe,manifest);
        var start=new ProcessStartInfo(exe){UseShellExecute=false,ArgumentList={"--install",Environment.ProcessId.ToString()}};
        if(restart)start.ArgumentList.Add("--restart");
        Process.Start(start)?.Dispose();
    }
    public static void Install(int pid,bool restart=false)
    {
        if(new DirectoryInfo(Root).Name!=".update")throw new InvalidOperationException("Неверная папка обновления.");
        try { using var parent=Process.GetProcessById(pid); if(!parent.WaitForExit(30000))return; }
        catch(ArgumentException){}
        using var started=Apply(Environment.ProcessPath!,restart);
    }
    internal static Process? Apply(string staged,bool restart)
    {
        var directory=new DirectoryInfo(Path.GetDirectoryName(staged)!);
        if(directory.Name!=".update" || directory.Parent==null)throw new InvalidOperationException("Неверная папка обновления.");
        var target=Path.Combine(directory.Parent.FullName,"Starter.exe");
        var r=Verify(File.ReadAllText(Path.Combine(directory.FullName,"release.json")));
        using var file=File.OpenRead(staged);
        Validate(staged,r);
        if(!File.Exists(target)||!Newer(Version.Parse(r.Version),Version.Parse(FileVersionInfo.GetVersionInfo(target).FileVersion!)))return null;
        var replacement=target+"."+Guid.NewGuid().ToString("N")+".new";
        try
        {
            File.Copy(staged,replacement);
            Validate(replacement,r);
            File.Replace(replacement,target,target+".previous");
        }
        finally {File.Delete(replacement);}
        if(!restart)return null;
        using var installed=File.OpenRead(target);
        Validate(target,r);
        return Process.Start(new ProcessStartInfo(target){UseShellExecute=false,WorkingDirectory=directory.Parent.FullName});
    }
}
