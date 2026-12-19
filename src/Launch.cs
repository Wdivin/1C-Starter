using System.Runtime.InteropServices;

namespace Starter;

record Platform(Version Release, string Bits, string Bin)
{
    public static List<Platform> Installed()
    {
        var result = new List<Platform>();
        foreach (var (special,bits) in new[]{ (Environment.SpecialFolder.ProgramFiles,"x64"), (Environment.SpecialFolder.ProgramFilesX86,"x86") })
        {
            var root = Path.Combine(Environment.GetFolderPath(special),"1cv8");
            if (!Directory.Exists(root)) continue;
            foreach (string dir in Directory.EnumerateDirectories(root))
            {
                string bin = Path.Combine(dir,"bin");
                if (Version.TryParse(Path.GetFileName(dir),out var v) && v.Major==8 && v.Minor is 3 or 5 &&
                    (File.Exists(Path.Combine(bin,"1cv8.exe")) || File.Exists(Path.Combine(bin,"1cv8c.exe"))))
                    result.Add(new(v,bits,bin));
            }
        }
        return result.OrderByDescending(x=>x.Release).ThenBy(x=>x.Bits).ToList();
    }
    public static Platform Choose(Base b, IEnumerable<Platform> all)
    {
        return all.Where(x=> (x.Release+"." ).StartsWith(b.Version+".",StringComparison.Ordinal)
            && (b.Bits=="Авто" || x.Bits==b.Bits)).OrderByDescending(x=>x.Release).ThenBy(x=>x.Bits).FirstOrDefault()
            ?? throw new InvalidOperationException($"Не найдена платформа {b.Version} ({b.Bits}). Проверьте версию и разрядность в свойствах базы.");
    }
}
static class Launch
{
    [DllImport("shell32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
    static extern IntPtr CommandLineToArgvW(string command, out int count);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr ptr);

    public static string[] Parse(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return [];
        var p = CommandLineToArgvW("starter "+s,out int count);
        if (p==IntPtr.Zero) throw new InvalidDataException("Проверьте параметры запуска.");
        try
        {
            string[] args = Enumerable.Range(1,count-1).Select(i=>Marshal.PtrToStringUni(Marshal.ReadIntPtr(p,i*IntPtr.Size))!).ToArray();
            if (args.Any(x=>Regex.IsMatch(x,@"^[-/](P|ConfigurationRepositoryP|N$|F$|S$|IBConnectionString|IBName|RestoreIB|LoadCfg|DumpIB|DumpCfg)",RegexOptions.IgnoreCase)))
                throw new InvalidDataException("Данные входа и путь задайте в свойствах базы. Параметры загрузки и выгрузки — в резервном копировании.");
            return args;
        }
        finally { LocalFree(p); }
    }
    public static string Resolve(Base b,bool designer)
    {
        bool thin = !designer && b.Client=="Тонкий клиент";
        string exe = thin ? "1cv8c.exe" : "1cv8.exe";
        string path;
        if (b.Platform != "")
        {
            path = Full(b.Platform);
            if (designer && Path.GetFileName(path).Equals("1cv8c.exe",StringComparison.OrdinalIgnoreCase))
                path = Path.Combine(Path.GetDirectoryName(path)!,"1cv8.exe");
        }
        else
        {
            var all = Platform.Installed();
            if (!designer && b.Client=="Авто" && !File.Exists(Path.Combine(Platform.Choose(b,all).Bin,exe))) exe = "1cv8c.exe";
            path = Path.Combine(Platform.Choose(b,all.Where(x=>File.Exists(Path.Combine(x.Bin,exe)))).Bin,exe);
        }
        if (!File.Exists(path) || !Regex.IsMatch(Path.GetFileName(path), @"^1cv8c?\.exe$", RegexOptions.IgnoreCase))
            throw new FileNotFoundException("Не найден клиент 1С: "+path);
        return path;
    }

    public static ProcessStartInfo Build(Base b, Accounts a, bool designer, string? operation=null, string? file=null, string? log=null)
    {
        b.Validate();
        if (!b.Remote && !File.Exists(Path.Combine(Full(b.Folder),"1Cv8.1CD")))
            throw new FileNotFoundException("Нет файла 1Cv8.1CD в каталоге "+Full(b.Folder));
        var info = new ProcessStartInfo(Resolve(b,designer)){ UseShellExecute=false, WorkingDirectory=Root };
        void Add(params string[] args) { foreach (var x in args) info.ArgumentList.Add(x); }
        Add(designer?"DESIGNER":"ENTERPRISE", b.Remote?"/S":"/F", b.Remote ? b.Address : Full(b.Folder));
        var login = designer?a.Designer:a.Enterprise;
        if (b.WindowsAuth) Add("/WA+");
        else if (login.Name!="")
        {
            Add("/WA-","/N",login.Name);
            if (login.Password!="") Add("/P",login.Password);
        }
        if (operation!=null)
        {
            Add(operation,file!,"/Out",log!,"/DisableStartupMessages","/DisableStartupDialogs");
            return info;
        }
        if (designer && b.Repository!="")
        {
            Add("/ConfigurationRepositoryF", b.Repository);
            if (a.Repository.Name!="") Add("/ConfigurationRepositoryN",a.Repository.Name);
            if (a.Repository.Password!="") Add("/ConfigurationRepositoryP",a.Repository.Password);
        }
        if (!designer)
        {
            if (b.Client=="Толстый клиент (ОП)") Add("/RunModeOrdinaryApplication");
            if (b.Client=="Толстый клиент (УП)") Add("/RunModeManagedApplication");
            if (b.Processing!="") Add("/Execute",Full(b.Processing));
        }
        Add(Parse(b.Options));
        return info;
    }
}
