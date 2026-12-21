using System.Net.Http;

namespace Starter;

static class Updates
{
    public static Version Current => typeof(Updates).Assembly.GetName().Version!;
    static string Config => Path.Combine(Data,"updates.txt");
    public const string GitHub = "GitHub";
    const string Releases = "https://github.com/Wdivin/1C-Starter/releases/";
    static readonly HttpClient Http = new() { Timeout=TimeSpan.FromMinutes(3) };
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
    sealed record Staged(string Exe,string Source,Version Version);
    static volatile Staged? pending;
    public static string? Pending=>pending?.Exe;
    internal static Version? ReadyVersion=>pending?.Version;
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
    static void Download(string url,Stream output,long limit)
    {
        using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using var request=new HttpRequestMessage(HttpMethod.Get,url);
        request.Headers.UserAgent.ParseAdd("1C-Starter/"+Current);
        using var response=Http.Send(request,HttpCompletionOption.ResponseHeadersRead,cancel.Token);
        response.EnsureSuccessStatusCode();
        using var input=response.Content.ReadAsStream(cancel.Token);
        var buffer=new byte[81920];
        int n;
        while((n=input.ReadAsync(buffer.AsMemory(),cancel.Token).AsTask().GetAwaiter().GetResult())>0)
        {
            if((limit-=n)<0)throw new InvalidDataException("Превышен размер файла обновления.");
            output.Write(buffer,0,n);
        }
    }
    public static bool Check() => Check(Current);
    internal static bool Check(Version installed)
    {
        lock(Sync)
        {
            string source=Source;
            if(source=="")return false;
            bool online=source==GitHub;
            string manifest;
            if(online)
            {
                using var data=new MemoryStream();
                Download(Releases+"latest/download/release.json",data,16384);
                manifest=Encoding.UTF8.GetString(data.ToArray());
            }
            else manifest=File.ReadAllText(Path.Combine(Full(source),"release.json"));
            var r=Verify(manifest,online);
            var version=Version.Parse(r.Version);
            if(version<=installed)return false;
            if(pending is { } staged && staged.Source==source && staged.Version==version && File.Exists(staged.Exe))
            {
                try {Validate(staged.Exe,r);return true;}
                catch(InvalidDataException){pending=null;}
            }
            string stage=Full(".update");
            Directory.CreateDirectory(stage);
            string exe=Path.Combine(stage,"Starter.exe");
            string temp=Path.Combine(stage,Guid.NewGuid()+".tmp");
            try
            {
                if(online)
                {
                    using var file=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    Download(Releases+"download/v"+version.ToString(3)+"/Starter.exe",file,250_000_000);
                }
                else File.Copy(Path.Combine(Full(source),"Starter.exe"),temp);
                Validate(temp,r);
                if(Source!=source)return false;
                File.Move(temp,exe,true);
            }
            finally { File.Delete(temp); }
            Atomic(Path.Combine(stage,"release.json"),manifest);
            pending=new(exe,source,version);
            if(Source!=source){pending=null;return false;}
            return true;
        }
    }
    public static void OnExit(bool restart=false)
    {
        if(pending is not {} ready || ready.Source!=Source)return;
        string exe=ready.Exe;
        using var stream=File.OpenRead(exe);
        Validate(exe,Verify(File.ReadAllText(Path.Combine(Path.GetDirectoryName(exe)!,"release.json")),ready.Source==GitHub));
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
        if(!File.Exists(target)||Version.Parse(FileVersionInfo.GetVersionInfo(target).FileVersion!)>=Version.Parse(r.Version))return null;
        File.Copy(staged,target+".new",true);
        Validate(target+".new",r);
        File.Replace(target+".new",target,target+".previous");
        if(!restart)return null;
        using var installed=File.OpenRead(target);
        Validate(target,r);
        return Process.Start(new ProcessStartInfo(target){UseShellExecute=false,WorkingDirectory=directory.Parent.FullName});
    }
}
