using System.IO.Compression;
namespace Starter;

static partial class Backup
{
    internal static void CheckInputName(string path)
    {
        string stem=Path.GetFileNameWithoutExtension(path);
        if(stem.EndsWith(".partial",StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParse(stem[..^8],out _))
            throw new InvalidDataException("Это временный файл незавершённой операции. Выберите готовую копию.");
    }

    public static string Destination(Base b)
    {
        string name = (b.Prefix+"_"+b.Name).Trim('_');
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c,'_');
        return Path.Combine(Full(b.BackupDir),$"{name}_{DateTime.Now:yyyyMMdd_HHmmss_fff}."+b.Format.ToLowerInvariant());
    }
    public static async Task Run(Base b, Accounts accounts, string path, bool restore, IProgress<BackupStep>? progress=null,string? archiveExe=null)
    {
        b.RequireDirect();
        string format = Path.GetExtension(path).ToLowerInvariant();
        if(restore)CheckInputName(path);
        if (restore && !File.Exists(path)) throw new FileNotFoundException(path);
        if (format is not (".dt" or ".cf" or ".zip" or ".7z" or ".rar")) throw new InvalidDataException("Нужен DT, CF, ZIP, 7z или RAR.");
        string temp = Path.Combine(Path.GetDirectoryName(path)!,Guid.NewGuid()+".partial"+format);
        string log = Path.Combine(Data,"Logs",Guid.NewGuid()+".log");
        bool published=false;
        if (!restore) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            if (format is ".zip" or ".7z" or ".rar")
            {
                if (restore || b.Remote) throw new InvalidOperationException("Архивы предназначены для закрытых файловых баз. Восстановление доступно только в новую папку.");
                if(format==".zip")await Task.Run(()=>Zip(Full(b.Folder),temp,progress));
                else await ArchiveTool.Create(Full(b.Folder),temp,progress,archiveExe);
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
                await RunDesigner(info,log,restore?null:temp,progress);
                if(!restore && !File.Exists(temp))throw new IOException("Конфигуратор не создал файл выгрузки.");
            }
            if (!restore)
            {
                if (new FileInfo(temp).Length==0) throw new IOException("Получена пустая копия.");
                File.Move(temp,path);
                published=true;
            }
        }
        finally { if (!restore && !published && File.Exists(temp)) File.Delete(temp); }
    }
    static async Task RunDesigner(ProcessStartInfo info,string log,string? export=null,IProgress<BackupStep>? progress=null)
    {
        info.WindowStyle=ProcessWindowStyle.Hidden;
        using var process=Process.Start(info)??throw new IOException("Не удалось запустить 1С.");
        if(export!=null && progress!=null)
            await new ExportWait().Wait(process,export,progress);
        else await process.WaitForExitAsync();
        if(process.ExitCode!=0)
        {
            var reason=File.Exists(log)?File.ReadAllText(log):"";
            if(Regex.IsMatch(reason,"монопольн|занята другим|активны[ех] сеанс|exclusive (access|lock)|active sessions",RegexOptions.IgnoreCase))
                throw new DatabaseBusyException("База занята. Журнал 1С: "+log);
            throw new IOException($"Ошибка 1С ({process.ExitCode}). Журнал, если он создан:\n{log}");
        }
        try { File.Delete(log); } catch (IOException) { }
    }
    internal static void Transfer(Stream input,Stream output,long size,string stage,IProgress<BackupStep>? progress,IncrementalHash? hash=null)
    {
        byte[] buffer=new byte[1024*1024];
        int n,percent=-1;
        long done=0;
        while((n=input.Read(buffer))>0)
        {
            output.Write(buffer,0,n);
            hash?.AppendData(buffer,0,n);
            done+=n;
            int next=(int)(100d*done/Math.Max(1,size));
            if(next!=percent) progress?.Report(new(stage,percent=next));
        }
        if(done!=size || done==0)throw new IOException("Размер записанных данных не совпал с исходным.");
    }
    static void Zip(string folder,string path,IProgress<BackupStep>? progress)
    {
        using var sourceHash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using(var db=File.Open(Path.Combine(folder,"1Cv8.1CD"),FileMode.Open,FileAccess.Read,FileShare.None))
        using(var zip=ZipFile.Open(path,ZipArchiveMode.Create))
        using(var stream=zip.CreateEntry("1Cv8.1CD",CompressionLevel.Fastest).Open())
            Transfer(db,stream,db.Length,"Архивация базы",progress,sourceHash);
        progress?.Report(new("Проверка содержимого ZIP"));
        using var archive=ZipFile.OpenRead(path);
        using var saved=archive.Entries.Single().Open();
        if(!sourceHash.GetHashAndReset().SequenceEqual(SHA256.HashData(saved)))
            throw new InvalidDataException("Содержимое ZIP не совпадает с исходным файлом базы.");
    }
    public static void Extract(string path,string folder,IProgress<BackupStep>? progress=null)
    {
        if (Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException("Нужна пустая папка для восстановления.");
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.Entries.SingleOrDefault(x=>x.FullName.Equals("1Cv8.1CD",StringComparison.OrdinalIgnoreCase));
        if (entry==null || entry.Length==0) throw new IOException("В архиве нет непустого файла 1Cv8.1CD.");
        var temp = Path.Combine(folder,Guid.NewGuid()+".partial");
        try
        {
            using(var input=entry.Open())
            using(var output=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                Transfer(input,output,entry.Length,"Распаковка базы",progress);
            File.Move(temp,Path.Combine(folder,"1Cv8.1CD"));
        }
        finally { File.Delete(temp); }
    }
}
