using System.IO.Compression;
namespace Starter;

static class Cache
{
    public static List<string> Targets(IEnumerable<Base> bases, bool roaming, bool local)
    {
        var paths = new List<string>();
        foreach (var (active,folder) in new[] {(roaming,Environment.SpecialFolder.ApplicationData),(local,Environment.SpecialFolder.LocalApplicationData)})
        {
            if (!active) continue;
            var parent = Environment.GetFolderPath(folder);
            if (parent=="") continue;
            foreach (string dir in new[]{"1cv8","1cv82"})
            foreach (var b in bases)
            {
                string path = Path.Combine(parent,"1C",dir,b.Id.ToString("D"));
                if (Directory.Exists(path)) paths.Add(path);
            }
        }
        return paths;
    }
    public static void Clear(string path, bool profiles)
    {
        if (!Guid.TryParseExact(Path.GetFileName(path),"D",out _)) throw new IOException("Некорректный каталог кеша.");
        for (var d = new DirectoryInfo(path); d!=null; d=d.Parent)
            if (d.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Пропущена ссылка: "+d.FullName);
        void Clean(DirectoryInfo dir)
        {
            foreach (var e in dir.EnumerateFileSystemInfos())
            {
                if (e.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (e is DirectoryInfo sub) Clean(sub);
                else if (!profiles || !e.Extension.Equals(".pfl",StringComparison.OrdinalIgnoreCase)) e.Delete();
            }
            if (!dir.EnumerateFileSystemInfos().Any()) dir.Delete();
        }
        Clean(new(path));
    }
}
static class Backup
{
    public static string Destination(Base b)
    {
        string name = (b.Prefix+"_"+b.Name).Trim('_');
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c,'_');
        return Path.Combine(Full(b.BackupDir),$"{name}_{DateTime.Now:yyyyMMdd_HHmmss_fff}."+b.Format.ToLowerInvariant());
    }
    public static async Task Run(Base b, Accounts accounts, string path, bool restore)
    {
        string format = Path.GetExtension(path).ToLowerInvariant();
        if (restore && !File.Exists(path)) throw new FileNotFoundException(path);
        if (format is not (".dt" or ".cf" or ".zip")) throw new InvalidDataException("Нужен DT, CF или ZIP.");
        string temp = Path.Combine(Path.GetDirectoryName(path)!,Guid.NewGuid()+".partial"+format);
        string log = Path.Combine(Data,"Logs",Guid.NewGuid()+".log");
        if (!restore) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            if (format==".zip")
            {
                if (restore || b.Remote) throw new InvalidOperationException("ZIP предназначен для копирования файловой базы.");
                await Task.Run(()=>Zip(Full(b.Folder),temp));
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(log)!);
                string operation = (restore,format) switch
                {
                    (true,".cf") => "/LoadCfg", (true,_) => "/RestoreIB",
                    (false,".cf") => "/DumpCfg", _ => "/DumpIB"
                };
                var info = Launch.Build(b,accounts,true,operation,restore ? path : temp,log);
                using var process = Process.Start(info) ?? throw new IOException("Не удалось запустить Конфигуратор.");
                await process.WaitForExitAsync();
                if (process.ExitCode!=0 || (!restore && !File.Exists(temp)))
                    throw new IOException($"Ошибка Конфигуратора ({process.ExitCode}). Проверьте журнал, если он создан:\n{log}");
                try { File.Delete(log); } catch (IOException) { }
            }
            if (!restore)
            {
                if (new FileInfo(temp).Length==0) throw new IOException("Получена пустая копия.");
                File.Move(temp,path);
            }
        }
        finally { if (!restore) File.Delete(temp); }
    }
    static void Zip(string folder,string path)
    {
        using var db = File.Open(Path.Combine(folder,"1Cv8.1CD"), FileMode.Open,FileAccess.Read,FileShare.None);
        using var zip = ZipFile.Open(path,ZipArchiveMode.Create);
        using var stream = zip.CreateEntry("1Cv8.1CD",CompressionLevel.Fastest).Open();
        db.CopyTo(stream);
    }
    public static void Extract(string path,string folder)
    {
        if (Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException("Нужна пустая папка для восстановления.");
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.Entries.SingleOrDefault(x=>x.FullName.Equals("1Cv8.1CD",StringComparison.OrdinalIgnoreCase));
        if (entry==null || entry.Length==0) throw new IOException("В архиве нет непустого файла 1Cv8.1CD.");
        var temp = Path.Combine(folder,Guid.NewGuid()+".partial");
        try
        {
            entry.ExtractToFile(temp);
            File.Move(temp,Path.Combine(folder,"1Cv8.1CD"));
        }
        finally { File.Delete(temp); }
    }
}
