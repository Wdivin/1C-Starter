using System.Runtime.InteropServices;

namespace Starter;

sealed class MissingBaseFile(Base b):FileNotFoundException(
    $"Нет файла 1Cv8.1CD в каталоге {Full(b.Folder)}",Path.Combine(Full(b.Folder),"1Cv8.1CD"))
{
    public string BaseName=>b.Name;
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
        if(designer)b.RequireDirect();
        string path;
        if (b.Platform != "")
        {
            path = Full(b.Platform);
            if(b.IsWeb && !Path.GetFileName(path).Equals("1cv8c.exe",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Для веб-публикации выберите тонкий клиент 1cv8c.exe или очистите поле «Исполняемый файл».");
            if (designer && Path.GetFileName(path).Equals("1cv8c.exe",StringComparison.OrdinalIgnoreCase))
                path = Path.Combine(Path.GetDirectoryName(path)!,"1cv8.exe");
        }
        else
        {
            var all=Platform.Installed();
            var candidate=Platform.SelectClient(b,all,designer);
            path=candidate.Path;
        }
        if (!File.Exists(path) || !Regex.IsMatch(Path.GetFileName(path), @"^1cv8c?\.exe$", RegexOptions.IgnoreCase))
            throw new FileNotFoundException("Не найден клиент 1С: "+path);
        return path;
    }

    public static ProcessStartInfo Build(Base b, Accounts a, bool designer, string? operation=null, string? file=null, string? log=null)
    {
        b.Validate();
        if(designer || operation!=null)b.RequireDirect();
        if (b.IsFile && !File.Exists(Path.Combine(Full(b.Folder),"1Cv8.1CD")))
            throw new MissingBaseFile(b);
        var info = new ProcessStartInfo(Resolve(b,designer)){ UseShellExecute=false, WorkingDirectory=Root };
        void Add(params string[] args) { foreach (var x in args) info.ArgumentList.Add(x); }
        Add(designer?"DESIGNER":"ENTERPRISE", b.IsWeb?"/WS":b.Remote?"/S":"/F", b.Location());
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
            if (!b.IsWeb && b.Client=="Толстый клиент (ОП)") Add("/RunModeOrdinaryApplication");
            if (!b.IsWeb && b.Client=="Толстый клиент (УП)") Add("/RunModeManagedApplication");
            if (!b.IsWeb && b.Processing!="") Add("/Execute",Full(b.Processing));
        }
        var options=CheckedOptions(b.Options);
        Add(options);
        return info;
    }

    internal static string[] CheckedOptions(string text)
    {
        var options=Parse(text);
        if(options.Any(x=>Regex.IsMatch(x,@"^[-/]WS",RegexOptions.IgnoreCase)))
            throw new InvalidDataException("Адрес веб-публикации задайте в разделе «Подключение». Уберите ключи /WS из дополнительных параметров.");
        if(options.Any(x=>Regex.IsMatch(x,@"^[-/](UpdateDBCfg|LoadConfigFromFiles|LoadDBCfg|LoadExternalDataProcessorOrReportFromFiles|DeleteCfg|ConfigurationRepository|CreateInfoBase|RunEnterpriseInBatchMode|RestoreIB|LoadCfg)",RegexOptions.IgnoreCase)))
            throw new InvalidDataException("В дополнительных параметрах есть команда изменения базы или хранилища. Уберите её в F2 → Сведения. Для загрузки используйте «История и восстановление».");
        return options;
    }
}
