namespace Starter;

static partial class Backup
{
    public static Base NewBase(Base original,string name,string folder,string group)
    {
        original.RequireDirect();
        var copy=new Base
        {
            Name=name.Trim(),Folder=folder.Trim(),Group=group.Trim().Trim('\\'),Version=original.Version,
            Bits=original.Bits,Platform=original.Platform,Config=original.Config,Release=original.Release,
            Description="Копия · "+original.Name,Kind=BaseKind.Test,InheritedConfiguration=true
        };
        copy.Validate();
        var dir=Full(copy.Folder);
        if(copy.Name.Equals(original.Name,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Укажите новое название для копии.");
        if(Directory.Exists(dir)||File.Exists(dir)||dir.Contains(';')||Path.GetDirectoryName(dir)==null)
            throw new IOException("Нужна новая папка без точки с запятой в пути. Существующие папки не заменяются.");
        if(!original.Remote && Path.GetRelativePath(Full(original.Folder),dir) is var rel &&
            !Path.IsPathRooted(rel) && rel!=".." && !rel.StartsWith(@"..\"))
            throw new IOException("Выберите папку за пределами исходной базы.");
        return copy;
    }

    public static async Task CreateEmpty(Base item,IProgress<BackupStep>? progress=null)
    {
        if(!item.IsFile)throw new InvalidOperationException("Для создания копии выберите файловую базу.");
        string dir=Full(item.Folder);
        if(dir.IndexOfAny([';','"','\n','\r'])>=0 || Directory.EnumerateFileSystemEntries(dir).Any())
            throw new IOException("Требуется пустая папка для создания базы.");
        Directory.CreateDirectory(Path.Combine(Data,"Logs"));
        string log=Path.Combine(Data,"Logs",Guid.NewGuid()+".log");
        var info=new ProcessStartInfo(Launch.Resolve(item,true)){UseShellExecute=false,WorkingDirectory=Root};
        // 1C parses this connection string before normal Windows argument splitting.
        // Quotes must enclose the File value, not the whole connection string.
        info.Arguments="CREATEINFOBASE File=\""+dir+"\";Locale=ru_RU; /Out \""+log+"\" /DisableStartupMessages /DisableStartupDialogs";
        progress?.Report(new("Создание пустой базы в 1С"));
        await RunDesigner(info,log);
        if(!File.Exists(Path.Combine(dir,"1Cv8.1CD")))throw new IOException("1С не создала файл информационной базы.");
    }

    // A null input means a fresh DT from the selected base. Never restore to the source.
    public static async Task CreateCopy(Base original,Accounts login,Base target,string? input,IProgress<BackupStep>? progress=null)
    {
        original.RequireDirect();
        if(!target.IsFile || target.Id==original.Id)throw new InvalidOperationException("Нужна отдельная файловая база.");
        NewBase(original,target.Name,target.Folder,target.Group);
        if(input==null)
        {
            var dump=await Save(original,login,Special(original,"Копия базы"),progress,"Копия базы");
            input=Full(dump.Files[0].Path);
        }
        CheckInputName(input);
        string ext=Path.GetExtension(input).ToLowerInvariant();
        if(ext is not (".dt" or ".zip" or ".7z" or ".rar") || !File.Exists(input) || new FileInfo(input).Length==0)
            throw new InvalidDataException("Для новой базы нужен непустой файл DT, ZIP, 7z или RAR.");
        string final=Path.TrimEndingDirectorySeparator(Full(target.Folder));
        string staging=Path.Combine(Path.GetDirectoryName(final)!,".starter-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            if(ext is ".7z" or ".rar")await ArchiveTool.Extract(input,staging,progress);
            else if(ext==".zip")Extract(input,staging,progress);
            else
            {
                var blank=Clone(target);
                blank.Folder=staging;
                await CreateEmpty(blank,progress);
                progress?.Report(new("Восстановление выгрузки в новую базу"));
                await Run(blank,new Accounts(),input,true,progress);
            }
            if(new FileInfo(Path.Combine(staging,"1Cv8.1CD")).Length==0)throw new IOException("Получена пустая база.");
            progress?.Report(new("Подготовка к регистрации в списке"));
            Directory.Move(staging,final);
        }
        catch(Exception ex)
        {
            if(!Directory.EnumerateFileSystemEntries(staging).Any())Directory.Delete(staging);
            throw new IOException(ex.Message+(Directory.Exists(staging)?"\nВременные файлы: "+staging:""),ex);
        }
    }
}
